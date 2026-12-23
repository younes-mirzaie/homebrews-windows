// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System;
using Windows.ApplicationModel;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RawPhotos
{
    /// <summary>Turns web access on and shows the address and code.</summary>
    public sealed partial class WebPage : Page
    {
        bool _filling;

        public WebPage()
        {
            InitializeComponent();
            var v = Package.Current.Id.Version;
            VersionText.Text = "Raw Photos " + v.Major + "." + v.Minor + "." + v.Build;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            App.Web.Changed += Fill;
            Fill();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e) { App.Web.Changed -= Fill; }

        void Fill()
        {
            _filling = true;
            Switch.IsOn = App.Web.On;
            _filling = false;
            Details.Visibility = App.Web.On ? Visibility.Visible : Visibility.Collapsed;
            string ip = WebHost.Address;
            AddressText.Text = App.Web.Problem ?? (ip == null ? "Connect the phone to Wi-Fi" : ip + ":" + WebHost.Port);
            CodeText.Text = App.Web.Pairing.Code;
            Forget.Visibility = App.Web.Pairing.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        async void Switch_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_filling) await App.Web.SetOnAsync(Switch.IsOn);
        }

        void Forget_Click(object sender, RoutedEventArgs e) { App.Web.Pairing.ForgetAll(); }
    }
}
