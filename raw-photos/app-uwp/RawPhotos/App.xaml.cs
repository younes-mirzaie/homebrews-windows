// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RawPhotos
{
    sealed partial class App : Application
    {
        public static PhotoLibrary Photos { get; private set; }
        public static WebHost Web { get; private set; }

        public App()
        {
            InitializeComponent();
            UnhandledException += (s, e) => { e.Handled = true; };   // a stray failed load must not close the app
            Suspending += async (s, e) =>
            {
                var wait = e.SuspendingOperation.GetDeferral();
                try { if (Web != null) await Web.PauseAsync(); } finally { wait.Complete(); }
            };
            // Resuming alone would miss it when a background task had already woken the app
            Resuming += async (s, e) => { if (Web != null) await Web.ResumeAsync(); };
            LeavingBackground += async (s, e) => { if (Web != null) await Web.ResumeAsync(); };
        }

        static void Prepare()
        {
            if (Photos != null) return;
            Photos = new PhotoLibrary();
            Web = new WebHost(Photos);
        }

        /// <summary>Windows starts the app without its window when a linked computer connects.</summary>
        protected override async void OnBackgroundActivated(BackgroundActivatedEventArgs e)
        {
            var wait = e.TaskInstance.GetDeferral();
            try { Prepare(); await Web.RunInBackgroundAsync(e.TaskInstance); }
            catch (Exception x) { System.Diagnostics.Debug.WriteLine("background: " + x); }
            finally { wait.Complete(); }
        }

        protected override async void OnLaunched(LaunchActivatedEventArgs e)
        {
            var frame = Window.Current.Content as Frame;
            if (frame == null)
            {
                Prepare();
                Web.ShowIn(Window.Current.Dispatcher);
                frame = new Frame();
                frame.Navigated += (s, a) => SystemNavigationManager.GetForCurrentView().AppViewBackButtonVisibility =
                    frame.CanGoBack ? AppViewBackButtonVisibility.Visible : AppViewBackButtonVisibility.Collapsed;
                SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) =>
                {
                    if (a.Handled || !frame.CanGoBack) return;
                    a.Handled = true;
                    frame.GoBack();
                };
                Window.Current.Content = frame;
            }
            if (e.PrelaunchActivated) return;
            if (frame.Content == null)
            {
                frame.Navigate(typeof(MainPage));
                if (WelcomePage.IsNew) frame.Navigate(typeof(WelcomePage));
            }
            Window.Current.Activate();
            await Web.ResumeAsync();
        }
    }
}
