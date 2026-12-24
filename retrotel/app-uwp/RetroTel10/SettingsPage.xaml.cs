using System;
using MetroTelegram;
using MetroTelegram.Crypto;
using Windows.ApplicationModel;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RetroTel
{
    public sealed partial class SettingsPage : Page
    {
        public SettingsPage() { InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            var s = TgSession.Storage;
            s.Load();
            NameText.Text = string.IsNullOrEmpty(s.CurrentUserName) ? "Telegram user" : s.CurrentUserName;
            PhoneText.Text = string.IsNullOrEmpty(s.CurrentUserPhone) ? "" : "+" + s.CurrentUserPhone;
            ShowOtherAccounts();
            var v = Package.Current.Id.Version;
            VersionText.Text = string.Format("RetroTel {0}.{1}.{2}", v.Major, v.Minor, v.Build);
            _loading = true;
            string theme = App.ThemeChoice;
            (theme == "light" ? ThemeLight : theme == "dark" ? ThemeDark : ThemeSystem).IsChecked = true;
            _loading = false;
        }

        bool _loading;

        void Theme_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            App.ThemeChoice = (sender as FrameworkElement)?.Tag as string ?? "";
        }

        // the other accounts signed in on this phone, one tap to switch
        void ShowOtherAccounts()
        {
            OtherAccounts.Children.Clear();
            foreach (var a in AuthKeyStorage.SignedInAccounts())
            {
                if (a.Slot == TgSession.Storage.Slot) continue;
                var row = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 0, 0, 8),
                    Tag = a.Slot,
                    Content = "Switch to " + (string.IsNullOrEmpty(a.CurrentUserName) ? "+" + a.CurrentUserPhone : a.CurrentUserName)
                };
                row.Click += (s, e) => SwitchTo((int)((Button)s).Tag);
                OtherAccounts.Children.Add(row);
            }
            int free = AuthKeyStorage.FreeSlot();
            AddAccountButton.Visibility = free >= 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        static void SwitchTo(int slot)
        {
            TgSession.SwitchAccount(slot);
            MainPage.Model.Dialogs.Clear();
            App.StartOver(typeof(MainPage));
        }

        void AddAccount_Click(object sender, RoutedEventArgs e)
        {
            int free = AuthKeyStorage.FreeSlot();
            if (free < 0) return;
            SignInPage.ReturnSlot = TgSession.Storage.Slot;
            TgSession.SwitchAccount(free);
            MainPage.Model.Dialogs.Clear();
            App.StartOver(typeof(SignInPage));
        }

        async void SignOut_Click(object sender, RoutedEventArgs e)
        {
            string who = string.IsNullOrEmpty(TgSession.Storage.CurrentUserName) ? "this account" : TgSession.Storage.CurrentUserName;
            if (!await Ui.ConfirmAsync("Sign out " + who + " on this device? Your chats stay in your Telegram account.", "Sign out", "Sign out")) return;
            SignOutButton.IsEnabled = false;
            try { await TgSession.SignOutAsync(); }
            catch { /* signed out here even if Telegram couldn't be told */ }
            MainPage.Model.Dialogs.Clear();
            // another account still signed in here takes over
            App.StartOver(TgSession.SwitchToAnyAccount() ? typeof(MainPage) : typeof(SignInPage));
        }
    }
}
