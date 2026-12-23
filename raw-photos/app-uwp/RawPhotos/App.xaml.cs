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
            Suspending += (s, e) => Web?.Pause();
            Resuming += async (s, e) => { if (Web != null) await Web.ResumeAsync(); };
        }

        protected override async void OnLaunched(LaunchActivatedEventArgs e)
        {
            var frame = Window.Current.Content as Frame;
            if (frame == null)
            {
                Photos = new PhotoLibrary();
                Web = new WebHost(Photos, Window.Current.Dispatcher);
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
            if (frame.Content == null) frame.Navigate(typeof(MainPage));
            Window.Current.Activate();
            await Web.ResumeAsync();
        }
    }
}
