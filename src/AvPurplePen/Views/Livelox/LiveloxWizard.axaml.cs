using Avalonia.Controls;
using Avalonia.Interactivity;
using AvUtil;
using PurplePen;
using PurplePen.Graphics2D;
using PurplePen.MapModel;
using PurplePen.ViewModels;
using PurplePen.ViewModels.Livelox;
using SkiaSharp;
using System;
using System.Drawing;
using System.Threading.Tasks;
using Tmds.DBus.Protocol;

namespace AvPurplePen.Views.Livelox
{
    /// <summary>
    /// Dialog for publishing events to Livelox.
    /// Avalonian cross-platform implementation.
    ///
    /// Migrated from WinForms PurplePen/Livelox/PublishToLiveloxDialog.cs.
    /// </summary>
    public partial class LiveloxWizard : Window
    {
        private LiveloxWizardViewModel? subscribedViewModel; 
        
        public LiveloxWizard()
        {
            InitializeComponent();
            //Opened += LiveloxWizard_Opened;
            DataContextChanged += OnDataContextChanged;
        }

        /*
        private async void LiveloxWizard_Opened(object? sender, EventArgs e)
        {
            if (DataContext is LiveloxWizardViewModel vm)
            {
                vm.LoadAvailableUsers();
                vm.RequestClose += LiveloxWizard_Close;
                await vm.InitializeImportableEventAsync();
            }
        }

        private async void LiveloxWizard_Close(object? sender, EventArgs e)
        {
            // TODO: axaml object has now two events Click and Command, from which other should be removed to avoid confusion.
            //       Command is the preferred way to handle button clicks in MVVM pattern.
            if (DataContext is LiveloxWizardViewModel vm)
            {
                vm.RequestClose -= LiveloxWizard_Close;
                vm.Abort();
            }
            Close();
        }
        */

        /// <summary>
        /// Subscribes to the ViewModel's RequestClose event so the window closes
        /// with the correct result when the wizard finishes or is cancelled.
        /// </summary>
        private async void OnDataContextChanged(object? sender, EventArgs e)
        {
            if (subscribedViewModel != null)
                subscribedViewModel.RequestClose -= OnRequestClose;

            subscribedViewModel = DataContext as LiveloxWizardViewModel;

            if (subscribedViewModel != null)
            {
                subscribedViewModel.LoadAvailableUsers();
                subscribedViewModel.RequestClose += OnRequestClose;
                await subscribedViewModel.InitializeImportableEventAsync();
            }
        }

        /// <summary>Closes the dialog with the given result.</summary>
        private async void OnRequestClose(bool result)
        {
            Close(result);
        }

    }

}