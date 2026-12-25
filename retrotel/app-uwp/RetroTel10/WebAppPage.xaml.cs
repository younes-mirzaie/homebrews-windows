// A bot's Mini App in the system web view (EdgeHTML on Windows 10 Mobile), best effort.
// The page talks to Telegram's apps through telegram-web-app.js, which calls
// window.TelegramWebviewProxy.postEvent(type, data). RetroTel defines that object once the page
// loads and passes each event out through a hidden frame with a made-up address, which the
// web view reports and RetroTel cancels. Answers go back with Telegram.WebView.receiveEvent.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.Services;
using MetroTelegram.TL;
using Windows.ApplicationModel.DataTransfer;
using Windows.Data.Json;
using Windows.System;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace RetroTel
{
    /// <summary>A page that can take the Back button for itself (return true when it did).</summary>
    public interface IBackHandler { bool HandleBack(); }

    public sealed class WebAppArgs
    {
        public string Title;
        public long BotId, BotAccessHash;
        public long PeerId, PeerAccessHash;
        public int PeerType;
        public string Url;          // the button's address; empty for a menu or main app
        public string Mode;         // button, simple, menu, main, app
        public string ShortName;    // for app: t.me/bot/<short name>
        public string StartParam;
        public string ButtonText;   // simple: the reply keyboard button, for data the app sends back
        public int ReplyTo;
    }

    public sealed partial class WebAppPage : Page, IBackHandler
    {
        const string Platform = "android";
        const string EventScheme = "retrotel-webapp";
        WebAppArgs _args;
        BotsService.WebApp _app;
        readonly DispatcherTimer _prolong = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        bool _backButton;   // the app shows its own back button and wants Back for itself

        public WebAppPage()
        {
            InitializeComponent();
            Web.DOMContentLoaded += (s, e) => { var u = InjectAsync(); };
            Web.NavigationCompleted += (s, e) => { Busy.Visibility = Visibility.Collapsed; var u = InjectAsync(); };
            Web.NavigationStarting += (s, e) => { if (IsEvent(e.Uri)) { e.Cancel = true; OnEvent(e.Uri); } };
            Web.FrameNavigationStarting += (s, e) => { if (IsEvent(e.Uri)) { e.Cancel = true; OnEvent(e.Uri); } };
#if !WINDOWS_PHONE_APP
            Web.UnsupportedUriSchemeIdentified += (s, e) => { if (IsEvent(e.Uri)) { e.Handled = true; OnEvent(e.Uri); } };
            Web.NewWindowRequested += async (s, e) =>
            {
                e.Handled = true;
                if (e.Uri != null && (e.Uri.Scheme == "https" || e.Uri.Scheme == "http")) await Links.OpenAsync(e.Uri);
            };
#endif
            Web.SizeChanged += (s, e) => SendViewport();
            _prolong.Tick += async (s, e) =>
            {
                if (_app == null || _app.QueryId == 0) { _prolong.Stop(); return; }
                try
                {
                    await new BotsService(TgSession.RpcEngine).ProlongWebViewAsync(_args.BotId, _args.BotAccessHash,
                        _args.PeerId, _args.PeerAccessHash, _args.PeerType, _app.QueryId, _args.ReplyTo);
                }
                catch { _prolong.Stop(); }
            };
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.NavigationMode == NavigationMode.Back && _app != null) { if (_app.QueryId != 0) _prolong.Start(); return; }
            _args = e.Parameter as WebAppArgs;
            if (_args == null) return;
            TitleText.Text = _args.Title ?? "Mini App";
            try
            {
                await TgSession.EnsureConnectedAsync();
                var bots = new BotsService(TgSession.RpcEngine);
                string theme = ThemeJson();
                switch (_args.Mode)
                {
                    case "simple":
                        _app = await bots.RequestSimpleWebViewAsync(_args.BotId, _args.BotAccessHash, _args.Url, false, theme, Platform);
                        break;
                    case "main":
                        _app = await bots.RequestMainWebViewAsync(_args.BotId, _args.BotAccessHash, _args.PeerId, _args.PeerAccessHash, _args.PeerType,
                            _args.StartParam, theme, Platform);
                        break;
                    case "app":
                        _app = await bots.RequestAppWebViewAsync(_args.BotId, _args.BotAccessHash, _args.ShortName, _args.PeerId, _args.PeerAccessHash,
                            _args.PeerType, _args.StartParam, theme, Platform);
                        break;
                    default:
                        _app = await bots.RequestWebViewAsync(_args.BotId, _args.BotAccessHash, _args.PeerId, _args.PeerAccessHash, _args.PeerType,
                            _args.Url, _args.Mode == "menu", theme, Platform, _args.ReplyTo);
                        break;
                }
                Uri uri;
                if (_app == null || !Uri.TryCreate(_app.Url, UriKind.Absolute, out uri) || uri.Scheme != "https")
                    throw new InvalidOperationException("The bot didn't give a web address.");
                if (_app.QueryId != 0) _prolong.Start();
                Web.Navigate(uri);
            }
            catch (Exception ex)
            {
                Busy.Visibility = Visibility.Collapsed;
                Web.Visibility = Visibility.Collapsed;
                ErrorText.Visibility = Visibility.Visible;
                ErrorText.Text = "Couldn't open this Mini App. " + FriendlyErrors.ToText(ex);
            }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            _prolong.Stop();
            if (e.NavigationMode == NavigationMode.Back)
            {
                // closed: stop whatever the page plays
                try { Web.NavigateToString("<html></html>"); } catch { }
            }
            base.OnNavigatedFrom(e);
        }

        public bool HandleBack()
        {
            if (!_backButton) return false;
            Send("back_button_pressed", null);
            return true;
        }

        void Close()
        {
            if (Frame.Content == this && Frame.CanGoBack) Frame.GoBack();
        }

        // ---------------- bridge ----------------

        const string Bridge =
            "(function(){if(window.__retrotel)return;window.__retrotel=1;" +
            "window.TelegramWebviewProxy={postEvent:function(t,d){try{var f=document.createElement('iframe');f.style.display='none';" +
            "f.src='" + EventScheme + "://event?t='+encodeURIComponent(t)+'&d='+encodeURIComponent(d||'');" +
            "(document.body||document.documentElement).appendChild(f);setTimeout(function(){if(f.parentNode)f.parentNode.removeChild(f);},500);}catch(e){}}};" +
            "})();";

        async Task InjectAsync()
        {
            try { await Web.InvokeScriptAsync("eval", new[] { Bridge }); } catch { /* a page that's still loading */ }
        }

        static bool IsEvent(Uri uri) { return uri != null && uri.Scheme == EventScheme; }

        void OnEvent(Uri uri)
        {
            string type = null, data = null;
            foreach (var pair in uri.Query.TrimStart('?').Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                string v = Uri.UnescapeDataString(pair.Substring(eq + 1));
                if (pair.StartsWith("t=")) type = v; else if (pair.StartsWith("d=")) data = v;
            }
            if (string.IsNullOrEmpty(type)) return;
            JsonObject o = null;
            if (!string.IsNullOrEmpty(data)) JsonObject.TryParse(data, out o);
            if (o == null) o = new JsonObject();
            var unused = HandleAsync(type, o);
        }

        async Task HandleAsync(string type, JsonObject o)
        {
            try
            {
                switch (type)
                {
                    case "web_app_close":
                        Close();
                        break;
                    case "web_app_open_link":
                        Uri link;
                        if (Uri.TryCreate(Str(o, "url"), UriKind.Absolute, out link) && (link.Scheme == "https" || link.Scheme == "http"))
                            await Launcher.LaunchUriAsync(link);
                        break;
                    case "web_app_open_tg_link":
                        Uri tg;
                        if (Uri.TryCreate("https://t.me" + Str(o, "path_full"), UriKind.Absolute, out tg))
                        {
                            Close();
                            await Links.OpenAsync(tg);
                        }
                        break;
                    case "web_app_data_send":
                        if (_args.Mode != "simple") break;
                        await new BotsService(TgSession.RpcEngine).SendWebViewDataAsync(_args.BotId, _args.BotAccessHash, _args.ButtonText, Str(o, "data"));
                        Close();
                        break;
                    case "web_app_setup_main_button":
                        SetupMainButton(o);
                        break;
                    case "web_app_setup_back_button":
                        _backButton = o.ContainsKey("is_visible") && o.GetNamedBoolean("is_visible", false);
                        break;
                    case "web_app_request_theme":
                        Send("theme_changed", "{\"theme_params\":" + ThemeJson() + "}");
                        break;
                    case "web_app_request_viewport":
                        SendViewport();
                        break;
                    case "web_app_open_popup":
                        await PopupAsync(o);
                        break;
                    case "web_app_open_invoice":
                        await Ui.AlertAsync("RetroTel can't make payments. Open this Mini App in Telegram's official app to pay.", TitleText.Text);
                        Send("invoice_closed", "{\"slug\":" + JsonValue.CreateStringValue(Str(o, "slug")).Stringify() + ",\"status\":\"failed\"}");
                        break;
                    case "web_app_request_phone":
                        Send("phone_requested", "{\"status\":\"cancelled\"}");
                        break;
                    case "web_app_request_write_access":
                        Send("write_access_requested", "{\"status\":\"cancelled\"}");
                        break;
                    case "web_app_read_text_from_clipboard":
                        string text = null;
                        try
                        {
#if !WINDOWS_PHONE_APP
                            var content = Clipboard.GetContent();
                            if (content.Contains(StandardDataFormats.Text)) text = await content.GetTextAsync();
#endif
                        }
                        catch { }
                        Send("clipboard_text_received", "{\"req_id\":" + JsonValue.CreateStringValue(Str(o, "req_id")).Stringify() +
                            (text != null ? ",\"data\":" + JsonValue.CreateStringValue(text).Stringify() : "") + "}");
                        break;
                    case "web_app_open_scan_qr_popup":
                        Send("scan_qr_popup_closed", "{}");
                        break;
                }
            }
            catch { /* a Mini App asking for something odd gets no answer */ }
        }

        static string Str(JsonObject o, string key)
        {
            IJsonValue v;
            return o.TryGetValue(key, out v) && v.ValueType == JsonValueType.String ? v.GetString() : "";
        }

        void Send(string type, string json)
        {
            string script = "if(window.Telegram&&window.Telegram.WebView)window.Telegram.WebView.receiveEvent(" +
                JsonValue.CreateStringValue(type).Stringify() + "," + (json ?? "null") + ");";
            var unused = Web.InvokeScriptAsync("eval", new[] { script }).AsTask().ContinueWith(t => { var x = t.Exception; });
        }

        void SendViewport()
        {
            if (_app == null) return;
            Send("viewport_changed", "{\"height\":" + (int)Web.ActualHeight + ",\"is_expanded\":true,\"is_state_stable\":true}");
        }

        void SetupMainButton(JsonObject o)
        {
            bool visible = o.GetNamedBoolean("is_visible", false);
            string text = Str(o, "text");
            MainButton.Visibility = visible && text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            MainButton.Content = text;
            MainButton.IsEnabled = o.GetNamedBoolean("is_active", true);
            var bg = ParseColor(Str(o, "color"));
            var fg = ParseColor(Str(o, "text_color"));
            if (bg.HasValue) MainButton.Background = new SolidColorBrush(bg.Value);
            else MainButton.Background = (Brush)Application.Current.Resources["SystemControlBackgroundAccentBrush"];
            MainButton.Foreground = new SolidColorBrush(fg ?? Colors.White);
        }

        void MainButton_Click(object sender, RoutedEventArgs e) { Send("main_button_pressed", null); }

        async Task PopupAsync(JsonObject o)
        {
            var buttons = new List<KeyValuePair<string, string>>();
            IJsonValue list;
            if (o.TryGetValue("buttons", out list) && list.ValueType == JsonValueType.Array)
                foreach (var b in list.GetArray())
                {
                    if (b.ValueType != JsonValueType.Object) continue;
                    var bo = b.GetObject();
                    string kind = Str(bo, "type"), label = Str(bo, "text");
                    if (label.Length == 0) label = kind == "cancel" ? "Cancel" : kind == "close" ? "Close" : "OK";
                    buttons.Add(new KeyValuePair<string, string>(Str(bo, "id"), label));
                }
            if (buttons.Count == 0) buttons.Add(new KeyValuePair<string, string>("", "Close"));
            var dialog = new ContentDialog
            {
                Title = Str(o, "title").Length > 0 ? Str(o, "title") : TitleText.Text,
                Content = new TextBlock { Text = Str(o, "message"), TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = buttons[0].Value
            };
            if (buttons.Count > 1) dialog.SecondaryButtonText = buttons[1].Value;
            var result = await dialog.ShowAsync();
            string id = result == ContentDialogResult.Primary ? buttons[0].Key
                : result == ContentDialogResult.Secondary && buttons.Count > 1 ? buttons[1].Key : null;
            Send("popup_closed", id != null ? "{\"button_id\":" + JsonValue.CreateStringValue(id).Stringify() + "}" : "{}");
        }

        void More_Click(object sender, RoutedEventArgs e)
        {
            var menu = new MenuFlyout();
            var reload = new MenuFlyoutItem { Text = "Reload" };
            reload.Click += (s, a) => { if (Web.Source != null) Web.Refresh(); };
            menu.Items.Add(reload);
            var browser = new MenuFlyoutItem { Text = "Open in browser" };
            browser.Click += async (s, a) => { if (Web.Source != null) await Launcher.LaunchUriAsync(Web.Source); };
            menu.Items.Add(browser);
            var close = new MenuFlyoutItem { Text = "Close" };
            close.Click += (s, a) => Close();
            menu.Items.Add(close);
            menu.ShowAt(sender as FrameworkElement);
        }

        // ---------------- theme ----------------

        static string Hex(string key, string fallback)
        {
            var b = Application.Current.Resources.ContainsKey(key) ? Application.Current.Resources[key] as SolidColorBrush : null;
            if (b == null) return fallback;
            var c = b.Color;
            if (c.A < 255)
            {
                // blend a see-through color onto the page background
                var bg = (Application.Current.Resources["ApplicationPageBackgroundThemeBrush"] as SolidColorBrush)?.Color ?? Colors.Black;
                c = Color.FromArgb(255, Mix(c.R, bg.R, c.A), Mix(c.G, bg.G, c.A), Mix(c.B, bg.B, c.A));
            }
            return "#" + c.R.ToString("x2") + c.G.ToString("x2") + c.B.ToString("x2");
        }

        static byte Mix(byte fg, byte bg, byte a) { return (byte)((fg * a + bg * (255 - a)) / 255); }

        static string ThemeJson()
        {
            string bg = Hex("ApplicationPageBackgroundThemeBrush", "#000000");
            string text = Hex("SystemControlForegroundBaseHighBrush", "#ffffff");
            string hint = Hex("SystemControlForegroundBaseMediumBrush", "#999999");
            string accent = Hex("SystemControlBackgroundAccentBrush", "#1ba1e2");
            string chrome = Hex("SystemControlBackgroundChromeMediumBrush", "#1f1f1f");
            return "{\"bg_color\":\"" + bg + "\",\"text_color\":\"" + text + "\",\"hint_color\":\"" + hint +
                "\",\"link_color\":\"" + accent + "\",\"button_color\":\"" + accent + "\",\"button_text_color\":\"#ffffff\"" +
                ",\"secondary_bg_color\":\"" + chrome + "\",\"header_bg_color\":\"" + chrome + "\",\"section_bg_color\":\"" + bg +
                "\",\"accent_text_color\":\"" + accent + "\",\"subtitle_text_color\":\"" + hint + "\",\"destructive_text_color\":\"#e81123\"}";
        }

        static Color? ParseColor(string hex)
        {
            if (string.IsNullOrEmpty(hex) || hex[0] != '#' || hex.Length != 7) return null;
            try
            {
                return Color.FromArgb(255, Convert.ToByte(hex.Substring(1, 2), 16), Convert.ToByte(hex.Substring(3, 2), 16), Convert.ToByte(hex.Substring(5, 2), 16));
            }
            catch { return null; }
        }
    }
}
