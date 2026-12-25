// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RawPhotos
{
    /// <summary>Shown once, over the grid: what to do with copied photos, then how to link a computer.</summary>
    public sealed partial class WelcomePage : Page
    {
        const string Seen = "welcomed";

        public static bool IsNew { get { return !ApplicationData.Current.LocalSettings.Values.ContainsKey(Seen); } }

        public WelcomePage()
        {
            InitializeComponent();
            BackgroundSwitch.IsOn = App.Web.Background;
            ClearSwitch.IsOn = App.Photos.Clearing.Days > 0;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            ApplicationData.Current.LocalSettings.Values[Seen] = true;
            App.Web.Changed += ShowAddress;
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e) { App.Web.Changed -= ShowAddress; }

        void ShowAddress()
        {
            string ip = WebHost.Address;
            AddressText.Text = App.Web.Problem ?? (ip == null ? "Connect the phone to Wi-Fi" : ip + ":" + WebHost.Port);
        }

        async void Next_Click(object sender, RoutedEventArgs e)
        {
            if (Computer.Visibility == Visibility.Visible)
            {
                Frame.Navigate(typeof(ScanPage));
                Frame.BackStack.RemoveAt(Frame.BackStack.Count - 1);   // from there on to the grid
                return;
            }
            NextButton.IsEnabled = false;
            if (ClearSwitch.IsOn != App.Photos.Clearing.Days > 0) App.Photos.Clearing.SetDays(ClearSwitch.IsOn ? 30 : 0);
            if (BackgroundSwitch.IsOn != App.Web.Background && !await App.Web.SetBackgroundAsync(BackgroundSwitch.IsOn))
                ProblemText.Text = "The phone doesn't allow syncing in the background. " + WebPage.HowToAllow;
            await App.Web.SetOnAsync(true);   // a computer can't find the phone without it
            TitleText.Text = "YOUR COMPUTER";
            Choices.Visibility = Visibility.Collapsed;
            Computer.Visibility = Visibility.Visible;
            NextButton.Content = "Scan QR code";
            NextButton.IsEnabled = true;
            ShowAddress();
        }

        void Skip_Click(object sender, RoutedEventArgs e) { Frame.GoBack(); }
    }
}
