// Bots in a chat: buttons under bot messages, the reply keyboard a bot sets, its command menu,
// the Start button for a new bot chat, and /commands tapped in messages.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;

namespace RetroTel
{
    public sealed partial class ChatPage
    {
        BotChatInfo _bot = new BotChatInfo();
        BotKeyboard _keyboard;       // the reply keyboard in effect
        BotKeyboard _keyboardSeen;   // the last one shown, so a new keyboard opens by itself once
        string _startParam;
        // this account's quick replies (Telegram Business), shared by every chat for a few minutes
        static List<QuickReplyItem> _quick;
        static DateTime _quickAt;
        bool QuickAllowed => _chat.PeerType == TgApi.PeerUser && !_bot.IsBot && _chat.PeerId != TgApi.SelfId && _quick != null && _quick.Count > 0;

        BotsService Bots { get { return new BotsService(TgSession.RpcEngine); } }

        void InitBots()
        {
            ComposeBox.GotFocus += (s, e) =>
            {
                if (KeyboardPanel.Visibility == Visibility.Visible) KeyboardPanel.Visibility = Visibility.Collapsed;
                HidePicker();
            };
        }

        void ResetBots(string startParam)
        {
            _bot = new BotChatInfo();
            _keyboard = _keyboardSeen = null;
            _startParam = string.IsNullOrEmpty(startParam) ? null : startParam;
            KeyboardRows.ItemsSource = null;
            KeyboardPanel.Visibility = Visibility.Collapsed;
            KeyboardButton.Visibility = Visibility.Collapsed;
            CommandsButton.Visibility = Visibility.Collapsed;
            StartBotButton.Visibility = Visibility.Collapsed;
            ComposeBox.PlaceholderText = "Type a message";
            HideInline();
            HidePicker();
        }

        /// <summary>Loads the chat's bots and their commands; a private chat with a bot gets a Start button until it's used.</summary>
        async Task LoadBotsAsync()
        {
            if (_chat.PeerType == TgApi.PeerChannel && !_isGroup) return;   // channels have no bot menu
            try { _bot = await Bots.GetChatInfoAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType); }
            catch { return; }
            if (_chat.PeerType == TgApi.PeerUser && !_bot.IsBot && (_quick == null || (DateTime.UtcNow - _quickAt).TotalMinutes > 5))
            {
                try { _quick = await new BusinessService(TgSession.RpcEngine).GetQuickRepliesAsync(); }
                catch { _quick = new List<QuickReplyItem>(); }
                _quickAt = DateTime.UtcNow;
            }
            CommandsButton.Visibility = _bot.Commands.Count > 0 || _bot.MenuUrl != null || QuickAllowed ? Visibility.Visible : Visibility.Collapsed;
            bool privateBot = _chat.PeerType == TgApi.PeerUser && _bot.IsBot;
            if (privateBot && (_startParam != null || _chat.Messages.Count == 0)) StartBotButton.Visibility = Visibility.Visible;
            if (privateBot && _subtitle.Length == 0) { _subtitle = "bot"; SubtitleText.Text = _subtitle; }
        }

        async void StartBot_Click(object sender, RoutedEventArgs e)
        {
            StartBotButton.Visibility = Visibility.Collapsed;
            string param = _startParam;
            _startParam = null;
            if (param == null) { await SendQuickTextAsync("/start"); return; }
            await RunAsync("Couldn't start the bot.", async () =>
            {
                await TgSession.EnsureConnectedAsync();
                await Bots.StartBotAsync(_bot.BotId != 0 ? _bot.BotId : _chat.PeerId, _bot.BotId != 0 ? _bot.BotAccessHash : _chat.AccessHash,
                    _chat.PeerId, _chat.AccessHash, _chat.PeerType, param);
            });
        }

        /// <summary>The newest keyboard a bot set (or took away) decides what shows above the text box.</summary>
        void UpdateKeyboard()
        {
            MessageItemViewModel owner = null;
            for (int i = _chat.Messages.Count - 1; i >= 0; i--)
                if (_chat.Messages[i].Keyboard != null) { owner = _chat.Messages[i]; break; }
            var kb = owner != null ? owner.Keyboard : null;
            var shown = kb != null && !kb.Hide && !kb.ForceReply && kb.Rows != null ? kb : null;
            _keyboard = shown;
            KeyboardRows.ItemsSource = shown != null ? shown.Rows : null;
            KeyboardButton.Visibility = shown != null ? Visibility.Visible : Visibility.Collapsed;
            if (shown != _keyboardSeen)
            {
                _keyboardSeen = shown;
                KeyboardPanel.Visibility = shown != null ? Visibility.Visible : Visibility.Collapsed;
            }
            ComposeBox.PlaceholderText = kb != null && !kb.Hide && !string.IsNullOrEmpty(kb.Placeholder) ? kb.Placeholder : "Type a message";
            // the bot asked a question: answer it as a reply
            if (kb != null && kb.ForceReply && owner == _chat.Messages.LastOrDefault() && !owner.IsOutgoing && owner.Id > 0
                && _replyTo == null && _editing == null)
                StartReply(owner);
        }

        void KeyboardToggle_Click(object sender, RoutedEventArgs e)
        {
            if (_keyboard == null) return;
            KeyboardPanel.Visibility = KeyboardPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        }

        void Commands_Click(object sender, RoutedEventArgs e)
        {
            if (_bot.Commands.Count == 0 && _bot.MenuUrl == null && !QuickAllowed) return;
            bool many = _bot.BotCount > 1;
            var list = new ListView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, MaxHeight = 360, Width = 300 };
            if (_bot.MenuUrl != null)
            {
                // the bot's menu button opens its Mini App
                var app = new StackPanel { Padding = new Thickness(0, 6, 0, 6), Tag = "menu" };
                app.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrEmpty(_bot.MenuText) ? "Open app" : _bot.MenuText,
                    Style = (Style)Application.Current.Resources["BaseTextBlockStyle"],
                    Foreground = (Windows.UI.Xaml.Media.Brush)Application.Current.Resources["SystemControlForegroundAccentBrush"]
                });
                app.Children.Add(new TextBlock { Text = "Mini App", Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], Opacity = 0.7 });
                list.Items.Add(app);
            }
            foreach (var c in _bot.Commands)
            {
                var row = new StackPanel { Padding = new Thickness(0, 6, 0, 6), Tag = c };
                row.Children.Add(new TextBlock { Text = "/" + c.Command, Style = (Style)Application.Current.Resources["BaseTextBlockStyle"] });
                if (!string.IsNullOrEmpty(c.Description))
                    row.Children.Add(new TextBlock
                    {
                        Text = c.Description, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                        Opacity = 0.7, TextWrapping = TextWrapping.Wrap
                    });
                list.Items.Add(row);
            }
            if (QuickAllowed)
                foreach (var q in _quick)
                {
                    var row = new StackPanel { Padding = new Thickness(0, 6, 0, 6), Tag = q };
                    row.Children.Add(new TextBlock { Text = "/" + q.Shortcut, Style = (Style)Application.Current.Resources["BaseTextBlockStyle"] });
                    row.Children.Add(new TextBlock
                    {
                        Text = "Quick reply" + (q.Count > 1 ? ", " + q.Count + " messages" : "") + (string.IsNullOrEmpty(q.Preview) ? "" : ": " + q.Preview),
                        Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], Opacity = 0.7, TextWrapping = TextWrapping.NoWrap,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    list.Items.Add(row);
                }
            var flyout = new Flyout { Content = list, Placement = FlyoutPlacementMode.Top };
            list.ItemClick += async (s, a) =>
            {
                var tag = (a.ClickedItem as FrameworkElement)?.Tag;
                var c = tag as BotCommandItem;
                flyout.Hide();
                var quick = tag as QuickReplyItem;
                if (quick != null)
                {
                    await RunAsync("Couldn't send the quick reply.", () =>
                        new BusinessService(TgSession.RpcEngine).SendQuickReplyAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, quick.Id));
                    return;
                }
                if (tag as string == "menu")
                {
                    Frame.Navigate(typeof(WebAppPage), new WebAppArgs
                    {
                        Title = _chat.Title, BotId = _bot.BotId, BotAccessHash = _bot.BotAccessHash,
                        PeerId = _chat.PeerId, PeerAccessHash = _chat.AccessHash, PeerType = _chat.PeerType,
                        Url = _bot.MenuUrl, Mode = "menu"
                    });
                    return;
                }
                if (c != null) await SendQuickTextAsync(c.SendText(many));
            };
            flyout.ShowAt(CommandsButton);
        }

        /// <summary>A /command tapped in a message.</summary>
        void OnCommandTapped(string command)
        {
            if (string.IsNullOrEmpty(command)) return;
            // in a group, a bare command goes to the bot that sent it
            var unused = SendQuickTextAsync(command);
        }

        /// <summary>Sends text without touching what's being typed (a keyboard button, a command).</summary>
        async Task SendQuickTextAsync(string text)
        {
            if (_editing != null) { await Ui.AlertAsync("Finish or cancel your edit first."); return; }
            string typed = ComposeBox.Text;
            ComposeBox.Text = text;
            await SendTextAsync(false, 0);
            if (ComposeBox.Text == "" || ComposeBox.Text == text) ComposeBox.Text = typed ?? "";
            StartBotButton.Visibility = Visibility.Collapsed;
        }

        string BotNameFor(MessageItemViewModel msg)
        {
            if (msg != null && !string.IsNullOrEmpty(msg.ViaBot) && msg.ViaBot.StartsWith("via @")) return msg.ViaBot.Substring(5);
            if (msg != null && msg.FromId != 0)
            {
                var c = _bot.Commands.FirstOrDefault(x => x.BotId == msg.FromId && !string.IsNullOrEmpty(x.BotUsername));
                if (c != null) return c.BotUsername;
            }
            return _bot.BotUsername;
        }

        async void BotButton_Click(object sender, RoutedEventArgs e)
        {
            var b = (sender as FrameworkElement)?.DataContext as BotButton;
            if (b == null) return;
            var msg = b.Owner;
            switch (b.Kind)
            {
                case "text":
                    if (_keyboard != null && _keyboard.SingleUse) KeyboardPanel.Visibility = Visibility.Collapsed;
                    await SendQuickTextAsync(b.Text);
                    break;
                case "phone":
                    await SharePhoneAsync();
                    break;
                case "location":
                    await SendLocationAsync();
                    break;
                case "poll":
                    await Ui.AlertAsync("This button asks you to make a poll, which RetroTel can't do yet.", b.Text);
                    break;
                case "peer":
                    await Ui.AlertAsync("This button asks you to pick a chat to share, which RetroTel can't do yet.", b.Text);
                    break;
                case "callback":
                case "game":
                    await CallbackAsync(b, msg);
                    break;
                case "url":
                case "login":
                    await OpenButtonUrlAsync(b);
                    break;
                case "webview":
                    OpenWebApp(b, msg);
                    break;
                case "switch":
                    string bot = BotNameFor(msg);
                    if (string.IsNullOrEmpty(bot)) return;
                    if (b.SamePeer)
                    {
                        ComposeBox.Text = "@" + bot + " " + (b.Query ?? "");
                        ComposeBox.SelectionStart = ComposeBox.Text.Length;
                        ComposeBox.Focus(FocusState.Programmatic);
                    }
                    else
                    {
                        var data = new DataPackage();
                        data.SetText("@" + bot + " " + (b.Query ?? ""));
                        Clipboard.SetContent(data);
                        await Ui.AlertAsync("Open the chat you want to share in and paste. The text \"@" + bot + " " + (b.Query ?? "") +
                            "\" is copied.", b.Text);
                    }
                    break;
                case "profile":
                    Frame.Navigate(typeof(ProfilePage), new ProfileArgs { Id = b.UserId, PeerType = 1, Title = b.Text, CanMessage = true });
                    break;
                case "copy":
                    var copy = new DataPackage();
                    copy.SetText(b.Query ?? "");
                    Clipboard.SetContent(copy);
                    ShowNote("Copied");
                    break;
                case "buy":
                    await Ui.AlertAsync("RetroTel can't make payments. Open this message in Telegram's official app to pay.", b.Text);
                    break;
                case "password":
                    await Ui.AlertAsync("This button needs your two-step verification password, which RetroTel can't send to bots yet.", b.Text);
                    break;
            }
        }

        /// <summary>A button that opens a Mini App: under a message (needs the chat) or on a reply keyboard (simple).</summary>
        void OpenWebApp(BotButton b, MessageItemViewModel msg)
        {
            long botId, botHash;
            if (msg != null && msg.ViaBotId != 0) { botId = msg.ViaBotId; botHash = msg.ViaBotAccessHash; }
            else if (msg != null && msg.FromId > 0 && msg.FromId != _chat.PeerId && msg.AuthorAccessHash != 0) { botId = msg.FromId; botHash = msg.AuthorAccessHash; }
            else if (_chat.PeerType == TgApi.PeerUser) { botId = _chat.PeerId; botHash = _chat.AccessHash; }
            else { botId = _bot.BotId; botHash = _bot.BotAccessHash; }
            if (botId == 0) return;
            bool simple = b.Kind == "webview" && msg != null && msg.Keyboard != null && msg.Keyboard.Rows != null
                && msg.Keyboard.Rows.Any(r => r.Buttons.Contains(b));
            Frame.Navigate(typeof(WebAppPage), new WebAppArgs
            {
                Title = b.Text, BotId = botId, BotAccessHash = botHash,
                PeerId = _chat.PeerId, PeerAccessHash = _chat.AccessHash, PeerType = _chat.PeerType,
                Url = b.Url, Mode = simple ? "simple" : "button", ButtonText = b.Text
            });
        }

        async Task CallbackAsync(BotButton b, MessageItemViewModel msg)
        {
            if (msg == null || msg.Id <= 0) return;
            SetBusy(true);
            try
            {
                await TgSession.EnsureConnectedAsync();
                var answer = await Bots.GetCallbackAnswerAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, (int)msg.Id, b.Data, b.Kind == "game");
                SetBusy(false);
                if (!string.IsNullOrEmpty(answer.Message))
                {
                    if (answer.Alert) await Ui.AlertAsync(answer.Message, b.Text);
                    else ShowNote(answer.Message);
                }
                Uri uri;
                if (!string.IsNullOrEmpty(answer.Url) && Uri.TryCreate(answer.Url, UriKind.Absolute, out uri))
                {
                    // games open in the browser; other links the bot hands back go through the usual link handling
                    if (b.Kind == "game") await Windows.System.Launcher.LaunchUriAsync(uri);
                    else await Links.OpenAsync(uri);
                }
            }
            catch (Exception ex)
            {
                SetBusy(false);
                await Ui.ErrorAsync("The bot didn't respond.", ex);
            }
        }

        async Task OpenButtonUrlAsync(BotButton b)
        {
            Uri uri;
            if (string.IsNullOrEmpty(b.Url) || !Uri.TryCreate(b.Url, UriKind.Absolute, out uri)) return;
            string name, start;
            // a link to another chat opens here; a web link asks first, like Telegram's apps
            if (!Links.Parse(uri, out name, out start) && !await Ui.ConfirmAsync("Open " + b.Url + "?", "Open link", "Open")) return;
            await Links.OpenAsync(uri);
        }

        async Task SharePhoneAsync()
        {
            if (!await Ui.ConfirmAsync("Share your phone number with " + _chat.Title + "?", "Share phone number", "Share")) return;
            await RunAsync("Couldn't share your phone number.", async () =>
            {
                await TgSession.EnsureConnectedAsync();
                var me = await Bots.GetSelfAsync();
                if (me == null) throw new InvalidOperationException("No account");
                string phone = me.Str("phone");
                if (phone.Length > 0 && !phone.StartsWith("+")) phone = "+" + phone;
                await Bots.SendMyContactAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, phone, me.Str("first_name"), me.Str("last_name"));
            });
        }

        /// <summary>A short note in place of the status line, like a bot's answer to a button.</summary>
        void ShowNote(string text)
        {
            SubtitleText.Text = text;
            _typingReset.Stop();
            _typingReset.Start();
        }
    }
}
