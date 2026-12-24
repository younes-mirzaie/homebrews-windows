// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System;
using System.Globalization;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RawPhotos
{
    /// <summary>Turns web access on and links and unlinks computers.</summary>
    public sealed partial class WebPage : Page
    {
        bool _filling;

        public WebPage()
        {
            InitializeComponent();
            var v = Package.Current.Id.Version;
            VersionText.Text = "Rawzy " + v.Major + "." + v.Minor + "." + v.Build;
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
            BackgroundSwitch.IsOn = App.Web.Background;
            _filling = false;
            Details.Visibility = App.Web.On ? Visibility.Visible : Visibility.Collapsed;
            BackgroundText.Text = App.Web.Background
                ? "Linked computers copy new photos when the phone is awake or charging, even if this app is closed."
                : "Keep this app open while copying.";
            string ip = WebHost.Address;
            AddressText.Text = App.Web.Problem ?? (ip == null ? "Connect the phone to Wi-Fi" : ip + ":" + WebHost.Port);
            CodeText.Text = App.Web.Pairing.Code;
            ShowDevices();
        }

        void ShowDevices()
        {
            var all = App.Web.Pairing.Devices;
            Linked.Visibility = all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Devices.Children.Clear();
            foreach (var d in all)
            {
                string name = d.Name.Length > 0 ? d.Name : "Computer or browser";
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis });
                text.Children.Add(new TextBlock { Text = LastUsed(d.Seen), Style = (Style)Application.Current.Resources["Note"] });
                var unlink = new Button { Content = "Unlink", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                AutomationProperties.SetName(unlink, "Unlink " + name);
                string id = d.Id;
                unlink.Click += async (s, e) => { if (await AskUnlinkAsync(name)) App.Web.Pairing.Unlink(id); };
                Grid.SetColumn(unlink, 1);
                var row = new Grid { MinHeight = 60 };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(text);
                row.Children.Add(unlink);
                Devices.Children.Add(row);
            }
        }

        static string LastUsed(DateTime day)
        {
            if (day == default(DateTime)) return "Linked with an older version";
            int ago = (DateTime.UtcNow.Date - day).Days;
            return ago <= 0 ? "Last used today" : ago == 1 ? "Last used yesterday" : "Last used " + day.ToString("MMMM d, yyyy", new CultureInfo("en-US"));
        }

        static async Task<bool> AskUnlinkAsync(string name)
        {
            var d = new ContentDialog
            {
                Title = "Unlink " + name + "?",
                Content = "It can't get photos from this phone until you link it again. Photos it already has stay there.",
                PrimaryButtonText = "Unlink",
                SecondaryButtonText = "Cancel"
            };
            return await d.ShowAsync() == ContentDialogResult.Primary;
        }

        async void Switch_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_filling) await App.Web.SetOnAsync(Switch.IsOn);
        }

        async void Background_Toggled(object sender, RoutedEventArgs e)
        {
            if (_filling) return;
            bool allowed = await App.Web.SetBackgroundAsync(BackgroundSwitch.IsOn);
            Fill();
            if (!allowed) BackgroundText.Text = "The phone doesn't allow it. In its Settings, open Privacy, then Background apps, and turn on Rawzy.";
        }

        void Scan_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(ScanPage)); }
    }
}
