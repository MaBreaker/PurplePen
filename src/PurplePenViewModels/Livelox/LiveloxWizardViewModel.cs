using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ICSharpCode.SharpZipLib.Zip;
using PurplePen;
using PurplePen.Livelox;
using PurplePen.Livelox.ApiContracts;
using PurplePen.MapModel;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
//using static PurplePen.ViewModels.SelectLocationsForMoveDialogViewModel;

namespace PurplePen.ViewModels.Livelox
{
    /// <summary>
    /// The pages of the Livelox wizard, in display order.
    /// </summary>
    public enum WizardPage
    {
        Title,
        Settings,
        Consent, // shown only when constent is not remembered
        Call,    // shown only after consent is initiated  
        Publish,
        Final
    }

    /// <summary>
    /// ViewModel for publishing events to Livelox.
    /// Manages user authentication, event creation/update, and file uploads.
    ///
    /// Migrated from WinForms PurplePen/Livelox/PublishToLiveloxDialog.cs.
    /// </summary>
    public partial class LiveloxWizardViewModel(
        Controller controller,
        SymbolDB symbolDB,
        LiveloxPublishSettings publishSettings) : ViewModelBase
    {
        private const float MinResolution = 0.5F;
        private const float MaxResolution = 2.0F;
        private string? LiveloxUrl;
        public string AboutLiveloxUrl => "https://www.livelox.com/Documentation";

        private readonly Controller controller = controller;
        private readonly SymbolDB symbolDB = symbolDB;
        private readonly SettingsProvider settingsProvider = new SettingsProvider();
        private ImportableEvent? existingImportableEvent;
        private LiveloxApiClient? currentApiClient;
        private readonly List<IAbortable> ongoingCalls = new();
        /// <summary>
        /// Event raised when ViewModel wants to close the dialog.
        /// </summary>
        //public event EventHandler? RequestClose;
        public event Action<bool>? RequestClose;

        public LiveloxPublishSettings PublishSettings { get; } = publishSettings;

        // ======================================================================
        // Button visibility and enabled state
        // ======================================================================

        [ObservableProperty]
        private bool showBackButton;

        [ObservableProperty]
        private bool showNextButton;

        [ObservableProperty]
        private bool showContinueButton;

        [ObservableProperty]
        private bool showPublishButton;

        //[ObservableProperty]
        //private bool showPublishOtherButton;

        [ObservableProperty]
        private bool showUpdateButton;

        [ObservableProperty]
        private bool showOpenButton;

        [ObservableProperty]
        private bool showCancelButton;

        [ObservableProperty]
        private bool canGoBack = false;

        [ObservableProperty]
        private bool canPublish = true;

        // ======================================================================
        // Wizard state: current page, and per-page data
        // ======================================================================

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsTitlePage))]
        [NotifyPropertyChangedFor(nameof(IsConsentPage))]
        [NotifyPropertyChangedFor(nameof(IsCallPage))]
        [NotifyPropertyChangedFor(nameof(IsSettingsPage))]
        [NotifyPropertyChangedFor(nameof(IsPublishPage))]
        [NotifyPropertyChangedFor(nameof(IsFinalPage))]
        //[NotifyPropertyChangedFor(nameof(CanGoBack)]
        [NotifyPropertyChangedFor(nameof(CanProceed))]
        private WizardPage currentPage = WizardPage.Title;

        public bool IsTitlePage => CurrentPage == WizardPage.Title;
        public bool IsConsentPage => CurrentPage == WizardPage.Consent;
        public bool IsCallPage => CurrentPage == WizardPage.Call;
        public bool IsSettingsPage => CurrentPage == WizardPage.Settings;
        public bool IsPublishPage => CurrentPage == WizardPage.Publish;
        public bool IsFinalPage => CurrentPage == WizardPage.Final;

        //public bool CanGoBack => CurrentPage == WizardPage.Publish;

        // ======================================================================
        // Page 1: Title
        // ======================================================================

        // Logo text and maybe link to Livelox website could be added here if needed.

        // ======================================================================
        // Page 2: Settings
        // ======================================================================

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanProceed))]
        private string? resolution;

        [ObservableProperty]
        private ObservableCollection<User> availableUsers = new ObservableCollection<User>();

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanProceed))]
        private User? selectedUser;

        // ======================================================================
        // Page 3: Consent
        // ======================================================================

        [ObservableProperty]
        private bool rememberConsent;

        // ======================================================================
        // Page 4: Call status
        // ======================================================================

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanProceed))]
        private User? returnedUser;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanProceed))]
        private bool progressLoading;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanProceed))]
        private bool progressError = false;

        [ObservableProperty]
        private string progressColor = "Blue";

        [ObservableProperty]
        private int progressValue = 0;

        [ObservableProperty]
        private string? progressMessage;

        // ======================================================================
        // Page 5: Publish
        // ======================================================================

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowExistingEventPanel))]
        private bool existingEvent = false;

        public bool ShowExistingEventPanel => ExistingEvent;
        
        [ObservableProperty]
        private string? eventName;

        [ObservableProperty]
        private string? eventOrganizers;

        [ObservableProperty]
        private string? eventTimeInterval;

        private bool settingsInitialized;
        private bool finalWasUpdate;

        // ======================================================================
        // Page 6: Final preview
        // ======================================================================

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanProceed))]
        private bool hasFinalError;

        [ObservableProperty]
        private string finalErrorMessage = "";

        // ======================================================================
        // Per-page validation
        // ======================================================================

        /// <summary>
        /// Whether the Next/Finish button is enabled for the current page. This
        /// reproduces each WinForms page's CanProceed property.
        /// </summary>
        public bool CanProceed
        {
            get
            {
                switch (CurrentPage)
                {
                    case WizardPage.Title:
                        return true;
                    case WizardPage.Settings:
                        return SelectedUser != null && IsResolutionValid(Resolution);
                    case WizardPage.Consent:
                        return true;
                    case WizardPage.Call:
                        return ReturnedUser != null && !ProgressLoading && !ProgressError;
                    case WizardPage.Publish:
                        return true;
                    case WizardPage.Final:
                        return !HasFinalError && !ProgressLoading && LiveloxUrl != null;
                    default:
                        return false;
                }
            }
        }
        private static bool IsResolutionValid(string? text)
        {
            return float.TryParse(text, out float resolution) && resolution >= MinResolution && resolution <= MaxResolution;
        }

        /// <summary>
        /// Initializes the dialog with existing event data if available.
        /// </summary>
        public async Task InitializeImportableEventAsync()
        {
            var importableEventId = controller.GetEventDB().GetEvent().liveloxImportableEventId;

            if (string.IsNullOrEmpty(importableEventId))
            {
                return;
            }

            var settings = settingsProvider.LoadSettings();
            var user = settings.Users.FirstOrDefault();
            if (user == null)
            {
                return;
            }

            var liveloxApiClient = CreateLiveloxApiClient(user.TokenInformation);
            try
            {
                var call = await AwaitApiCall<ImportableEvent>(callback =>
                    liveloxApiClient.GetImportableEvent(importableEventId, callback));

                if (call.Result != null)
                {
                    existingImportableEvent = call.Result;
                }
                else if (call.Exception is OAuth2Exception ||
                    call.Exception is StatusCodeException statusEx && statusEx.StatusCode == HttpStatusCode.Unauthorized)
                {
                    settings.Users = settings.Users.Where(o => o.PersonId != user.PersonId).ToArray();
                    settingsProvider.SaveSettings(settings);
                    LoadAvailableUsers();
                }
                else if (call.Exception is not StatusCodeException notFoundOrForbidden ||
                    (notFoundOrForbidden.StatusCode != HttpStatusCode.NotFound &&
                     notFoundOrForbidden.StatusCode != HttpStatusCode.Forbidden))
                {
                    ProgressMessage = call.Exception?.Message ?? LiveloxResources.UnknownError;
                }

                UpdateExistingEventDisplay();
            }
            catch (Exception ex)
            {
                ProgressMessage = ex.Message;
            }
        }

        /// <summary>
        /// Loads available users from settings and updates UI.
        /// </summary>
        public void LoadAvailableUsers()
        {
            var settings = settingsProvider.LoadSettings();
            AvailableUsers.Clear();

            foreach (var user in settings.Users)
            {
                AvailableUsers.Insert(0, user);
            }

            if (AvailableUsers.Count > 0)
            {
                AvailableUsers.Add(new User
                {
                    FirstName = $"[{LiveloxResources.AnotherUser}]",
                    PersonId = -1
                });
                SelectedUser = AvailableUsers[0];
            }

            OnEnterPage(CurrentPage);
        }

        private void UpdateExistingEventDisplay()
        {
            var ev = existingImportableEvent?.ImportedEvent;
            if (ev != null)
            {
                EventName = ev.Name;
                EventOrganizers = string.Join(", ", ev.Organisers.Select(o => o.Name));

                if (ev.TimeInterval.Start == null || ev.TimeInterval.End == null)
                {
                    EventTimeInterval = "";
                }
                else
                {
                    var startTime = ev.TimeInterval.Start.Value.ToLocalTime();
                    var endTime = ev.TimeInterval.End.Value.ToLocalTime();

                    EventTimeInterval = startTime.ToShortDateString() + " " + startTime.ToShortTimeString() +
                        " - " +
                        (endTime.Date == startTime.Date ? "" : endTime.ToShortDateString() + " ") +
                        endTime.ToShortTimeString();
                }

            }
            else
            {
                EventName = null;
                EventOrganizers = null;
                EventTimeInterval = null;
            }
            ExistingEvent = ev != null;
            OnEnterPage(CurrentPage);
        }

        /// <summary>
        /// Switches to the given page and runs that page's entry logic (computing
        /// defaults derived from earlier pages).
        /// </summary>
        private void GoToPage(WizardPage page)
        {
            CurrentPage = page;
            OnEnterPage(page);
        }

        /// <summary>
        /// Page-entry setup: populates values that depend on data collected on
        /// earlier pages. Mirrors the WinForms pages' Load / VisibleChanged
        /// handlers.
        /// </summary>
        private void OnEnterPage(WizardPage page)
        {
            ShowBackButton = false;
            ShowNextButton = false;
            ShowContinueButton = false;
            ShowPublishButton = false;
            //ShowPublishOtherButton = false;
            ShowUpdateButton = false;
            ShowOpenButton = false;
            ShowCancelButton = false;
            CanGoBack = false;

            switch (page)
            {
                case WizardPage.Title:
                    ShowNextButton = true;
                    ShowCancelButton = true;
                    break;
                case WizardPage.Settings:
                    if (!settingsInitialized)
                    {
                        Resolution = PublishSettings.GetResolution(controller.MapScale)
                            .ToString(CultureInfo.CurrentCulture);
                        settingsInitialized = true;
                    }
                    ShowBackButton = true;
                    CanGoBack = true;
                    ShowNextButton = true;
                    ShowCancelButton = true;
                    break;
                case WizardPage.Consent:
                    ShowContinueButton = true;
                    ShowCancelButton = true;
                    break;
                case WizardPage.Call:
                    ShowNextButton = ReturnedUser != null && !ProgressLoading && !ProgressError;
                    ShowBackButton = ProgressError;
                    CanGoBack = ProgressError;
                    ShowCancelButton = true;
                    break;
                case WizardPage.Publish:
                    ShowBackButton = true;
                    CanGoBack = true;
                    ShowPublishButton = true;
                    //ShowPublishOtherButton = ExistingEvent;
                    ShowUpdateButton = ExistingEvent;
                    ShowCancelButton = true;
                    break;
                case WizardPage.Final:
                    ShowBackButton = HasFinalError;
                    CanGoBack = HasFinalError;
                    ShowCancelButton = HasFinalError || ProgressLoading || finalWasUpdate;
                    ShowOpenButton = true; // !HasFinalError && !ProgressLoading && !finalWasUpdate && LiveloxUrl != null;
                    break;
            }

            CanPublish = SelectedUser != null && SelectedUser.PersonId != -1 && !ProgressLoading;
        }

        /// <summary>Returns to the previous page.</summary>
        [RelayCommand]
        private void Back()
        {
            switch (CurrentPage)
            {
                case WizardPage.Title:
                    return; // no previous page
                case WizardPage.Settings:
                    GoToPage(WizardPage.Title);
                    return;
                case WizardPage.Consent:
                    GoToPage(WizardPage.Settings);
                    return;
                case WizardPage.Call:
                    GoToPage(WizardPage.Consent);
                    return;
                case WizardPage.Publish:
                    GoToPage(WizardPage.Settings);
                    return;
                case WizardPage.Final:
                    if (HasFinalError)
                        GoToPage(WizardPage.Publish);
                    return;
            }
        }

        /// <summary>        
        /// Advances to the next page, or, on the final page, attempts to finish
        /// the wizard. On success, raises <see cref="RequestClose"/> with true.
        /// </summary>
        [RelayCommand]
        private void Next()
        {
            switch (CurrentPage)
            {
                case WizardPage.Title:
                    if (AvailableUsers.Count > 0)
                    {
                        GoToPage(WizardPage.Settings);
                    }
                    else
                    {
                        GoToPage(WizardPage.Consent);
                    }
                    return;
                case WizardPage.Settings:
                    if (SelectedUser?.PersonId == -1)
                    {
                        GoToPage(WizardPage.Consent);
                        return;
                    }
                    GoToPage(WizardPage.Publish);
                    return;
                case WizardPage.Call:
                    GoToPage(WizardPage.Settings);
                    return;
                case WizardPage.Publish:
                case WizardPage.Consent:
                case WizardPage.Final:
                    // Should not be here ever
                    throw new InvalidOperationException($"Next called on page {CurrentPage}");
            }
        }

        [RelayCommand]
        private void Open()
        {
            if (CurrentPage != WizardPage.Final || HasFinalError || ProgressLoading || LiveloxUrl == null)
                return;

            try
            {
                ShowUrlInBrowser(LiveloxUrl);
                RequestClose?.Invoke(true);
            }
            catch (Exception ex)
            {
                HandleFinalError(ex);
            }
        }

        [RelayCommand]
        private void Cancel()
        {
            Abort();
            RequestClose?.Invoke(false);
        }

        [RelayCommand]
        private void Close()
        {
            RequestClose?.Invoke(false);
        }

        [RelayCommand]
        public async Task ContinueAsync()
        {
            await RequestConsentAsync(RememberConsent);
        }

        [RelayCommand]
        public async Task PublishAsync()
        {
            var user = GetSelectedUser();
            if (user == null)
            {
                GoToPage(WizardPage.Consent);
                return;
            }
            await PublishToLiveloxAsync(user);
        }

        [RelayCommand]
        public async Task UpdateEventAsync()
        {
            var user = GetSelectedUser();
            if (user == null)
            {
                GoToPage(WizardPage.Consent);
                return;
            }
            await UpdateLiveloxEventAsync(user);
        }

        private async Task RequestConsentAsync(bool rememberConsent)
        {
            var refreshTokenLifeLength = rememberConsent
                ? (TimeSpan?)null
                : TimeSpan.FromHours(1);

            ReturnedUser = null;
            ProgressError = false;
            ProgressColor = "Blue";
            ProgressValue = 0;
            ProgressLoading = true;
            ProgressMessage = LiveloxResources.RedirectingToLivelox;
            GoToPage(WizardPage.Call);

            var liveloxApiClient = CreateLiveloxApiClient(null);
            try
            {
                var call = await AwaitApiCall<User>(callback => liveloxApiClient.AskForUserConsent(
                    () => { },
                    refreshTokenLifeLength,
                    callback,
                    message => PostToUi(() =>
                    {
                        if (CurrentPage == WizardPage.Call && ProgressLoading)
                            ProgressMessage = message;
                    })));

                if (!call.Success || call.Result == null)
                {
                    HandleConsentError(call.Exception ?? new InvalidOperationException(LiveloxResources.UnknownError));
                    return;
                }

                var user = call.Result;
                if (rememberConsent)
                    PersistUserList(user);

                var existingUser = AvailableUsers.FirstOrDefault(u => u != null && u.PersonId == user.PersonId, null);
                if (existingUser == null)
                {
                    existingUser = user;
                    AvailableUsers.Insert(0, existingUser);
                }

                if (AvailableUsers.All(u => u.PersonId != -1))
                {
                    AvailableUsers.Add(new User
                    {
                        FirstName = $"[{LiveloxResources.AnotherUser}]",
                        PersonId = -1
                    });
                }

                ReturnedUser = existingUser;
                SelectedUser = existingUser;
                ProgressLoading = false;
                ProgressError = false;
                ProgressColor = "Green";
                ProgressValue = 1;
                ProgressMessage = LiveloxResources.ConsentSucceeded;
                OnEnterPage(WizardPage.Call);
            }
            catch (Exception ex)
            {
                HandleConsentError(ex);
            }
        }

        private async Task PublishToLiveloxAsync(User user)
        {
            await ExecutePublishAsync(user, updateExistingEvent: false);
        }

        private async Task UpdateLiveloxEventAsync(User user)
        {
            await ExecutePublishAsync(user, updateExistingEvent: true);
        }

        private async Task ExecutePublishAsync(User user, bool updateExistingEvent)
        {
            var manager = new PublishManager();
            string? temporaryDirectory = null;

            finalWasUpdate = updateExistingEvent;
            HasFinalError = false;
            FinalErrorMessage = "";
            ProgressError = false;
            ProgressColor = "Blue";
            ProgressValue = 0;
            ProgressLoading = true;
            ProgressMessage = LiveloxResources.AssemblingCourseSettingInformation;
            GoToPage(WizardPage.Final);
            OnEnterPage(WizardPage.Final);

            try
            {
                UpdateSettingsFromUI();
                temporaryDirectory = manager.CreateTemporaryDirectory();
                var importableEvent = manager.CreateImportableEvent(
                    controller, symbolDB,
                    PublishSettings.GetResolution(controller.MapScale),
                    temporaryDirectory);
                var liveloxApiClient = CreateLiveloxApiClient(user.TokenInformation);
                ImportableEventLink importableEventLink;

                if (updateExistingEvent)
                {
                    var existingLink = existingImportableEvent?.Link
                        ?? throw new InvalidOperationException("The existing Livelox event link is not available.");
                    var updateCall = await AwaitApiCall<ImportableEventLink>(callback =>
                        liveloxApiClient.UpdateImportableEvent(existingLink.Id, importableEvent, callback));
                    importableEventLink = updateCall.Result
                        ?? throw updateCall.Exception ?? new InvalidOperationException("Failed to update the Livelox event.");
                    PersistUserList(user);
                }
                else
                {
                    var createCall = await AwaitApiCall<ImportableEventLink>(callback =>
                        liveloxApiClient.CreateImportableEvent(importableEvent, callback));
                    importableEventLink = createCall.Result
                        ?? throw createCall.Exception ?? new InvalidOperationException("Failed to create the Livelox event.");
                    PersistUserList(user);
                }

                ProgressMessage = LiveloxResources.UploadingCourseSettingInformation;
                var zipBytes = CreateZipFileBytes(temporaryDirectory, importableEvent);
                var uploadCall = await AwaitApiCall<LiveloxApiNullResponse>(callback =>
                    liveloxApiClient.UploadFile(importableEventLink.Id, "files.zip", zipBytes, callback));
                if (!uploadCall.Success)
                    throw uploadCall.Exception ?? new InvalidOperationException("Failed to upload Livelox event files.");

                if (updateExistingEvent && importableEventLink.LiveloxImportEventUrl == null)
                {
                    ProgressMessage = LiveloxResources.UpdatingLiveloxEvent;
                    var importCall = await AwaitApiCall<ImportableEventLink>(callback =>
                        liveloxApiClient.ImportImportableEvent(importableEventLink.Id, callback));
                    importableEventLink = importCall.Result
                        ?? throw importCall.Exception ?? new InvalidOperationException("Failed to import the updated Livelox event.");
                }

                LiveloxUrl = updateExistingEvent
                    ? importableEventLink.LiveloxEditEventUrl
                    : importableEventLink.LiveloxImportEventUrl;
                if (!updateExistingEvent && string.IsNullOrEmpty(LiveloxUrl))
                    throw new InvalidOperationException("The Livelox response did not include an event URL.");

                PersistLiveloxEventIdToDB(importableEventLink.Id);
                ProgressMessage = updateExistingEvent
                    ? LiveloxResources.ImportableEventUpdatedInformation
                    : LiveloxResources.ImportableEventCreatedInformation;
                ProgressColor = "Green";
                ProgressValue = 1;
                ProgressError = false;
                ProgressLoading = false;
                HasFinalError = false;
                OnEnterPage(WizardPage.Final);
            }
            catch (Exception ex)
            {
                HandleFinalError(ex);
            }
            finally
            {
                if (temporaryDirectory != null)
                    manager.DeleteTemporatyDirectory(temporaryDirectory);
            }
        }

        private void UpdateSettingsFromUI()
        {
            if (double.TryParse(Resolution, NumberStyles.Any, CultureInfo.CurrentCulture, out var resolution))
            {
                if (LiveloxPublishSettings.IsLargeScaleMap(controller.MapScale))
                {
                    PublishSettings.largeScaleMapResolution = resolution;
                }
                else
                {
                    PublishSettings.smallScaleMapResolution = resolution;
                }
            }
        }

        private byte[] CreateZipFileBytes(string directory, ImportableEvent importableEvent)
        {
            var fileNames = importableEvent.Maps.Select(map => map.FileName)
                .Concat(importableEvent.CourseDataFileNames)
                .Concat(importableEvent.CourseImageFileNames)
                .ToArray();

            var buffer = new byte[4096];
            using (var zipStream = new MemoryStream())
            {
                using (var zipOutputStream = new ZipOutputStream(zipStream))
                {
                    foreach (var fileName in fileNames)
                    {
                        using (var fileStream = new FileStream(
                            Path.Combine(directory, fileName), FileMode.Open, FileAccess.Read))
                        {
                            var zipEntry = new ZipEntry(ZipEntry.CleanName(fileName))
                            {
                                IsUnicodeText = true
                            };
                            zipOutputStream.PutNextEntry(zipEntry);
                            int sourceBytes;
                            do
                            {
                                sourceBytes = fileStream.Read(buffer, 0, buffer.Length);
                                zipOutputStream.Write(buffer, 0, sourceBytes);
                            } while (sourceBytes > 0);
                        }
                    }

                    zipOutputStream.Finish();
                    return zipStream.ToArray();
                }
            }
        }

        private void PersistLiveloxEventIdToDB(string liveloxImportableEventId)
        {
            var eventDB = controller.GetEventDB();
            var undoMgr = controller.GetUndoMgr();
            const int commandNumber = 27635; // what number to use here?
            undoMgr.BeginCommand(commandNumber, CommandNameText.SetLiveloxImportableEventId);
            ChangeEvent.SetLiveloxImportableEventId(eventDB, liveloxImportableEventId);
            undoMgr.EndCommand(commandNumber);
        }

        private void PersistUserList(User user)
        {
            var settings = settingsProvider.LoadSettings();
            
            // the user is to be remembered,
            // place it first in the list
            settings.Users = new[] { user }
                .Concat(settings.Users.Where(o => o.PersonId != user.PersonId))
                .ToArray();
            settingsProvider.SaveSettings(settings);
        }

        private User? GetSelectedUser()
        {
            if (SelectedUser == null || SelectedUser.PersonId == -1)
            {
                return null;
            }
            return SelectedUser;
        }

        private static Task<LiveloxApiCall<T>> AwaitApiCall<T>(Action<Action<LiveloxApiCall<T>>> startCall)
        {
            var completion = new TaskCompletionSource<LiveloxApiCall<T>>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                startCall(call => completion.TrySetResult(call));
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
            return completion.Task;
        }

        private void PostToUi(Action action)
        {
            var dispatcher = Services.ServiceProvider.GetService(typeof(IEventDispatcherService)) as IEventDispatcherService;
            if (dispatcher == null)
                action();
            else
                dispatcher.PostMessage(action);
        }

        private void HandleConsentError(Exception ex)
        {
            ProgressLoading = false;
            ProgressError = true;
            ProgressColor = "Red";
            ProgressValue = 1;
            ProgressMessage = ex.Message ?? LiveloxResources.UnknownError;
            OnEnterPage(WizardPage.Call);
        }

        private void HandleFinalError(Exception ex)
        {
            if (ex is StatusCodeException statusException && statusException.StatusCode == HttpStatusCode.Unauthorized ||
                ex is OAuth2Exception oauthException && oauthException.StatusCode == HttpStatusCode.Unauthorized)
            {
                var failedPersonId = SelectedUser?.PersonId;
                var settings = settingsProvider.LoadSettings();
                settings.Users = settings.Users.Where(user => user.PersonId != failedPersonId).ToArray();
                settingsProvider.SaveSettings(settings);
                LoadAvailableUsers();
            }

            var message = (ex is StatusCodeException || ex is OAuth2Exception) &&
                ((ex as StatusCodeException)?.StatusCode == HttpStatusCode.Unauthorized ||
                 (ex as OAuth2Exception)?.StatusCode == HttpStatusCode.Unauthorized)
                ? LiveloxResources.UnauthorizedMessage
                : ex.Message ?? LiveloxResources.UnknownError;
            FinalErrorMessage = message;
            ProgressMessage = message;
            ProgressLoading = false;
            ProgressError = true;
            ProgressColor = "Red";
            ProgressValue = 1;
            HasFinalError = true;
            OnEnterPage(WizardPage.Final);
        }

        private LiveloxApiClient CreateLiveloxApiClient(OAuth2TokenInformation? tokenInformation)
        {
            currentApiClient?.Dispose();
            currentApiClient = new LiveloxApiClient(tokenInformation, OnApiClientRequestCreated, OnApiClientRequestCompleted);
            return currentApiClient;
        }

        private void HandleError(Exception ex)
        {
            string message;
            if ((ex as StatusCodeException)?.StatusCode == HttpStatusCode.Unauthorized ||
                (ex as OAuth2Exception)?.StatusCode == HttpStatusCode.Unauthorized)
            {
                // Authorization problem, remove user
                var settings = settingsProvider.LoadSettings();
                settings.Users = settings.Users.Skip(1).ToArray();
                settingsProvider.SaveSettings(settings);
                message = LiveloxResources.UnauthorizedMessage;
            }
            else
            {
                message = ex?.Message ?? LiveloxResources.UnknownError;
            }
            ProgressMessage = message;
            //UpdateDialogState(LiveloxDialogType.Error);
        }

        public async Task InfoMessage(string message)
        {
            MessageBoxDialogViewModel vm = new MessageBoxDialogViewModel
            {
                Message = message,
                Buttons = MessageBoxButtons.Ok,
                DefaultButton = MessageBoxButton.Ok,
                Icon = MessageBoxIcon.Information
            };
            await Services.DialogService.ShowDialogAsync(vm);
        }

        public async Task WarningMessage(string message)
        {
            MessageBoxDialogViewModel vm = new MessageBoxDialogViewModel
            {
                Message = message,
                Buttons = MessageBoxButtons.Ok,
                DefaultButton = MessageBoxButton.Ok,
                Icon = MessageBoxIcon.Warning
            };
            await Services.DialogService.ShowDialogAsync(vm);
        }

        public async Task ErrorMessage(string message)
        {
            MessageBoxDialogViewModel vm = new MessageBoxDialogViewModel
            {
                Message = message,
                Buttons = MessageBoxButtons.Ok,
                DefaultButton = MessageBoxButton.Ok,
                Icon = MessageBoxIcon.Error
            };
            await Services.DialogService.ShowDialogAsync(vm);
        }

        public async Task<bool> OKCancelMessage(string message, bool okDefault)
        {
            MessageBoxDialogViewModel vm = new MessageBoxDialogViewModel
            {
                Message = message,
                Buttons = MessageBoxButtons.OkCancel,
                DefaultButton = okDefault ? MessageBoxButton.Ok : MessageBoxButton.Cancel,
                Icon = MessageBoxIcon.Question
            };
            await Services.DialogService.ShowDialogAsync(vm);
            return vm.ChosenButton == MessageBoxButton.Ok;
        }

        public async Task<YesNoCancel> YesNoCancelQuestion(string message, bool yesDefault)
        {
            MessageBoxDialogViewModel vm = new MessageBoxDialogViewModel
            {
                Message = message,
                Buttons = MessageBoxButtons.YesNoCancel,
                DefaultButton = yesDefault ? MessageBoxButton.Yes : MessageBoxButton.No,
                Icon = MessageBoxIcon.Question
            };
            await Services.DialogService.ShowDialogAsync(vm);
            if (vm.ChosenButton == MessageBoxButton.Yes)
                return YesNoCancel.Yes;
            else if (vm.ChosenButton == MessageBoxButton.No)
                return YesNoCancel.No;
            else
                return YesNoCancel.Cancel;
        }

        public async Task<bool> YesNoQuestion(string message, bool yesDefault)
        {
            MessageBoxDialogViewModel vm = new MessageBoxDialogViewModel
            {
                Message = message,
                Buttons = MessageBoxButtons.YesNo,
                DefaultButton = yesDefault ? MessageBoxButton.Yes : MessageBoxButton.No,
                Icon = MessageBoxIcon.Question
            };
            await Services.DialogService.ShowDialogAsync(vm);
            return vm.ChosenButton == MessageBoxButton.Yes;
        }

        private void ShowEvent()
        {
            if (existingImportableEvent?.Link != null)
            {
                ShowUrlInBrowser(existingImportableEvent.Link.LiveloxShowEventUrl);
            }
        }

        private void EditEvent()
        {
            if (existingImportableEvent?.Link != null)
            {
                ShowUrlInBrowser(existingImportableEvent.Link.LiveloxEditEventUrl);
            }
        }

        private static void ShowUrlInBrowser(string url)
        {
            // Opens request in the browser.
            //Services.WebsiteLauncher.ShowWebsite(url);
            var processInfo = new System.Diagnostics.ProcessStartInfo(url)
            {
                UseShellExecute = true
            };
            System.Diagnostics.Process.Start(processInfo);
        }

        private void OnApiClientRequestCreated(IAbortable call)
        {
            ongoingCalls.Add(call);
        }

        private void OnApiClientRequestCompleted(IAbortable call)
        {
            ongoingCalls.Remove(call);
        }

        public void Abort()
        {
            var callsToAbort = ongoingCalls.ToArray();
            foreach (var call in callsToAbort)
            {
                call.Abort();
                ongoingCalls.Remove(call);
            }

            if (currentApiClient != null)
            {
                currentApiClient.Abort();
            }
        }
    }
}