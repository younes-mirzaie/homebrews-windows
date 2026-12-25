// Sign-in: phone number, then the code, then the two-step verification password if the account
// has one. The same calls as the 8.1 app's AuthPage (TL/AuthService.cs, shared). Or a QR code
// that Telegram on another device scans (Settings > Devices > Link Desktop Device).
using System;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.Crypto;
using MetroTelegram.TL;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace RetroTel
{
    public sealed partial class SignInPage : Page
#if WINDOWS_PHONE_APP
        , IBackHandler
#endif
    {
        enum Step { Phone, Code, Password, Qr }
        Step _step = Step.Phone;
        bool _busy;

        AuthService _auth;
        string _phone, _codeHash;
        PasswordKdfParams _kdf;
        DispatcherTimer _qrTimer;
        bool _qrBusy;
        UpdatesService _qrUpdates;

        public SignInPage()
        {
            InitializeComponent();
            Loaded += (s, e) => PhoneBox.Focus(FocusState.Programmatic);
        }

        /// <summary>While adding a second account: the account to go back to if the sign-in is cancelled.</summary>
        public static int ReturnSlot = -1;

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            CancelAdd.Visibility = ReturnSlot >= 0 ? Visibility.Visible : Visibility.Collapsed;
#if !WINDOWS_PHONE_APP
            SystemNavigationManager.GetForCurrentView().BackRequested += OnBack;
#endif
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            StopQr();
#if !WINDOWS_PHONE_APP
            SystemNavigationManager.GetForCurrentView().BackRequested -= OnBack;
#endif
            base.OnNavigatedFrom(e);
        }

        // Back from the code or password step returns to the phone number
#if WINDOWS_PHONE_APP
        public bool HandleBack()
        {
            if (_busy) return true;
            if (_step == Step.Phone) { if (ReturnSlot >= 0) { CancelAdd_Click(null, null); return true; } return false; }
            ShowStep(Step.Phone);
            return true;
        }
#else
        void OnBack(object sender, BackRequestedEventArgs e)
        {
            if (e.Handled || _busy) return;
            if (_step == Step.Phone) { if (ReturnSlot >= 0) { e.Handled = true; CancelAdd_Click(null, null); } return; }
            e.Handled = true;
            ShowStep(Step.Phone);
        }
#endif

        void CancelAdd_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || ReturnSlot < 0) return;
            int back = ReturnSlot;
            ReturnSlot = -1;
            TgSession.Disconnect();
            TgSession.Storage.Clear();   // the half-started sign-in
            TgSession.SwitchAccount(back);
            App.StartOver(typeof(MainPage));
        }

        void Box_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            Next_Click(sender, null);
        }

        async void Next_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            switch (_step)
            {
                case Step.Phone: await SendCodeAsync(); break;
                case Step.Code: await CheckCodeAsync(); break;
                case Step.Password: await CheckPasswordAsync(); break;
                case Step.Qr: await RefreshQrAsync(); break;
            }
        }

        void ChangeNumber_Click(object sender, RoutedEventArgs e)
        {
            if (!_busy) ShowStep(Step.Phone);
        }

        async void UseQr_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            ShowStep(Step.Qr);
            await RefreshQrAsync();
        }

        // Shows a fresh login code; called again when it expires or when Telegram says it was scanned.
        async Task RefreshQrAsync()
        {
            if (_step != Step.Qr || _qrBusy) return;
            _qrBusy = true;
            if (_qrTimer != null) _qrTimer.Stop();
            try
            {
                if (_auth == null || TgSession.Transport == null || !TgSession.Transport.IsConnected)
                {
                    SetBusy(true, "Connecting to Telegram...");
                    await TgSession.EnsureConnectedAsync(s => SetStatus(s));
                    _auth = new AuthService(TgSession.RpcEngine, TgSession.Transport, TgSession.Storage);
                }
                WatchQrUpdates();
                LoginTokenResult r = await _auth.ExportLoginTokenAsync();
                SetBusy(false, "");
                if (_step != Step.Qr) return;
                if (r.User != null)
                {
                    StopQr();
                    if (r.User.Requires2Fa)
                    {
                        _kdf = await _auth.GetPasswordSettingsAsync();
                        ShowStep(Step.Password);
                    }
                    else await FinishAsync(r.User);
                    return;
                }
                QrImage.Source = Qr.Render(r.Url, 480);
                QrPanel.Visibility = Visibility.Visible;
                double seconds = (r.Expires - DateTime.Now).TotalSeconds;
                if (_qrTimer == null)
                {
                    _qrTimer = new DispatcherTimer();
                    _qrTimer.Tick += async (s, a) => await RefreshQrAsync();
                }
                _qrTimer.Interval = TimeSpan.FromSeconds(Math.Max(5, Math.Min(60, seconds)));
                _qrTimer.Start();
            }
            catch (Exception ex)
            {
                SetBusy(false);
                StopQr();
                TgSession.Disconnect();
                _auth = null;
                ShowStep(Step.Phone);
                await Ui.ErrorAsync("Couldn't show a sign-in QR code.", ex, "Sign in");
            }
            finally { _qrBusy = false; }
        }

        void WatchQrUpdates()
        {
            if (_qrUpdates == TgSession.Updates) return;
            if (_qrUpdates != null) _qrUpdates.LoginTokenUpdated -= OnLoginTokenUpdated;
            _qrUpdates = TgSession.Updates;
            if (_qrUpdates != null) _qrUpdates.LoginTokenUpdated += OnLoginTokenUpdated;
        }

        void OnLoginTokenUpdated(object sender, EventArgs e)
        {
            var unused = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, async () => await RefreshQrAsync());
        }

        void StopQr()
        {
            if (_qrTimer != null) _qrTimer.Stop();
            if (_qrUpdates != null) _qrUpdates.LoginTokenUpdated -= OnLoginTokenUpdated;
            _qrUpdates = null;
        }

        async Task SendCodeAsync()
        {
            string phone = (PhoneBox.Text ?? "").Trim();
            if (AuthService.SanitizePhoneNumber(phone).Length < 6)
            {
                await Ui.AlertAsync("Enter your phone number with the country code, like +374 for Armenia.", "Phone number");
                return;
            }
            SetBusy(true, "Connecting to Telegram...");
            try
            {
                await TgSession.EnsureConnectedAsync(s => SetStatus(s));
                _auth = new AuthService(TgSession.RpcEngine, TgSession.Transport, TgSession.Storage);
                SetStatus("Asking Telegram for a code...");
                SentCodeResult sent = await _auth.SendCodeAsync(phone);
                _phone = phone;
                _codeHash = sent.PhoneCodeHash;
                ShowStep(Step.Code);
                if (!string.IsNullOrEmpty(sent.DeliveryTypeDescription)) StepText.Text = sent.DeliveryTypeDescription;
            }
            catch (Exception ex)
            {
                // a failed connection is started over on the next try
                TgSession.Disconnect();
                await Ui.ErrorAsync("Couldn't get a code.", ex, "Sign in");
            }
            finally { SetBusy(false); }
        }

        async Task CheckCodeAsync()
        {
            string code = (CodeBox.Text ?? "").Trim();
            if (code.Length == 0) { await Ui.AlertAsync("Enter the code Telegram sent you.", "Code"); return; }
            SetBusy(true, "Checking the code...");
            try
            {
                AuthUserResult user = await _auth.SignInAsync(_phone, _codeHash, code);
                if (user.Requires2Fa)
                {
                    SetStatus("Getting your password settings...");
                    _kdf = await _auth.GetPasswordSettingsAsync();
                    ShowStep(Step.Password);
                    return;
                }
                await FinishAsync(user);
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't sign in.", ex, "Sign in"); }
            finally { SetBusy(false); }
        }

        async Task CheckPasswordAsync()
        {
            string password = PasswordBox.Password ?? "";
            if (password.Length == 0) { await Ui.AlertAsync("Enter your two-step verification password.", "Password"); return; }
            SetBusy(true, "Checking the password...");
            try
            {
                AuthUserResult user = await _auth.CheckPasswordAsync(password, _kdf, _phone);
                await FinishAsync(user);
            }
            catch (Exception ex)
            {
                PasswordBox.Password = "";
                await Ui.ErrorAsync("Couldn't sign in.", ex, "Sign in");
            }
            finally { SetBusy(false); }
        }

        Task FinishAsync(AuthUserResult user)
        {
            string name = ((user.FirstName ?? "") + " " + (user.LastName ?? "")).Trim();
            TgSession.Storage.SaveUserProfile(user.UserId, user.Phone, name);
            ReturnSlot = -1;
            // the chats page opens its own connection with the signed-in key
            TgSession.Disconnect();
            // the same account signed in twice: keep the older copy
            foreach (var other in MetroTelegram.Crypto.AuthKeyStorage.SignedInAccounts())
                if (other.Slot != TgSession.Storage.Slot && other.CurrentUserId == user.UserId)
                {
                    TgSession.Storage.Clear();
                    TgSession.SwitchAccount(other.Slot);
                    break;
                }
            App.StartOver(typeof(MainPage));
            return Task.FromResult(true);
        }

        void ShowStep(Step step)
        {
            _step = step;
            PhoneBox.Visibility = step == Step.Phone ? Visibility.Visible : Visibility.Collapsed;
            CodeBox.Visibility = step == Step.Code ? Visibility.Visible : Visibility.Collapsed;
            PasswordBox.Visibility = step == Step.Password ? Visibility.Visible : Visibility.Collapsed;
            ChangeNumber.Visibility = step == Step.Phone ? Visibility.Collapsed : Visibility.Visible;
            ChangeNumber.Content = step == Step.Qr || string.IsNullOrEmpty(_phone) ? "Sign in with a phone number" : "Use another number";
            UseQr.Visibility = step == Step.Phone ? Visibility.Visible : Visibility.Collapsed;
            QrPanel.Visibility = Visibility.Collapsed;
            NextButton.Visibility = step == Step.Qr ? Visibility.Collapsed : Visibility.Visible;
            if (step != Step.Qr) StopQr();
            HintText.Visibility = Visibility.Collapsed;
            SetStatus("");
            switch (step)
            {
                case Step.Phone:
                    StepTitle.Text = "Sign in to Telegram";
                    StepText.Text = "Enter your phone number with the country code. Telegram will send you a code.";
                    NextButton.Label = "Next";
                    PhoneBox.Focus(FocusState.Programmatic);
                    break;
                case Step.Code:
                    StepTitle.Text = "Enter the code";
                    StepText.Text = "Telegram sent a code to your other Telegram apps or by text message to " + _phone + ".";
                    NextButton.Label = "Sign in";
                    CodeBox.Text = "";
                    CodeBox.Focus(FocusState.Programmatic);
                    break;
                case Step.Qr:
                    StepTitle.Text = "Scan to sign in";
                    StepText.Text = "On a phone or computer where you're signed in to Telegram, open Settings > Devices > Link Desktop Device, then scan this code.";
                    break;
                case Step.Password:
                    StepTitle.Text = "Enter your password";
                    StepText.Text = "This account has two-step verification. Enter the password you set for it.";
                    NextButton.Label = "Sign in";
                    if (_kdf != null && !string.IsNullOrEmpty(_kdf.Hint))
                    {
                        HintText.Text = "Hint: " + _kdf.Hint;
                        HintText.Visibility = Visibility.Visible;
                    }
                    PasswordBox.Password = "";
                    PasswordBox.Focus(FocusState.Programmatic);
                    break;
            }
        }

        void SetBusy(bool busy, string status = null)
        {
            _busy = busy;
            Busy.IsIndeterminate = busy;
            Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            NextButton.IsEnabled = !busy;
            PhoneBox.IsEnabled = CodeBox.IsEnabled = PasswordBox.IsEnabled = !busy;
            if (status != null) SetStatus(status);
            else if (!busy) SetStatus("");
        }

        void SetStatus(string text)
        {
            var unused = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => StatusText.Text = text ?? "");
        }
    }
}
