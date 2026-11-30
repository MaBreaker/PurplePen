using Avalonia.Controls;
using Avalonia.Interactivity;
using AvUtil;
using PurplePen;
using PurplePen.Graphics2D;
using PurplePen.MapModel;
using SkiaSharp;
using System.Drawing;
using System;
using PurplePen.ViewModels.Livelox;

namespace AvPurplePen.Views.Livelox
{
    /// <summary>Wizard page. Binds to LiveloxWizardViewModel.</summary>
    public partial class LiveloxTitlePage : UserControl
    {
        public LiveloxTitlePage()
        {
            InitializeComponent();
        }

        /// <summary>
        /// Opens the Livelox website in the default browser.
        /// </summary>
        private async void LiveloxLink_Click(object? sender, RoutedEventArgs e)
        {
            if (DataContext is not LiveloxWizardViewModel vm)
                return;

            await Services.WebsiteLauncher.ShowWebsite(vm.AboutLiveloxUrl);
        }

        /// <summary>
        /// Repaint the logo panel with the Livelox logo.
        /// </summary>
        private void LiveloxPanel_Paint(object? sender, SkiaDrawingView.PaintEventArgs e)
        {
            // Drawing in design mode causes the designer to crash.
            e.Canvas.Clear(SKColors.Empty);
            IGraphicsBitmap liveloxImage = ImageResources.LiveloxImage;
            Skia_GraphicsTarget panel = new Skia_GraphicsTarget(e.Canvas, false);
            panel.DrawBitmap(liveloxImage, new RectangleF(0, 0, Convert.ToSingle(e.LogicalSize.Width), Convert.ToSingle(e.LogicalSize.Height)), BitmapScaling.HighQuality);
        }
    }
}
