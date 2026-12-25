// On a PC the app runs up into the title bar: no title strip, the caption buttons (minimize,
// maximize, close) float over the app on a transparent background. Windows keeps that top
// strip for dragging the window, so content stays out of it: most pages start below it, and the
// main page lets only its backgrounds (the acrylic list, the chat) run under it.
// Phones (and Continuum, which has no title bar) are unchanged.
using System;
using Windows.ApplicationModel.Core;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RetroTel
{
    static class TitleBar
    {
        static bool _on;

        /// <summary>The strip Windows keeps at the top for dragging and the caption buttons, in px (0 when there is none).</summary>
        public static double Inset { get; private set; }

        public static event EventHandler InsetChanged;

        public static void SetUp(Frame frame)
        {
#if !WINDOWS_PHONE_APP
            if (Windows.System.Profile.AnalyticsInfo.VersionInfo.DeviceFamily != "Windows.Desktop") return;
            var core = CoreApplication.GetCurrentView().TitleBar;
            core.ExtendViewIntoTitleBar = true;
            _on = true;
            var bar = ApplicationView.GetForCurrentView().TitleBar;
            bar.ButtonBackgroundColor = Colors.Transparent;
            bar.ButtonInactiveBackgroundColor = Colors.Transparent;
            ApplyColors();
            Action update = () =>
            {
                Inset = core.IsVisible ? core.Height : 0;
                ApplyToFrame(frame);
                InsetChanged?.Invoke(null, EventArgs.Empty);
            };
            core.LayoutMetricsChanged += (s, e) => update();
            core.IsVisibleChanged += (s, e) => update();
            frame.Navigated += (s, e) => ApplyToFrame(frame);
            frame.Background = (Windows.UI.Xaml.Media.Brush)Application.Current.Resources["ApplicationPageBackgroundThemeBrush"];
            update();
#endif
        }

        // pages start below the strip; the main page handles it itself
        static void ApplyToFrame(Frame frame)
        {
            frame.Padding = new Thickness(0, frame.Content is MainPage ? 0 : Inset, 0, 0);
        }

        /// <summary>Caption button glyphs in the app's theme (light or dark), since their background is see-through.</summary>
        public static void ApplyColors()
        {
#if !WINDOWS_PHONE_APP
            if (!_on) return;
            var bar = ApplicationView.GetForCurrentView().TitleBar;
            string choice = App.ThemeChoice;
            bool dark = choice == "dark" || choice == "" && Application.Current.RequestedTheme == ApplicationTheme.Dark;
            Color fore = dark ? Colors.White : Colors.Black;
            bar.ButtonForegroundColor = fore;
            bar.ButtonHoverForegroundColor = fore;
            bar.ButtonPressedForegroundColor = fore;
            bar.ButtonInactiveForegroundColor = dark ? Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x99, 0, 0, 0);
            bar.ButtonHoverBackgroundColor = dark ? Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x33, 0, 0, 0);
            bar.ButtonPressedBackgroundColor = dark ? Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x66, 0, 0, 0);
#endif
        }
    }
}
