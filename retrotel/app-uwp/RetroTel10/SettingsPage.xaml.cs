using System;
using System.Linq;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;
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

        /// <summary>Navigation parameter: shown as the main screen's Settings tab, under its own pivot header.</summary>
        public const string InTab = "tab";

        // in the tab this page sits in a frame of its own; other pages open in the app's frame
        Frame Root { get { return Window.Current.Content as Frame ?? Frame; } }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter as string == InTab) { TitleRow.Height = new GridLength(0); TitleBlock.Visibility = Visibility.Collapsed; }
            var s = TgSession.Storage;
            s.Load();
            NameText.Text = string.IsNullOrEmpty(s.CurrentUserName) ? "Telegram user" : s.CurrentUserName;
            PhoneText.Text = string.IsNullOrEmpty(s.CurrentUserPhone) ? "" : "+" + s.CurrentUserPhone;
            MeInitials.Text = Ui.Initials(NameText.Text);
            if (TgApi.SelfId != 0) MeCircle.Fill = PeerColors.Avatar(TgApi.SelfId);
            ShowOtherAccounts();
            var me = LoadMeAsync();
            var v = Package.Current.Id.Version;
            VersionText.Text = string.Format("RetroTel {0}.{1}.{2}", v.Major, v.Minor, v.Build);
            _loading = true;
            string theme = App.ThemeChoice;
            (theme == "light" ? ThemeLight : theme == "dark" ? ThemeDark : ThemeSystem).IsChecked = true;
#if !WINDOWS_PHONE_APP
            ShowAccent();
#endif
            _loading = false;
            var u = LoadStarsAsync();
        }

        StarsStatus _stars;

        async Task LoadStarsAsync()
        {
            try
            {
                await TgSession.EnsureConnectedAsync();
                var svc = new StarsService(TgSession.RpcEngine);
                _stars = await svc.GetStatusAsync();
                StarsText.Text = _stars.Balance + " \u2B50, tap for history";
                PremiumText.Text = await svc.IsPremiumAsync() ? "On. Manage it in @PremiumBot" : "Off. Get it or buy Stars in @PremiumBot";
            }
            catch { StarsText.Text = "Couldn't load"; }
        }

        // your picture next to your name
        async Task LoadMeAsync()
        {
            try
            {
                await TgSession.EnsureConnectedAsync();
                var r = await TgSession.RpcEngine.CallAsync(Tl.New("users.getUsers", "id", new System.Collections.Generic.List<object> { Tl.New("inputUserSelf") }), 10000);
                var list = r as System.Collections.Generic.List<object>;
                var info = TgApi.UserInfo(list != null && list.Count > 0 ? list[0] as TlObject : null);
                if (info == null || info.PhotoId == 0) return;
                byte[] bytes = await new MediaService(TgSession.RpcEngine).LoadAvatarBytesAsync(info.Id, info.AccessHash, 1, info.PhotoId);
                var image = await Ui.ImageAsync(bytes, 128);
                if (image == null) return;
                MeImage.ImageSource = image;
                MePicture.Visibility = Visibility.Visible;
            }
            catch { /* initials stay */ }
        }

        async void Source_Click(object sender, RoutedEventArgs e)
        {
            await Windows.System.Launcher.LaunchUriAsync(new Uri("https://github.com/younes-mirzaie/homebrews-windows/tree/main/retrotel"));
        }

        async void Licenses_Click(object sender, RoutedEventArgs e)
        {
            await Ui.AlertAsync(LicenseText.Text, "Licenses");
        }

        async void StarsHistory_Click(object sender, RoutedEventArgs e)
        {
            if (_stars == null) return;
            if (_stars.History.Count == 0) { await Ui.AlertAsync("No Stars spent or received yet.", "Stars history"); return; }
            var panel = new StackPanel();
            foreach (var t in _stars.History)
            {
                var row = new Grid { Margin = new Thickness(0, 6, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var left = new StackPanel();
                left.Children.Add(new TextBlock { Text = t.Title, Style = (Style)Application.Current.Resources["BodyTextBlockStyle"], TextWrapping = TextWrapping.Wrap });
                left.Children.Add(new TextBlock { Text = t.DateText, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], Opacity = 0.7 });
                var amount = new TextBlock { Text = t.AmountText, Style = (Style)Application.Current.Resources["BaseTextBlockStyle"], Margin = new Thickness(12, 0, 0, 0) };
                Grid.SetColumn(amount, 1);
                row.Children.Add(left);
                row.Children.Add(amount);
                panel.Children.Add(row);
            }
            await new ContentDialog
            {
                Title = "Stars history",
                Content = new ScrollViewer { Content = panel, MaxHeight = 400 },
                PrimaryButtonText = "Close"
            }.ShowAsync();
        }

        async void Gifts_Click(object sender, RoutedEventArgs e)
        {
            await ProfilePage.ShowGiftsAsync(TgApi.SelfId, 0, 1, "My gifts");
        }

        // who sees it is set in Telegram's privacy settings (contacts by default)
        async void Birthday_Click(object sender, RoutedEventArgs e)
        {
            var date = new DatePicker { Header = "Date", Date = new DateTimeOffset(new DateTime(2000, 1, 1)), Margin = new Thickness(0, 0, 0, 8) };
            var year = new CheckBox { Content = "Show the year", IsChecked = true };
            var remove = new CheckBox { Content = "Remove my birthday" };
            remove.Checked += (s, a) => date.IsEnabled = year.IsEnabled = false;
            remove.Unchecked += (s, a) => date.IsEnabled = year.IsEnabled = true;
            var panel = new StackPanel();
            panel.Children.Add(date);
            panel.Children.Add(year);
            panel.Children.Add(remove);
            panel.Children.Add(new TextBlock { Text = "Your contacts see it on your profile.", TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 8, 0, 0) });
            var dialog = new ContentDialog { Title = "My birthday", Content = panel, PrimaryButtonText = "Save", SecondaryButtonText = "Cancel" };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            bool clear = remove.IsChecked == true;
            try
            {
                await TgSession.EnsureConnectedAsync();
                var d = date.Date.Date;
                var contacts = new MetroTelegram.TL.ContactsService(TgSession.RpcEngine);
                if (clear) await contacts.SetMyBirthdayAsync(0, 0, 0);
                else await contacts.SetMyBirthdayAsync(d.Day, d.Month, year.IsChecked == true ? d.Year : 0);
                await Ui.AlertAsync(clear ? "Your birthday is removed." : "Saved.", "My birthday");
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't save your birthday.", ex); }
        }

        void Business_Click(object sender, RoutedEventArgs e) { Root.Navigate(typeof(BusinessPage)); }

        async void BuyStars_Click(object sender, RoutedEventArgs e)
        {
            if (!await Links.OpenChatAsync("PremiumBot", null))
                await Ui.AlertAsync("Couldn't open @PremiumBot. Check your connection and try again.");
        }

        bool _loading;

        void Theme_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            App.ThemeChoice = (sender as FrameworkElement)?.Tag as string ?? "";
        }

#if !WINDOWS_PHONE_APP
        // ---- accent color: the Windows one, or one of the Windows 10 swatches ----

        void ShowAccent()
        {
            string choice = Accent.Choice;
            (choice == "" ? AccentWindows : AccentCustom).IsChecked = true;
            AccentSwatches.Children.Clear();
            string current = choice == "" ? null : choice;
            foreach (var hex in Accent.Swatches)
            {
                var b = new Button
                {
                    Width = 40, Height = 40, Padding = new Thickness(0), BorderThickness = new Thickness(0), Tag = hex,
                    Background = new Windows.UI.Xaml.Media.SolidColorBrush(Accent.Parse(hex)),
                    Content = hex == current ? new FontIcon { Glyph = "\uE73E", FontSize = 16, Foreground = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.White) } : null,
                };
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(b, "Accent color " + hex);
                b.Click += Swatch_Click;
                AccentSwatches.Children.Add(b);
            }
            AccentSwatches.Visibility = choice == "" ? Visibility.Collapsed : Visibility.Visible;
        }

        void AccentWindows_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Accent.Choice = "";
            ShowAccent();
        }

        void AccentCustom_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            AccentSwatches.Visibility = Visibility.Visible;
        }

        void Swatch_Click(object sender, RoutedEventArgs e)
        {
            Accent.Choice = (sender as FrameworkElement)?.Tag as string ?? "";
            _loading = true;
            ShowAccent();
            _loading = false;
        }
#endif

        // the other accounts signed in on this phone, one tap to switch
        void ShowOtherAccounts()
        {
            OtherAccounts.Children.Clear();
            foreach (var a in AuthKeyStorage.SignedInAccounts())
            {
                if (a.Slot == TgSession.Storage.Slot) continue;
                string name = string.IsNullOrEmpty(a.CurrentUserName) ? "+" + a.CurrentUserPhone : a.CurrentUserName;
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(new TextBlock { Text = name, Style = (Style)Application.Current.Resources["BodyTextBlockStyle"], TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis });
                text.Children.Add(new TextBlock { Text = "Switch to this account", Style = (Style)Application.Current.Resources["SecondaryText"] });
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.Children.Add(new FontIcon { FontFamily = (Windows.UI.Xaml.Media.FontFamily)Application.Current.Resources["IconFont"], Glyph = Ui.Glyph("\uE748"), FontSize = 20, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center });
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);
                var row = new Button { Style = (Style)Resources["SettingRow"], Tag = a.Slot, Content = grid };
                row.Click += (s, e) => SwitchTo((int)((Button)s).Tag);
                OtherAccounts.Children.Add(row);
            }
            int free = AuthKeyStorage.FreeSlot();
            AddAccountButton.Visibility = free >= 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        internal static void SwitchTo(int slot)
        {
            TgSession.SwitchAccount(slot);
            MainPage.Model.Dialogs.Clear();
            App.StartOver(typeof(MainPage));
        }

        void AddAccount_Click(object sender, RoutedEventArgs e) { AddAccount(); }

        internal static void AddAccount()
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
