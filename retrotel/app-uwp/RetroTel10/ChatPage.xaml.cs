// One chat: history, live messages, typing and read marks from the shared core
// (TL/MessagesServices.cs, TL/UpdatesService.cs through TgSession), sending text and photos.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.Services;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace RetroTel
{
    public sealed partial class ChatPage : Page
    {
        /// <summary>The chat on screen (its id without sign), so the list doesn't count its messages as unread.</summary>
        public static long OpenChatId;

        readonly ChatViewModel _chat = new ChatViewModel();
        readonly DispatcherTimer _typingReset = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        readonly DispatcherTimer _reactionsPoll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        string _subtitle = "";
        DateTime _lastTypingSent = DateTime.MinValue;
        MessageItemViewModel _replyTo;
        MessageItemViewModel _editing;
        string _draftAtOpen;
        bool _busy;

        public ChatPage()
        {
            InitializeComponent();
            MessagesList.ItemsSource = _chat.Messages;
            _typingReset.Tick += (s, e) => { _typingReset.Stop(); SubtitleText.Text = _subtitle; };
            _reactionsPoll.Tick += async (s, e) =>
            {
                await RefreshReactionsAsync();
                if (++_polls % 4 == 0) await RefreshLastSeenAsync();
            };
            BuildSendMenu();
#if !WINDOWS_PHONE_APP
            InitKeys();
#endif
            InitBots();
            InitInline();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            TgSession.MessageReceived += OnMessage;
            TgSession.OutboxRead += OnOutboxRead;
            TgSession.UserTyping += OnTyping;
            TgSession.MessageEdited += OnEdited;
            TgSession.ReactionsChanged += OnReactions;
            TgSession.PollChanged += OnPoll;
            TgSession.MessagesDeleted += OnDeleted;

            _reactionsPoll.Start();
            Formatted.CommandTapped = OnCommandTapped;
            TgApi.TopicPeerId = _chat.PeerId; TgApi.TopicId = _topicId;   // back from another page
            foreach (var g in _pausedGifs) g.Item1.GifSource = g.Item2;
            _pausedGifs.Clear();
            if (e.NavigationMode == NavigationMode.Back && _chat.Messages.Count > 0) return;
            var args = e.Parameter as ChatArgs;
            if (args == null) return;
            _chat.PeerId = args.Id;
            _chat.AccessHash = args.AccessHash;
            _chat.PeerType = args.PeerType;
            _chat.Title = args.Title ?? "Chat";
            _topicId = args.TopicId;
            ResetBots(args.StartParam);
            TgApi.TopicPeerId = _chat.PeerId; TgApi.TopicId = _topicId;
            TitleText.Text = _topicId != 0 ? args.TopicTitle ?? "Topic" : _chat.Title;
            HeaderInitials.Text = TgApi.Initials(_chat.Title);
            HeaderCircle.Fill = _chat.PeerId == TgApi.SelfId ? PeerColors.Accent : PeerColors.Avatar(_chat.PeerId);
            _subtitle = _topicId != 0 ? _chat.Title : args.PeerType == 3 ? "Channel" : args.PeerType == 2 ? "Group" : "";
            SubtitleText.Text = _subtitle;

            var row = MainPage.Model.Dialogs.FirstOrDefault(d => Math.Abs(d.Id) == Math.Abs(_chat.PeerId));
            if (row != null) row.UnreadCount = 0;
            OpenChatId = Math.Abs(_chat.PeerId);
            _draftAtOpen = row != null ? row.Draft : null;
            if (!string.IsNullOrEmpty(_draftAtOpen)) ComposeBox.Text = _draftAtOpen;
            if (row != null && row.AvatarImage != null) { HeaderImage.ImageSource = row.AvatarImage; HeaderPicture.Visibility = Visibility.Visible; }
            _isGroup = row != null ? !row.IsChannel && args.PeerType != 1 : args.PeerType == 2;

            await LoadHistoryAsync();
            await LoadChatExtrasAsync();
            await LoadBotsAsync();
            await RefreshLastSeenAsync();
        }

        int _polls;
        readonly List<Tuple<MessageItemViewModel, object>> _pausedGifs = new List<Tuple<MessageItemViewModel, object>>();

        // a person's chat shows when they were last online, under their name
        async Task RefreshLastSeenAsync()
        {
            if (_chat == null || _chat.PeerType != 1 || _chat.PeerId == TgApi.SelfId || _topicId != 0) return;
            try
            {
                string seen = await new ProfileService(TgSession.RpcEngine).GetLastSeenAsync(_chat.PeerId, _chat.AccessHash);
                if (seen == null) return;
                bool typing = SubtitleText.Text != _subtitle;
                _subtitle = seen;
                if (!typing) SubtitleText.Text = seen;
            }
            catch { }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            if (OpenChatId == Math.Abs(_chat.PeerId)) OpenChatId = 0;
            TgSession.MessageReceived -= OnMessage;
            TgSession.OutboxRead -= OnOutboxRead;
            TgSession.UserTyping -= OnTyping;
            TgSession.MessageEdited -= OnEdited;
            TgSession.ReactionsChanged -= OnReactions;
            TgSession.PollChanged -= OnPoll;
            StopVoice();
            foreach (var p in _players) p.Stop();
            // GIFs stop while the chat is out of sight and start again on the way back
            _pausedGifs.Clear();
            foreach (var m in _chat.Messages)
                if (m.GifSource != null) { _pausedGifs.Add(Tuple.Create(m, m.GifSource)); m.GifSource = null; }
            Voice.Cancel();
            TgSession.MessagesDeleted -= OnDeleted;
            _typingReset.Stop();
            _reactionsPoll.Stop();
            TgApi.TopicPeerId = 0; TgApi.TopicId = 0;
            if (Formatted.CommandTapped == (Action<string>)OnCommandTapped) Formatted.CommandTapped = null;
            SaveDraft();
            base.OnNavigatedFrom(e);
        }

        MessagesService Messages { get { return new MessagesService(TgSession.RpcEngine); } }

        // Unsent text stays as a Telegram draft, so the chat list and other devices show it.
        void SaveDraft()
        {
            string text = _editing != null ? "" : (ComposeBox.Text ?? "").Trim();
            if (text == (_draftAtOpen ?? "")) return;
            var row = MainPage.Model.Dialogs.FirstOrDefault(d => Math.Abs(d.Id) == Math.Abs(_chat.PeerId));
            if (row != null)
            {
                row.Draft = text.Length > 0 ? text : null;
                if (text.Length > 0) row.LastMessage = "Draft: " + text;
                else if ((row.LastMessage ?? "").StartsWith("Draft: ")) row.LastMessage = "";
            }
            _draftAtOpen = text;
            var rpc = TgSession.RpcEngine;
            if (rpc == null) return;
            long id = _chat.PeerId, hash = _chat.AccessHash; int type = _chat.PeerType;
            var unused = new MessagesService(rpc).SaveDraftAsync(id, hash, type, text);
        }

        async Task LoadHistoryAsync()
        {
            SetBusy(true);
            // last time's messages from the phone first, so the chat shows at once
            if (_chat.Messages.Count == 0 && _topicId == 0)
            {
                var cached = MessagesService.GetCachedHistory(_chat.PeerId, _chat.PeerType);
                if (cached.Count > 0)
                {
                    foreach (var m in cached) _chat.Messages.Add(m);
                    RegroupAlbums();
                    ScrollToEnd();
                    var cachedMedia = new MediaService(null);
                    foreach (var m in cached.Where(x => !x.IsGif && (x.IsSticker ? x.DocumentMime == "image/webp" : x.PhotoId != 0 || x.DocumentThumb != null)).Reverse().ToList())
                        await LoadPhotoAsync(cachedMedia, m);
                }
            }
            try
            {
                await TgSession.EnsureConnectedAsync();
                List<MessageItemViewModel> history = _topicId != 0
                    ? await Messages.GetTopicHistoryAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, _topicId)
                    : await Messages.GetHistoryAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, 50);
                // pictures already shown from the phone carry over, so they don't blink
                var shownPics = _chat.Messages.Where(x => x.Id > 0 && x.PhotoImage != null).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().PhotoImage);
                foreach (var m in history)
                {
                    Windows.UI.Xaml.Media.Imaging.BitmapImage pic;
                    if (!m.IsSticker && shownPics.TryGetValue(m.Id, out pic)) m.PhotoImage = pic;
                }
                bool firstShow = _chat.Messages.Count == 0;
                MergeHistory(history);
                RegroupAlbums();
                UpdateKeyboard();
                if (firstShow) ScrollToEnd();   // the cached copy already scrolled; the bottom stays pinned
                SetBusy(false);

                try
                {
                    bool saved = _chat.PeerId == TgApi.SelfId;
                    int readMax = saved ? 0 : await Messages.GetReadOutboxMaxIdAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType);
                    MessagesService.ApplyReadOutbox(_chat.Messages, readMax, saved);
                }
                catch (Exception) { }   // the checks stay single; not worth an error

                var last = history.LastOrDefault();
                if (last != null && TgSession.Updates != null)
                    await TgSession.Updates.ReadHistoryAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, (int)last.Id);

                await ShowSponsoredAsync();
                var shown = _chat.Messages.ToList();
                await LoadReactionFacesAsync(shown);

                // pictures still missing (ones from last time are kept), newest first
                var media = new MediaService(TgSession.RpcEngine);
                foreach (var m in shown.Where(x => (x.PhotoId != 0 || x.DocumentThumb != null || x.IsSticker || x.IsGif) && (x.PhotoImage == null || x.IsGif)).Reverse())
                    await LoadPhotoAsync(media, m);
            }
            catch (Exception ex)
            {
                SetBusy(false);
                TgSession.Disconnect();
                await Ui.ErrorAsync("Couldn't load messages.", ex);
            }
        }

        /// <summary>
        /// Brings the shown messages (last time's copy) to Telegram's answer with as few changes as possible:
        /// unchanged messages stay, so the chat doesn't redraw or jump while it opens.
        /// </summary>
        void MergeHistory(List<MessageItemViewModel> history)
        {
            var list = _chat.Messages;
            var keep = new HashSet<long>(history.Select(h => h.Id));
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i].Id <= 0 || !keep.Contains(list[i].Id)) list.RemoveAt(i);
            for (int i = 0; i < history.Count; i++)
            {
                var m = history[i];
                if (i < list.Count && list[i].Id == m.Id)
                {
                    if (!SameShown(list[i], m)) list[i] = m;   // edited, or reactions changed
                    continue;
                }
                int at = -1;
                for (int j = i + 1; j < list.Count; j++) if (list[j].Id == m.Id) { at = j; break; }
                if (at >= 0) { list.RemoveAt(at); }
                list.Insert(i, m);
            }
            while (list.Count > history.Count) list.RemoveAt(list.Count - 1);
        }

        static bool SameShown(MessageItemViewModel a, MessageItemViewModel b)
        {
            if (a.Text != b.Text || a.PhotoId != b.PhotoId || a.DocumentId != b.DocumentId || a.IsPinned != b.IsPinned) return false;
            Func<MessageItemViewModel, string> r = m => m.ReactionChips == null ? "" : string.Join(",", m.ReactionChips.Select(c => c.Label + c.Count + c.Mine));
            return r(a) == r(b);
        }

        async Task LoadPhotoAsync(MediaService media, MessageItemViewModel m)
        {
            if (m.IsSticker)
            {
                if (m.DocumentMime == "application/x-tgsticker") { var a = LoadAnimatedStickerAsync(media, m); }
                if (m.DocumentMime == "video/webm" && VideoStickerDecoder.Available) { var v = LoadVideoStickerAsync(media, m); }
                try
                {
                    byte[] webp = m.DocumentThumb != null
                        ? await media.LoadDocumentThumbAsync(m.DocumentId, m.DocumentAccessHash, m.DocumentFileReference, m.DocumentThumb)
                        : await media.LoadStickerAsync(m.DocumentId, m.DocumentAccessHash, m.DocumentFileReference);
                    byte[] png = await Task.Run(() => WebP.ToPng(webp));
                    if (png == null) throw new InvalidOperationException("not a picture");
                    await OnUi(async () => m.PhotoImage = await Ui.ImageAsync(png, 320));
                }
                catch { await OnUi(() => { if (string.IsNullOrEmpty(m.Text) && m.StickerFrame == null && m.DocumentMime != "application/x-tgsticker") m.Text = m.StickerFallback; }); }
                return;
            }
            if (m.IsGif && m.DocumentId > 1) { var g = LoadGifAsync(media, m); }
            try
            {
                byte[] bytes = m.PhotoId != 0
                    ? await media.LoadPhotoBytesAsync(m.PhotoId, m.PhotoAccessHash, m.PhotoFileReference, m.PhotoThumbSize)
                    : await media.LoadDocumentThumbAsync(m.DocumentId, m.DocumentAccessHash, m.DocumentFileReference, m.DocumentThumb);
                await OnUi(async () => m.PhotoImage = await Ui.ImageAsync(bytes, 560));
            }
            catch { /* the bubble keeps its text */ }
        }

        readonly List<IStickerPlayer> _players = new List<IStickerPlayer>();

        async Task LoadVideoStickerAsync(MediaService media, MessageItemViewModel m)
        {
            try
            {
                byte[] webm = await media.LoadStickerAsync(m.DocumentId, m.DocumentAccessHash, m.DocumentFileReference);
                var video = await Task.Run(() => WebM.Read(webm));
                if (video == null) return;
                await OnUi(() =>
                {
                    var player = new VideoStickerPlayer(new VideoStickerDecoder(video));
                    _players.Add(player);
                    m.StickerPlayer = player;
                    m.StickerFrame = player.Source;
                    player.Play();
                });
            }
            catch { /* the still preview stays */ }
        }

        // animated stickers play once when they arrive; tap one to play it again
        async Task LoadAnimatedStickerAsync(MediaService media, MessageItemViewModel m)
        {
            try
            {
                byte[] tgs = await media.LoadStickerAsync(m.DocumentId, m.DocumentAccessHash, m.DocumentFileReference);
                var anim = await Task.Run(() => Lottie.Load(tgs));
                if (anim == null) throw new InvalidOperationException("not an animation");
                await OnUi(() =>
                {
                    var player = new StickerPlayer(anim, 160);
                    _players.Add(player);
                    m.StickerPlayer = player;
                    m.StickerFrame = player.Source;
                    player.Play();
                });
            }
            catch
            {
                await OnUi(() => { if (m.PhotoImage == null && string.IsNullOrEmpty(m.Text)) m.Text = m.StickerFallback; });
            }
        }

        // GIFs are small MP4s: keep a copy in the cache and let the chat play it
        async Task LoadGifAsync(MediaService media, MessageItemViewModel m)
        {
            if (m.DocumentSize > 4 * 1024 * 1024) return;   // big ones open in the player instead
            try
            {
                string name = "video_" + m.DocumentId + ".mp4";
                var cache = ApplicationData.Current.LocalCacheFolder;
                var file = await cache.TryGetItemAsync(name) as StorageFile;
                if (file == null || (await file.GetBasicPropertiesAsync()).Size == 0)
                {
                    byte[] bytes = await media.LoadDocumentBytesAsync(m.DocumentId, m.DocumentAccessHash, m.DocumentFileReference, m.DocumentSize);
                    file = await cache.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
                    await FileIO.WriteBytesAsync(file, bytes);
                }
                // a looping playlist of one: MediaPlayerElement plays it on its own, with no sound track to mute
                await OnUi(() =>
                {
#if WINDOWS_PHONE_APP
                    // the 8.1 chat plays it in a looping, muted MediaElement
                    m.GifSource = new Uri("ms-appdata:///localcache/" + name);
#else
                    var list = new Windows.Media.Playback.MediaPlaybackList { AutoRepeatEnabled = true };
                    list.Items.Add(new Windows.Media.Playback.MediaPlaybackItem(Windows.Media.Core.MediaSource.CreateFromStorageFile(file)));
                    m.GifSource = list;
#endif
                });
            }
            catch { /* the preview picture stays */ }
        }

        // ---------------- live updates (raised off the UI thread) ----------------

        void OnMessage(object sender, IncomingMessageEventArgs e)
        {
            if (Math.Abs(e.PeerId) != Math.Abs(_chat.PeerId)) return;
            var unused = OnUi(async () =>
            {
                if (e.MsgId != 0 && _chat.Messages.Any(m => m.Id == e.MsgId)) return;
                // in a topic, only that topic's messages (General gets the ones without a topic)
                if (_topicId != 0 && e.Message != null && (e.Message.TopicId == 0 ? 1 : e.Message.TopicId) != _topicId) return;
                string author = "";
                if (!e.IsOut && (_chat.PeerType == 2 || _chat.PeerType == 3)) author = TgSession.GetUserName(e.FromId);
                string replyAuthor = null, replyText = null;
                if (e.ReplyToMsgId > 0)
                {
                    var original = _chat.Messages.FirstOrDefault(m => m.Id == e.ReplyToMsgId);
                    replyAuthor = original == null ? "" : original.IsOutgoing ? "You" : (original.AuthorName ?? "");
                    replyText = original == null ? "Message" : Preview(original);
                }
                var msg = e.Message ?? new MessageItemViewModel
                {
                    Id = e.MsgId, FromId = e.FromId, Text = e.Text, Date = e.Date,
                    IsOutgoing = e.IsOut, ReplyToMsgId = e.ReplyToMsgId,
                    PhotoId = e.PhotoId, PhotoAccessHash = e.PhotoAccessHash, PhotoFileReference = e.PhotoFileReference,
                    PhotoThumbSize = e.PhotoThumbSize, PhotoFullThumbSize = e.PhotoFullThumbSize,
                };
                if (string.IsNullOrEmpty(msg.AuthorName)) msg.AuthorName = author;
                msg.DeliveryStatus = 1;
                if (e.ReplyToMsgId > 0) { msg.ReplyAuthor = replyAuthor; msg.ReplyText = replyText; }
                // our own message comes back from the server: replace the "sending" copy
                var mine = e.IsOut ? _chat.Messages.LastOrDefault(m => m.Id == 0 && m.IsOutgoing && m.Text == e.Text) : null;
                if (mine != null) { mine.Id = e.MsgId; mine.DeliveryStatus = 1; return; }
                bool wasNearEnd = NearEnd(true);
                _chat.Messages.Add(msg);
                RegroupAlbums();
                if (msg.Keyboard != null) UpdateKeyboard();
                if (!e.IsOut) StartBotButton.Visibility = Visibility.Collapsed;
                // reading older messages: stay there
                if (e.IsOut || wasNearEnd) ScrollToEnd();
                if (msg.PhotoId != 0 || msg.DocumentThumb != null || msg.IsSticker || msg.IsGif) await LoadPhotoAsync(new MediaService(TgSession.RpcEngine), msg);
                if (!e.IsOut && e.MsgId > 0 && TgSession.Updates != null)
                    await TgSession.Updates.ReadHistoryAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, (int)e.MsgId);
            });
        }

        void OnEdited(object sender, MessageEditedEventArgs e)
        {
            if (Math.Abs(e.PeerId) != Math.Abs(_chat.PeerId)) return;
            var unused = OnUi(() =>
            {
                var m = _chat.Messages.FirstOrDefault(x => x.Id == e.Message.Id);
                if (m == null) return;
                if (m.Text != e.Message.Text) { m.Entities = e.Message.Entities; m.Text = e.Message.Text; }
                m.IsEdited = e.Message.IsEdited;
                // bots often change their buttons by editing the message
                var rows = e.Message.BotRows;
                if (rows != null) foreach (var r in rows) foreach (var b in r.Buttons) b.Owner = m;
                m.BotRows = rows;
                if (m.Keyboard != null || e.Message.Keyboard != null) { m.Keyboard = e.Message.Keyboard; UpdateKeyboard(); }
                m.MyReaction = e.Message.MyReaction;
                m.ReactionChips = e.Message.ReactionChips;
                m.ReactionsText = e.Message.ReactionsText;
                var f = LoadReactionFacesAsync(new[] { m });
            });
        }

        void OnReactions(object sender, ReactionsChangedEventArgs e)
        {
            if (Math.Abs(e.PeerId) != Math.Abs(_chat.PeerId)) return;
            var unused = OnUi(() =>
            {
                var m = _chat.Messages.FirstOrDefault(x => x.Id == e.MessageId);
                if (m != null) { TgApi.ApplyReactions(e.Reactions, m); var f = LoadReactionFacesAsync(new[] { m }); }
            });
        }

        // ---------------- reactions ----------------

        static readonly string[] QuickReactions = { "\U0001F44D", "\u2764", "\U0001F602", "\U0001F62E", "\U0001F622", "\U0001F525", "\U0001F389", "\U0001F44E" };

        void ShowReactionPicker(FrameworkElement target, MessageItemViewModel msg)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var flyout = new Flyout { Content = new ScrollViewer
            {
                Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            } };
            foreach (var emoji in QuickReactions)
            {
                var e = emoji;
                var b = new Button
                {
                    Content = new TextBlock { Text = e, FontSize = 24, FontFamily = (Windows.UI.Xaml.Media.FontFamily)Application.Current.Resources["ContentControlThemeFontFamily"] },
                    Width = 48, Height = 48, Padding = new Thickness(0), Background = null, BorderThickness = new Thickness(0)
                };
                if (msg.MyReaction == e) b.Background = (Windows.UI.Xaml.Media.Brush)Application.Current.Resources["SystemControlHighlightListAccentLowBrush"];
                AutomationProperties.SetName(b, msg.MyReaction == e ? "Remove " + e : "React " + e);
                b.Click += (s, a) => { flyout.Hide(); var u = ReactAsync(msg, msg.MyReaction == e ? null : e); };
                row.Children.Add(b);
            }
            flyout.ShowAt(target);
        }

        async Task ReactAsync(MessageItemViewModel msg, string emoji)
        {
            try
            {
                await TgSession.EnsureConnectedAsync();
                var reactions = await Messages.SendReactionAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, (int)msg.Id, emoji);
                if (reactions != null) { TgApi.ApplyReactions(reactions, msg); await LoadReactionFacesAsync(new[] { msg }); }
                else await RefreshReactionsAsync();
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't send the reaction.", ex); }
        }

        // Telegram pushes reaction changes only in some cases, so the open chat asks for the recent messages' reactions
        async Task RefreshReactionsAsync()
        {
            if (_busy || TgSession.RpcEngine == null) return;
            var recent = _chat.Messages.Where(m => m.Id > 0 && !m.IsService).Skip(Math.Max(0, _chat.Messages.Count - 40)).ToList();
            if (recent.Count == 0) return;
            try
            {
                var map = await Messages.GetReactionsAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, recent.Select(m => (int)m.Id).ToList());
                foreach (var m in recent)
                {
                    TlObject r;
                    if (map.TryGetValue((int)m.Id, out r)) TgApi.ApplyReactions(r, m);
                }
                await LoadReactionFacesAsync(recent);
            }
            catch { /* try again on the next tick */ }
        }

        // double tap a message to send (or take back) the quick reaction
        async void Message_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            var msg = (sender as FrameworkElement)?.DataContext as MessageItemViewModel;
            if (msg == null || msg.Id <= 0 || msg.IsService || msg.IsSponsored) return;
            e.Handled = true;
            string quick = await Messages.GetQuickReactionAsync();
            await ReactAsync(msg, msg.MyReaction == quick ? null : quick);
        }

        void Reactions_Tapped(object sender, TappedRoutedEventArgs e)
        {
            var element = sender as FrameworkElement;
            var msg = element != null ? element.DataContext as MessageItemViewModel : null;
            if (msg == null || msg.Id <= 0) return;
            e.Handled = true;
            ShowReactionPicker(element, msg);
        }

        void OnDeleted(object sender, MessagesDeletedEventArgs e)
        {
            // ids are per channel in channels and account-wide elsewhere
            bool channel = _chat.PeerType == 3 || (_chat.PeerType == 2 && _chat.AccessHash != 0);
            if (channel ? e.ChannelId != Math.Abs(_chat.PeerId) : e.ChannelId != 0) return;
            var unused = OnUi(() =>
            {
                foreach (var m in _chat.Messages.Where(x => x.Id > 0 && e.Ids.Contains((int)x.Id)).ToList())
                    _chat.Messages.Remove(m);
            });
        }

        void OnOutboxRead(object sender, OutboxReadEventArgs e)
        {
            if (e.PeerId != 0 && Math.Abs(e.PeerId) != Math.Abs(_chat.PeerId)) return;
            var unused = OnUi(() =>
            {
                foreach (var m in _chat.Messages)
                    if (m.IsOutgoing && m.Id > 0 && (e.MaxId == 0 || m.Id <= e.MaxId)) m.DeliveryStatus = 2;
            });
        }

        void OnTyping(object sender, UserTypingEventArgs e)
        {
            if (Math.Abs(e.PeerId) != Math.Abs(_chat.PeerId)) return;
            var unused = OnUi(() =>
            {
                SubtitleText.Text = _chat.PeerType == 1 ? "typing..." : TgSession.GetUserName(e.UserId) + " is typing...";
                _typingReset.Stop();
                _typingReset.Start();
            });
        }

        // ---------------- sending ----------------

        async void Send_Click(object sender, RoutedEventArgs e) { await SendTextAsync(false, 0); }

        // press and hold Send: send without sound, or schedule
        void BuildSendMenu()
        {
            var menu = new MenuFlyout();
            Add(menu, "Send without sound", () => { var u = SendTextAsync(true, 0); });
            Add(menu, "Schedule message", () => { var u = ScheduleAsync(); });
            AddComposeTools(menu);
            Ui.SetContextMenu(SendButton, menu);
        }

        async Task ScheduleAsync()
        {
            if (string.IsNullOrWhiteSpace(ComposeBox.Text) || _editing != null) return;
            var start = DateTimeOffset.Now.AddHours(1);
            var date = new DatePicker { Date = start, MinYear = DateTimeOffset.Now, MaxYear = DateTimeOffset.Now.AddYears(1), Margin = new Thickness(0, 0, 0, 12) };
            var time = new TimePicker { Time = new TimeSpan(start.Hour, start.Minute, 0) };
            var panel = new StackPanel();
            panel.Children.Add(date);
            panel.Children.Add(time);
            var dialog = new ContentDialog { Title = "Schedule message", Content = panel, PrimaryButtonText = "Schedule", SecondaryButtonText = "Cancel" };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var when = new DateTimeOffset(date.Date.Year, date.Date.Month, date.Date.Day, 0, 0, 0, DateTimeOffset.Now.Offset) + time.Time;
            if (when < DateTimeOffset.Now.AddMinutes(1))
            {
                await Ui.AlertAsync("Pick a time in the future.", "Schedule message");
                return;
            }
            await SendTextAsync(false, (int)TgApi.ToUnix(when.UtcDateTime));
        }

        async Task ShowScheduledAsync()
        {
            List<MessageItemViewModel> list = null;
            await RunAsync("Couldn't load scheduled messages.", async () =>
                list = await Messages.GetScheduledAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType));
            if (list == null) return;
            if (list.Count == 0) { await Ui.AlertAsync("No messages are scheduled in this chat.", "Scheduled messages"); return; }
            var view = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 360 };
            foreach (var m in list.OrderBy(x => x.Date))
                view.Items.Add(new ListViewItem
                {
                    Tag = m,
                    Content = new TextBlock
                    {
                        Text = m.Date.ToString("g") + "\n" + (string.IsNullOrEmpty(m.Text) ? "Media" : m.Text),
                        TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis
                    }
                });
            var dialog = new ContentDialog
            {
                Title = "Scheduled messages", Content = view,
                PrimaryButtonText = "Send now", SecondaryButtonText = "Delete",
                IsPrimaryButtonEnabled = false, IsSecondaryButtonEnabled = false
            };
            // a Close button needs 16299; on the 950's 15063 base, Back closes it
#if !WINDOWS_PHONE_APP
            if (Windows.Foundation.Metadata.ApiInformation.IsPropertyPresent("Windows.UI.Xaml.Controls.ContentDialog", "CloseButtonText"))
                dialog.CloseButtonText = "Close";
#endif
            view.SelectionChanged += (s, a) => dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = view.SelectedItem != null;
            var answer = await dialog.ShowAsync();
            var picked = (view.SelectedItem as ListViewItem)?.Tag as MessageItemViewModel;
            if (picked == null || answer == ContentDialogResult.None) return;
            if (answer == ContentDialogResult.Primary)
                await RunAsync("Couldn't send the message.", async () =>
                {
                    await Messages.SendScheduledNowAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, (int)picked.Id);
                    await LoadHistoryAsync();
                });
            else if (await Ui.ConfirmAsync("Delete this scheduled message?", "Delete", "Delete"))
                await RunAsync("Couldn't delete the message.", () =>
                    Messages.DeleteScheduledAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, (int)picked.Id));
        }

        async Task SendTextAsync(bool silent, int scheduleUnix)
        {
            string text = (ComposeBox.Text ?? "").Trim();
            if (text.Length == 0) return;
            if (_editing != null) { await SaveEditAsync(text); return; }
            ComposeBox.Text = "";
            _draftAtOpen = "";   // Telegram clears the draft when the message is sent
            var reply = _replyTo;
            CancelReply_Click(null, null);

            var local = new MessageItemViewModel
            {
                Id = 0, Text = text, Date = DateTime.Now, IsOutgoing = true, DeliveryStatus = 0,
                ReplyToMsgId = reply != null ? (int)reply.Id : 0,
                ReplyAuthor = reply != null ? AuthorOf(reply) : null,
                ReplyText = reply != null ? Preview(reply) : null,
            };
            if (scheduleUnix == 0) { _chat.Messages.Add(local); ScrollToEnd(); }
            try
            {
                await TgSession.EnsureConnectedAsync();
                await Messages.SendMessageAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, text, local.ReplyToMsgId, silent, scheduleUnix);
                if (local.DeliveryStatus == 0) local.DeliveryStatus = 1;
                if (scheduleUnix > 0)
                    await Ui.AlertAsync("Scheduled for " + TgApi.FromUnix(scheduleUnix).ToString("g") +
                        ". You can see it under More, Scheduled messages.", "Message scheduled");
            }
            catch (Exception ex)
            {
                _chat.Messages.Remove(local);
                ComposeBox.Text = text;
                TgSession.Disconnect();
                await Ui.ErrorAsync("Couldn't send.", ex, "Not sent");
            }
        }

        void ComposeBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            OnInlineTextChanged();
            if (string.IsNullOrEmpty(ComposeBox.Text) || (DateTime.Now - _lastTypingSent).TotalSeconds < 5) return;
            _lastTypingSent = DateTime.Now;
            var rpc = TgSession.RpcEngine;
            if (rpc == null) return;
            var unused = Task.Run(async () =>
            {
                try { await new MessagesService(rpc).SetTypingAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType); } catch { }
            });
        }

        void Attach_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            var menu = new MenuFlyout();
            Add(menu, "Photo", () => SendPhoto());
            // private chats can get a photo that disappears after it's opened
            if (_chat.PeerType == 1 && _chat.PeerId != TgApi.SelfId)
            {
                var sub = new MenuFlyoutSubItem { Text = "Disappearing photo" };
                foreach (var t in new[] { Tuple.Create("Opens once", 0x7FFFFFFF), Tuple.Create("10 seconds", 10), Tuple.Create("30 seconds", 30), Tuple.Create("1 minute", 60) })
                {
                    var item = new MenuFlyoutItem { Text = t.Item1 };
                    int ttl = t.Item2;
                    item.Click += (s, a) => SendPhoto(ttl);
                    sub.Items.Add(item);
                }
                menu.Items.Add(sub);
            }
            AddVideoAttachments(menu);
            Add(menu, "File", () => { var u = SendFileAsync(); });
            Add(menu, "Voice message", () => { var u = RecordVoiceAsync(); });
            Add(menu, "Location", () => { var u = SendLocationAsync(); });
            AddComposeAttachments(menu);
            menu.ShowAt(AttachButton);
        }

        async Task SendFileAsync()
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add("*");
            StorageFile file = await Pickers.PickFileAsync(picker);
            if (file == null) return;
            var props = await file.GetBasicPropertiesAsync();
            if (props.Size > 100UL * 1024 * 1024)
            {
                await Ui.AlertAsync("RetroTel can send files up to 100 MB for now.", "File too big");
                return;
            }
            string caption = await AskCaptionAsync(new List<StorageFile> { file });
            if (caption == null) return;
            MessageItemViewModel local = null;
            try
            {
                SetBusy(true);
                byte[] bytes;
                using (var stream = await file.OpenStreamForReadAsync())
                using (var ms = new MemoryStream())
                {
                    await stream.CopyToAsync(ms);
                    bytes = ms.ToArray();
                }
                ComposeBox.Text = "";
                local = new MessageItemViewModel
                {
                    Id = 0, Text = caption, Date = DateTime.Now, IsOutgoing = true, DeliveryStatus = 0,
                    DocumentId = 1, DocumentName = file.Name, DocumentSize = bytes.Length,
                };
                _chat.Messages.Add(local);
                ScrollToEnd();
                await TgSession.EnsureConnectedAsync();
                var upload = new MediaUploadService(TgSession.RpcEngine);
                var input = await upload.UploadFileAsync(bytes, file.Name);
                await upload.SendFileAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, input, file.Name, file.ContentType, caption);
                local.DeliveryStatus = 1;
            }
            catch (Exception ex)
            {
                if (local != null) _chat.Messages.Remove(local);
                ComposeBox.Text = caption;
                TgSession.Disconnect();
                await Ui.ErrorAsync("Couldn't send the file.", ex, "Not sent");
            }
            finally { SetBusy(false); }
        }

        // several photos at once go out as an album (Telegram allows up to 10)
        async Task SendAlbumAsync(List<StorageFile> files)
        {
            string caption = await AskCaptionAsync(files);
            if (caption == null) return;
            var locals = new List<MessageItemViewModel>();
            try
            {
                SetBusy(true);
                var jpegs = new List<byte[]>();
                foreach (var f in files) jpegs.Add(await ShrinkAsync(f));
                ComposeBox.Text = "";
                long group = TgApi.RandomId();
                for (int i = 0; i < jpegs.Count; i++)
                {
                    var local = new MessageItemViewModel
                    {
                        Id = 0, Text = i == 0 ? caption : "", Date = DateTime.Now, IsOutgoing = true, DeliveryStatus = 0,
                        PhotoId = 1, PhotoImage = await Ui.ImageAsync(jpegs[i], 560), GroupedId = group
                    };
                    locals.Add(local);
                    _chat.Messages.Add(local);
                }
                RegroupAlbums();
                ScrollToEnd();
                await TgSession.EnsureConnectedAsync();
                await new MediaUploadService(TgSession.RpcEngine).SendAlbumAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, jpegs, caption);
                foreach (var l in locals) _chat.Messages.Remove(l);
                await LoadHistoryAsync();
            }
            catch (Exception ex)
            {
                foreach (var l in locals) _chat.Messages.Remove(l);
                await Ui.ErrorAsync("Couldn't send the photos.", ex);
            }
            finally { SetBusy(false); }
        }

        bool _isGroup;
        int _topicId;

        /// <summary>Marks neighbors that share an album so they sit together, and where group senders' pictures go.</summary>
        void RegroupAlbums()
        {
            var list = _chat.Messages;
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                long g = m.GroupedId;
                // set only what changed, so one new message doesn't redraw every bubble
                bool after = g != 0 && i > 0 && list[i - 1].GroupedId == g;
                bool before = g != 0 && i + 1 < list.Count && list[i + 1].GroupedId == g;
                if (m.GroupAfterFirst != after) m.GroupAfterFirst = after;
                if (m.GroupBeforeLast != before) m.GroupBeforeLast = before;
                // the picture sits beside the first message of a run, level with the name
                var prev = i > 0 ? list[i - 1] : null;
                bool slot = _isGroup && !m.IsOutgoing && !m.IsService && m.FromId > 0;
                if (m.AvatarSlot != slot) m.AvatarSlot = slot;
                bool sameAbove = prev != null && prev.FromId == m.FromId && !prev.IsService && !prev.IsOutgoing && !prev.IsSponsored;
                if (m.SameAuthorAbove != (slot && sameAbove)) m.SameAuthorAbove = slot && sameAbove;
                if (m.ShowAvatar != (slot && !sameAbove)) m.ShowAvatar = slot && !sameAbove;
            }
            var u = LoadAuthorPicturesAsync();
        }

        // small pictures of who reacted, shared across messages
        readonly Dictionary<long, Windows.UI.Xaml.Media.Imaging.BitmapImage> _faces = new Dictionary<long, Windows.UI.Xaml.Media.Imaging.BitmapImage>();
        readonly HashSet<long> _facesTried = new HashSet<long>();

        async Task LoadReactionFacesAsync(IEnumerable<MessageItemViewModel> messages)
        {
            var faces = messages.Where(m => m.ReactionChips != null).SelectMany(m => m.ReactionChips).SelectMany(c => c.Faces).ToList();
            if (faces.Count == 0) return;
            var media = new MediaService(TgSession.RpcEngine);
            foreach (var who in faces.GroupBy(f => f.UserId).ToList())
            {
                long id = who.Key;
                Windows.UI.Xaml.Media.Imaging.BitmapImage image;
                if (!_faces.TryGetValue(id, out image) && _facesTried.Add(id))
                {
                    long hash, photoId;
                    if (!TgApi.TryGetPhoto(id, out hash, out photoId) || photoId == 0) continue;
                    try
                    {
                        byte[] bytes = await media.LoadAvatarBytesAsync(id, hash, 1, photoId);
                        image = await Ui.ImageAsync(bytes, 40);
                        if (image != null) _faces[id] = image;
                    }
                    catch { /* initials stay */ }
                }
                if (image != null) foreach (var f in who) f.Image = image;
            }
        }

        async Task LoadAuthorPicturesAsync()
        {
            var media = new MediaService(TgSession.RpcEngine);
            foreach (var who in _chat.Messages.Where(m => m.ShowAvatar && m.AuthorImage == null && m.AuthorPhotoId != 0)
                                              .GroupBy(m => m.FromId).ToList())
            {
                var first = who.First();
                try
                {
                    byte[] bytes = await media.LoadAvatarBytesAsync(first.FromId, first.AuthorAccessHash, 1, first.AuthorPhotoId);
                    var image = await Ui.ImageAsync(bytes, 64);
                    if (image == null) continue;
                    foreach (var m in _chat.Messages.Where(x => x.FromId == first.FromId)) m.AuthorImage = image;
                }
                catch { /* initials stay */ }
            }
        }

        // ---------------- profiles ----------------

        void Title_Click(object sender, RoutedEventArgs e) { Title_Tapped(sender, null); }

        void Title_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (_chat.PeerId == TgApi.SelfId) return;   // Saved Messages
            Frame.Navigate(typeof(ProfilePage), new ProfileArgs
            {
                Id = _chat.PeerId, AccessHash = _chat.AccessHash, PeerType = _chat.PeerType, Title = _chat.Title,
                Picture = HeaderPicture.Visibility == Visibility.Visible ? HeaderImage.ImageSource as Windows.UI.Xaml.Media.Imaging.BitmapImage : null
            });
        }

        void Avatar_Tapped(object sender, TappedRoutedEventArgs e)
        {
            var msg = (sender as FrameworkElement)?.DataContext as MessageItemViewModel;
            if (msg == null || msg.FromId <= 0) return;
            e.Handled = true;
            Frame.Navigate(typeof(ProfilePage), new ProfileArgs
            {
                Id = msg.FromId, AccessHash = msg.AuthorAccessHash, PeerType = 1, Title = msg.AuthorName, Picture = msg.AuthorImage, CanMessage = true
            });
        }

        async void SendPhoto(int ttl = 0)
        {
            if (_busy) return;
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary, ViewMode = PickerViewMode.Thumbnail };
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".jpeg");
            picker.FileTypeFilter.Add(".png");
            var files = await Pickers.PickFilesAsync(picker);
            if (files == null || files.Count == 0) return;
            if (files.Count > 1 && ttl == 0) { await SendAlbumAsync(files.Take(10).ToList()); return; }
            await SendPhotoFileAsync(files[0], ttl);
        }

        /// <summary>One picture: caption step, then upload (from the picker or pasted).</summary>
        async Task SendPhotoFileAsync(StorageFile file, int ttl = 0)
        {
            string caption = await AskCaptionAsync(new List<StorageFile> { file });
            if (caption == null) return;
            MessageItemViewModel local = null;
            try
            {
                SetBusy(true);
                byte[] jpeg = await ShrinkAsync(file);
                ComposeBox.Text = "";
                local = ttl > 0
                    ? new MessageItemViewModel { Id = 0, Text = "\U0001F525 You sent a disappearing photo.", Date = DateTime.Now, IsOutgoing = true, DeliveryStatus = 0, SecretTtl = ttl }
                    : new MessageItemViewModel
                {
                    Id = 0, Text = caption, Date = DateTime.Now, IsOutgoing = true, DeliveryStatus = 0,
                    PhotoId = 1, PhotoImage = await Ui.ImageAsync(jpeg, 560),
                };
                _chat.Messages.Add(local);
                ScrollToEnd();

                await TgSession.EnsureConnectedAsync();
                var upload = new MediaUploadService(TgSession.RpcEngine);
                const int chunk = 32768;
                int parts = (jpeg.Length + chunk - 1) / chunk;
                long fileId = await upload.UploadPhotoBytesAsync(jpeg);
                await upload.SendPhotoMessageAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, fileId, parts, jpeg, caption, ttl);
                local.DeliveryStatus = 1;
            }
            catch (Exception ex)
            {
                if (local != null) _chat.Messages.Remove(local);
                ComposeBox.Text = caption;
                TgSession.Disconnect();
                await Ui.ErrorAsync("Couldn't send the photo.", ex, "Not sent");
            }
            finally { SetBusy(false); }
        }

        /// <summary>The picture as a JPEG no larger than 1280 px on its long side (as Telegram's apps send it).</summary>
        static async Task<byte[]> ShrinkAsync(StorageFile file)
        {
            using (IRandomAccessStream input = await file.OpenReadAsync())
            {
                var decoder = await BitmapDecoder.CreateAsync(input);
                uint w = decoder.OrientedPixelWidth, h = decoder.OrientedPixelHeight;
                double scale = Math.Min(1.0, 1280.0 / Math.Max(w, h));
                var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
                    new BitmapTransform
                    {
                        ScaledWidth = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * scale)),
                        ScaledHeight = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * scale)),
                        InterpolationMode = BitmapInterpolationMode.Fant,
                    },
                    ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
                var output = new InMemoryRandomAccessStream();
                var props = new BitmapPropertySet { { "ImageQuality", new BitmapTypedValue(0.82, Windows.Foundation.PropertyType.Single) } };
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, props);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
                    (uint)Math.Max(1, Math.Round(w * scale)), (uint)Math.Max(1, Math.Round(h * scale)), 96, 96, pixels.DetachPixelData());
                await encoder.FlushAsync();
                var bytes = new byte[output.Size];
                using (var reader = new DataReader(output.GetInputStreamAt(0)))
                {
                    await reader.LoadAsync((uint)output.Size);
                    reader.ReadBytes(bytes);
                }
                return bytes;
            }
        }

        // ---------------- message menu ----------------

        // Public channels carry Telegram's official sponsored message after the newest post.
        async Task ShowSponsoredAsync()
        {
            var ads = await Messages.GetSponsoredAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType);
            var ad = ads.FirstOrDefault();
            if (ad == null) return;
            _chat.Messages.Add(ad);
            await Messages.ViewSponsoredAsync(ad.SponsoredRandomId);
        }

        async Task OpenSponsoredAsync(MessageItemViewModel ad)
        {
            Uri uri;
            if (string.IsNullOrEmpty(ad.SponsoredUrl) || !Uri.TryCreate(ad.SponsoredUrl, UriKind.Absolute, out uri)) return;
            await Messages.ClickSponsoredAsync(ad.SponsoredRandomId);
            await Windows.System.Launcher.LaunchUriAsync(uri);
        }

        void Message_Tapped(object sender, TappedRoutedEventArgs e)
        {
            var element = sender as FrameworkElement;
            var msg = element != null ? element.DataContext as MessageItemViewModel : null;
            if (msg != null && msg.SecretMedia != null && !msg.IsOutgoing && msg.Id > 0)
            {
                e.Handled = true;
                OpenSecret(msg);
                return;
            }
            if (msg != null && msg.IsPaidLocked && !msg.IsOutgoing && msg.Id > 0)
            {
                e.Handled = true;
                var paid = UnlockPaidAsync(msg);
                return;
            }
            if (msg == null || !msg.IsSponsored) return;
            e.Handled = true;
            var unused = OpenSponsoredAsync(msg);
        }

        void SpoilerCover_Tapped(object sender, TappedRoutedEventArgs e)
        {
            var msg = (sender as FrameworkElement)?.DataContext as MessageItemViewModel;
            if (msg == null) return;
            e.Handled = true;
            msg.SpoilerShown = true;
        }

        void SponsorButton_Tapped(object sender, TappedRoutedEventArgs e)
        {
            var msg = (sender as FrameworkElement)?.DataContext as MessageItemViewModel;
            if (msg == null || !msg.IsSponsored) return;
            e.Handled = true;
            var unused = OpenSponsoredAsync(msg);
        }

        void Message_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            var element = sender as FrameworkElement;
            var msg = element != null ? element.DataContext as MessageItemViewModel : null;
            if (msg == null) return;
            e.Handled = true;
            var menu = new MenuFlyout();
            if (msg.IsSponsored)
            {
                Add(menu, "Open", () => { var u = OpenSponsoredAsync(msg); });
                Add(menu, "About this ad", () =>
                {
                    var u = new ContentDialog
                    {
                        Title = "About this ad",
                        Content = new TextBlock
                        {
                            FontFamily = (Windows.UI.Xaml.Media.FontFamily)Application.Current.Resources["ContentControlThemeFontFamily"],
                            TextWrapping = TextWrapping.Wrap,
                            Text = "Telegram shows sponsored messages in large public channels. Telegram says they're picked by the channel's topic, not by your personal data." +
                                   (string.IsNullOrEmpty(msg.SponsorInfo) ? "" : "\n\n" + msg.SponsorInfo)
                        },
                        PrimaryButtonText = "OK"
                    }.ShowAsync();
                });
                Ui.ShowMenu(menu, element, e);
                return;
            }
            if (msg.Id > 0 && !msg.IsService) Add(menu, "React", () => ShowReactionPicker(element, msg));
            if (msg.Id > 0) Add(menu, "Reply", () => StartReply(msg));
            if (msg.Id > 0 && !msg.IsService && _chat.PeerType == TgApi.PeerChannel && !_isGroup)
                Add(menu, "Send a Star", () => { var u = SendStarAsync(msg); });
            if (msg.HasPoll && msg.PollVoted && !msg.PollClosed && !msg.PollQuiz) Add(menu, "Retract vote", () => { var u = VoteAsync(msg, null); });
            if (msg.Id > 0 && msg.IsOutgoing && !msg.IsService && !string.IsNullOrEmpty(msg.Text)) Add(menu, "Edit", () => StartEdit(msg));
            if (msg.Id > 0 && !msg.IsService) Add(menu, "Forward", () => { var u = ForwardAsync(msg); });
            if (msg.Id > 0 && !msg.IsService) Add(menu, msg.IsPinned ? "Unpin" : "Pin", () => { var u = PinAsync(msg); });
            AddTextTools(menu, msg);
            if (!string.IsNullOrEmpty(msg.Text)) Add(menu, "Copy", () =>
            {
                Ui.Copy(msg.Text);
            });
            if (msg.Id > 0)
            {
                Add(menu, "Delete for me", () => { var u = DeleteAsync(msg, false); });
                if (msg.IsOutgoing || _chat.PeerType == 1) Add(menu, "Delete for everyone", () => { var u = DeleteAsync(msg, true); });
            }
            if (menu.Items.Count > 0) Ui.ShowMenu(menu, element, e);
        }

        static void Add(MenuFlyout menu, string text, Action click)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (s, a) => click();
            menu.Items.Add(item);
        }

        void StartReply(MessageItemViewModel msg)
        {
            _replyTo = msg;
            ReplyAuthorText.Text = AuthorOf(msg);
            ReplyMessageText.Text = Preview(msg);
            ReplyBar.Visibility = Visibility.Visible;
            ComposeBox.Focus(FocusState.Programmatic);
        }

        void CancelReply_Click(object sender, RoutedEventArgs e)
        {
            if (_editing != null && sender != null) ComposeBox.Text = "";
            _replyTo = null;
            _editing = null;
            ReplyBar.Visibility = Visibility.Collapsed;
        }

        void StartEdit(MessageItemViewModel msg)
        {
            _replyTo = null;
            _editing = msg;
            ReplyAuthorText.Text = "Edit message";
            ReplyMessageText.Text = msg.Text;
            ReplyBar.Visibility = Visibility.Visible;
            ComposeBox.Text = msg.Text;
            ComposeBox.SelectionStart = ComposeBox.Text.Length;
            ComposeBox.Focus(FocusState.Programmatic);
        }

        async Task SaveEditAsync(string text)
        {
            var msg = _editing;
            if (text == msg.Text) { CancelReply_Click(this, null); return; }
            try
            {
                SetBusy(true);
                await TgSession.EnsureConnectedAsync();
                await Messages.EditMessageAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, (int)msg.Id, text);
                msg.Entities = null;
                msg.Text = text;
                msg.IsEdited = true;
                CancelReply_Click(this, null);
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't save the change.", ex); }
            finally { SetBusy(false); }
        }

        async Task PinAsync(MessageItemViewModel msg)
        {
            bool pin = !msg.IsPinned;
            try
            {
                await TgSession.EnsureConnectedAsync();
                await Messages.SetMessagePinnedAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, (int)msg.Id, pin);
                msg.IsPinned = pin;
                await LoadPinnedAsync();
            }
            catch (Exception ex) { await Ui.ErrorAsync(pin ? "Couldn't pin the message." : "Couldn't unpin the message.", ex); }
        }

        // Forward to one of the chats in the chat list.
        async Task ForwardAsync(MessageItemViewModel msg)
        {
            var list = new ListView
            {
                ItemsSource = MainPage.Model.Dialogs.ToList(),
                DisplayMemberPath = "Title",
                SelectionMode = ListViewSelectionMode.Single,
                MaxHeight = 360
            };
            var dialog = new ContentDialog
            {
                Title = "Forward to",
                Content = list,
                PrimaryButtonText = "Forward",
                SecondaryButtonText = "Cancel",
                IsPrimaryButtonEnabled = false
            };
            list.SelectionChanged += (s, a) => dialog.IsPrimaryButtonEnabled = list.SelectedItem != null;
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var to = list.SelectedItem as ChatItemViewModel;
            if (to == null) return;
            try
            {
                SetBusy(true);
                await TgSession.EnsureConnectedAsync();
                await Messages.ForwardMessagesAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, to.Id, to.AccessHash, to.PeerType, (int)msg.Id);
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't forward.", ex); }
            finally { SetBusy(false); }
        }

        // ---------------- chat menu: search, members, admin basics, leave ----------------

        ChatItemViewModel Row { get { return MainPage.Model.Dialogs.FirstOrDefault(d => Math.Abs(d.Id) == Math.Abs(_chat.PeerId)); } }
        ProfileService Profiles { get { return new ProfileService(TgSession.RpcEngine); } }

        void More_Click(object sender, RoutedEventArgs e)
        {
            var menu = new MenuFlyout();
            Add(menu, "Scheduled messages", () => { var u = ShowScheduledAsync(); });
            Add(menu, "Search in chat", () =>
            {
                SearchBar.Visibility = Visibility.Visible;
                SearchBox.Focus(FocusState.Programmatic);
            });
            bool group = _chat.PeerType != 1;
            bool admin = Row != null && Row.CanManage;
            if (group)
            {
                Add(menu, "Members", () => { var u = MembersAsync(admin); });
                if (admin)
                {
                    Add(menu, "Add member", () => { var u = AddMemberAsync(); });
                    Add(menu, "Copy invite link", () => { var u = CopyInviteAsync(); });
                    Add(menu, "Rename", () => { var u = RenameAsync(); });
                    Add(menu, "Edit description", () => { var u = EditAboutAsync(); });
                }
                Add(menu, _chat.PeerType == 3 && (Row == null || Row.IsChannel) ? "Leave channel" : "Leave group", () => { var u = LeaveAsync(); });
            }
            menu.ShowAt(MoreButton);
        }

        #if WINDOWS_PHONE_APP
        // Windows Phone 8.1 search boxes are text boxes: Enter submits.
        void SearchBox_QuerySubmitted(object sender, Windows.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            var u = SearchBox_QuerySubmittedAsync(((TextBox)sender).Text);
        }
#else
        void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            var u = SearchBox_QuerySubmittedAsync(args.QueryText);
        }
#endif

        async System.Threading.Tasks.Task SearchBox_QuerySubmittedAsync(string text)
        {
            string q = (text ?? "").Trim();
            if (q.Length == 0) return;
            try
            {
                SetBusy(true);
                await TgSession.EnsureConnectedAsync();
                var found = await Messages.SearchAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, q);
                _chat.Messages.Clear();
                foreach (var m in found) _chat.Messages.Add(m);
                SubtitleText.Text = found.Count == 0 ? "Nothing found" : found.Count + " found";
                ScrollToEnd();
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't search.", ex); }
            finally { SetBusy(false); }
        }

        async void CloseSearch_Click(object sender, RoutedEventArgs e)
        {
            SearchBar.Visibility = Visibility.Collapsed;
            SearchBox.Text = "";
            SubtitleText.Text = _subtitle;
            await LoadHistoryAsync();
        }

        async Task<string> AskAsync(string title, string current, string button)
        {
            var box = new TextBox { Text = current ?? "", AcceptsReturn = false, TextWrapping = TextWrapping.Wrap };
            var dialog = new ContentDialog { Title = title, Content = box, PrimaryButtonText = button, SecondaryButtonText = "Cancel" };
            return await dialog.ShowAsync() == ContentDialogResult.Primary ? (box.Text ?? "").Trim() : null;
        }

        async Task RunAsync(string failure, Func<Task> action)
        {
            try
            {
                SetBusy(true);
                await TgSession.EnsureConnectedAsync();
                await action();
            }
            catch (Exception ex) { await Ui.ErrorAsync(failure, ex); }
            finally { SetBusy(false); }
        }

        async Task RenameAsync()
        {
            string title = await AskAsync("Rename", _chat.Title, "Save");
            if (string.IsNullOrEmpty(title) || title == _chat.Title) return;
            await RunAsync("Couldn't rename.", async () =>
            {
                await Profiles.RenameAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, title);
                _chat.Title = title;
                TitleText.Text = title;
                if (Row != null) Row.Title = title;
            });
        }

        async Task EditAboutAsync()
        {
            string about = null;
            await RunAsync("Couldn't load the description.", async () =>
                about = (await Profiles.GetFullProfileAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, _chat.Title)).About);
            string text = await AskAsync("Description", about, "Save");
            if (text == null || text == (about ?? "")) return;
            await RunAsync("Couldn't save the description.", () => Profiles.SetAboutAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, text));
        }

        async Task CopyInviteAsync()
        {
            await RunAsync("Couldn't get an invite link.", async () =>
            {
                string link = await Profiles.GetInviteLinkAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType);
                if (string.IsNullOrEmpty(link)) return;
                if (Ui.HasClipboard)
                {
                    Ui.Copy(link);
                    await Ui.AlertAsync(link + "\n\nCopied. Anyone with this link can join.", "Invite link");
                }
                else Ui.Copy(link);
            });
        }

        async Task<ContactItemViewModel> PickAsync(string title, List<ContactItemViewModel> people, string button)
        {
            var list = new ListView { ItemsSource = people, DisplayMemberPath = "FullName", SelectionMode = ListViewSelectionMode.Single, MaxHeight = 360 };
            var dialog = new ContentDialog { Title = title, Content = list, PrimaryButtonText = button, SecondaryButtonText = "Close", IsPrimaryButtonEnabled = false };
            list.SelectionChanged += (s, a) => dialog.IsPrimaryButtonEnabled = list.SelectedItem != null;
            if (string.IsNullOrEmpty(button)) dialog.PrimaryButtonText = "";
            return await dialog.ShowAsync() == ContentDialogResult.Primary ? list.SelectedItem as ContactItemViewModel : null;
        }

        async Task MembersAsync(bool admin)
        {
            List<ContactItemViewModel> members = null;
            await RunAsync("Couldn't load the members.", async () =>
                members = await Profiles.GetMembersAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType));
            if (members == null) return;
            var who = await PickAsync(members.Count + " members", members, admin ? "Remove" : null);
            if (who == null) return;
            if (!await Ui.ConfirmAsync("Remove " + who.FullName + " from " + _chat.Title + "?", "Remove member", "Remove")) return;
            await RunAsync("Couldn't remove the member.", () =>
                Profiles.RemoveMemberAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, who.UserId, who.AccessHash));
        }

        async Task AddMemberAsync()
        {
            List<ContactItemViewModel> contacts = null;
            await RunAsync("Couldn't load your contacts.", async () =>
                contacts = (await new ContactsService(TgSession.RpcEngine).GetContactsAsync()).OrderBy(c => c.FullName).ToList());
            if (contacts == null) return;
            var who = await PickAsync("Add member", contacts, "Add");
            if (who == null) return;
            await RunAsync("Couldn't add " + who.FullName + ".", () =>
                Profiles.AddMemberAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, who.UserId, who.AccessHash));
        }

        async Task LeaveAsync()
        {
            if (!await Ui.ConfirmAsync("Leave " + _chat.Title + "?", "Leave", "Leave")) return;
            bool left = false;
            await RunAsync("Couldn't leave.", async () =>
            {
                await Profiles.LeaveAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType);
                left = true;
            });
            if (!left) return;
            var row = Row;
            if (row != null) MainPage.Model.Dialogs.Remove(row);
            if (Frame.CanGoBack) Frame.GoBack(); else MainPage.CloseDetail(this);
        }

        // ---------------- files and links ----------------

        async void Document_Tapped(object sender, TappedRoutedEventArgs e)
        {
            var msg = (sender as FrameworkElement)?.DataContext as MessageItemViewModel;
            if (msg == null || msg.DocumentId <= 1 || _busy) return;
            e.Handled = true;
            try
            {
                SetBusy(true);
                await TgSession.EnsureConnectedAsync();
                byte[] bytes = await new MediaService(TgSession.RpcEngine).LoadDocumentBytesAsync(
                    msg.DocumentId, msg.DocumentAccessHash, msg.DocumentFileReference, msg.DocumentSize);
                string name = string.IsNullOrEmpty(msg.DocumentName) ? "file" : msg.DocumentName;
                foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
                StorageFile file = await Ui.CreateDownloadAsync(name);
                await FileIO.WriteBytesAsync(file, bytes);
                SetBusy(false);
                if (!await Windows.System.Launcher.LaunchFileAsync(file))
                    await Ui.AlertAsync("Saved " + file.Name + " to Downloads. No app on this phone opens it.", "File saved");
            }
            catch (Exception ex) { SetBusy(false); await Ui.ErrorAsync("Couldn't download the file.", ex); }
        }

        // ---------------- polls and locations ----------------

        void OnPoll(object sender, PollChangedEventArgs e)
        {
            var unused = OnUi(() =>
            {
                foreach (var m in _chat.Messages.Where(x => x.PollId == e.PollId))
                    TgApi.ApplyPoll(e.Poll, e.Results, m);
            });
        }

        async void PollOption_Tapped(object sender, TappedRoutedEventArgs e)
        {
            var option = (sender as FrameworkElement)?.DataContext as PollOption;
            if (option == null) return;
            var msg = _chat.Messages.FirstOrDefault(m => m.PollOptions != null && m.PollOptions.Contains(option));
            if (msg != null && msg.IsTodo) { e.Handled = true; await ToggleTodoAsync(msg, option); return; }
            if (msg == null || msg.Id <= 0 || msg.PollClosed || msg.PollVoted) return;
            e.Handled = true;
            if (!msg.PollMultiple) { await VoteAsync(msg, new List<byte[]> { option.Option }); return; }

            // several answers allowed: pick them in a dialog
            var panel = new StackPanel();
            var boxes = new List<CheckBox>();
            foreach (var o in msg.PollOptions)
            {
                var box = new CheckBox { Content = o.Text, IsChecked = o == option, Tag = o };
                boxes.Add(box);
                panel.Children.Add(box);
            }
            var dialog = new ContentDialog { Title = msg.PollQuestion, Content = new ScrollViewer { Content = panel, MaxHeight = 360 },
                PrimaryButtonText = "Vote", SecondaryButtonText = "Cancel" };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var picked = boxes.Where(b => b.IsChecked == true).Select(b => ((PollOption)b.Tag).Option).ToList();
            if (picked.Count > 0) await VoteAsync(msg, picked);
        }

        async Task VoteAsync(MessageItemViewModel msg, List<byte[]> options)
        {
            try
            {
                await TgSession.EnsureConnectedAsync();
                var update = await Messages.VoteAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, (int)msg.Id, options);
                if (update != null) TgApi.ApplyPoll(update.Obj("poll"), update.Obj("results"), msg);
            }
            catch (Exception ex) { await Ui.ErrorAsync(options == null ? "Couldn't take back the vote." : "Couldn't vote.", ex); }
        }

        async void Geo_Tapped(object sender, TappedRoutedEventArgs e)
        {
            var msg = (sender as FrameworkElement)?.DataContext as MessageItemViewModel;
            if (msg == null || !msg.HasGeo) return;
            e.Handled = true;
            var c = System.Globalization.CultureInfo.InvariantCulture;
            string point = msg.GeoLat.ToString(c) + "_" + msg.GeoLong.ToString(c) + "_" + Uri.EscapeDataString(msg.GeoTitle ?? "Location");
            await Windows.System.Launcher.LaunchUriAsync(new Uri("bingmaps:?collection=point." + point + "&lvl=16"));
        }

        async Task SendLocationAsync()
        {
#if WINDOWS_PHONE_APP
            // 8.1 asks no question first; reading the position fails when location is off
            if (false)
#else
            var access = await Windows.Devices.Geolocation.Geolocator.RequestAccessAsync();
            if (access != Windows.Devices.Geolocation.GeolocationAccessStatus.Allowed)
#endif
            {
                if (await Ui.ConfirmAsync("RetroTel can't use your location. You can turn it on in Settings, Privacy, Location.", "Location is off", "Open Settings"))
                    await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:privacy-location"));
                return;
            }
            try
            {
                SetBusy(true);
                var pos = await new Windows.Devices.Geolocation.Geolocator { DesiredAccuracyInMeters = 50 }.GetGeopositionAsync(
                    TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(20));
                SetBusy(false);
                var p = pos.Coordinate.Point.Position;
                if (!await Ui.ConfirmAsync("Send your current location to " + _chat.Title + "?", "Send location", "Send")) return;
                SetBusy(true);
                await TgSession.EnsureConnectedAsync();
                await Messages.SendLocationAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, p.Latitude, p.Longitude);
                await LoadHistoryAsync();
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't send your location.", ex); }
            finally { SetBusy(false); }
        }

        // ---------------- voice messages ----------------

        MessageItemViewModel _playing;

        async void Voice_Tapped(object sender, TappedRoutedEventArgs e)
        {
            var msg = (sender as FrameworkElement)?.DataContext as MessageItemViewModel;
            if (msg == null || msg.DocumentId <= 1) return;
            e.Handled = true;
            var was = _playing;
            StopVoice();
            if (was == msg) return;
            try
            {
                SetBusy(true);
                await TgSession.EnsureConnectedAsync();
                byte[] ogg = await new MediaService(TgSession.RpcEngine).LoadDocumentBytesAsync(
                    msg.DocumentId, msg.DocumentAccessHash, msg.DocumentFileReference, msg.DocumentSize);
                await Voice.PlayAsync(msg.Id, ogg);
                _playing = msg;
                msg.IsPlaying = true;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                timer.Tick += (s, a) => { if (Voice.PlayingId != msg.Id) { timer.Stop(); msg.IsPlaying = false; if (_playing == msg) _playing = null; } };
                timer.Start();
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't play the voice message.", ex); }
            finally { SetBusy(false); }
        }

        void StopVoice()
        {
            Voice.Stop();
            if (_playing != null) _playing.IsPlaying = false;
            _playing = null;
        }

        async Task RecordVoiceAsync()
        {
            StopVoice();
            try { await Voice.StartRecordingAsync(); }
            catch (UnauthorizedAccessException)
            {
                if (await Ui.ConfirmAsync("RetroTel can't use the microphone. You can turn it on in Settings, Privacy, Microphone.", "Microphone is off", "Open Settings"))
                    await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:privacy-microphone"));
                return;
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't start recording.", ex); return; }

            var time = new TextBlock { Text = "0:00", Style = (Style)Application.Current.Resources["SubheaderTextBlockStyle"] };
            var dialog = new ContentDialog
            {
                Title = "Recording",
                Content = time,
                PrimaryButtonText = "Send",
                SecondaryButtonText = "Cancel"
            };
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            timer.Tick += (s, a) =>
            {
                var t = Voice.Elapsed;
                time.Text = (int)t.TotalMinutes + ":" + t.Seconds.ToString("00");
            };
            timer.Start();
            var answer = await dialog.ShowAsync();
            timer.Stop();
            if (answer != ContentDialogResult.Primary) { Voice.Cancel(); return; }
            try
            {
                SetBusy(true);
                var voice = await Voice.StopRecordingAsync();
                if (voice == null) return;
                await TgSession.EnsureConnectedAsync();
                await new MediaUploadService(TgSession.RpcEngine).SendVoiceAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, voice.Item1, voice.Item2);
                await LoadHistoryAsync();
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't send the voice message.", ex); }
            finally { SetBusy(false); }
        }

        async void Link_Tapped(object sender, TappedRoutedEventArgs e)
        {
            var msg = (sender as FrameworkElement)?.DataContext as MessageItemViewModel;
            Uri uri;
            if (msg == null || string.IsNullOrEmpty(msg.LinkUrl) || !Uri.TryCreate(msg.LinkUrl, UriKind.Absolute, out uri)) return;
            e.Handled = true;
            await Links.OpenAsync(uri);
        }

        async Task DeleteAsync(MessageItemViewModel msg, bool everyone)
        {
            string question = everyone ? "Delete this message for everyone in the chat?" : "Delete this message on your devices? Others in the chat still see it.";
            if (!await Ui.ConfirmAsync(question, "Delete message", "Delete")) return;
            try
            {
                await TgSession.EnsureConnectedAsync();
                await Messages.DeleteMessagesAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, (int)msg.Id, everyone);
                _chat.Messages.Remove(msg);
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't delete.", ex); }
        }

        string AuthorOf(MessageItemViewModel m)
        {
            if (m.IsOutgoing) return "You";
            if (!string.IsNullOrEmpty(m.AuthorName)) return m.AuthorName;
            return _chat.Title;
        }

        static string Preview(MessageItemViewModel m)
        {
            return !string.IsNullOrEmpty(m.Text) ? m.Text : m.HasPhoto ? "Photo" : m.HasDocument ? (m.DocumentName ?? "File") : "Message";
        }

        // a disappearing photo or video: tell Telegram it was opened, show it once, then it's gone here too
        void OpenSecret(MessageItemViewModel msg)
        {
            var s = msg.SecretMedia;
            msg.SecretMedia = null;
            msg.Text = "\U0001F525 Disappearing " + (s.IsVideo ? "video" : "photo") + " (opened)";
            var read = ReadSecretAsync((int)msg.Id);
            StopVoice();
            int ttl = msg.SecretTtl >= 0x7FFFFFFF ? 0 : msg.SecretTtl;
            if (s.IsVideo && s.DocumentId > 1)
                App.Root.Navigate(typeof(VideoPage), new VideoArgs
                {
                    Id = s.DocumentId, AccessHash = s.DocumentAccessHash, FileReference = s.DocumentFileReference,
                    Size = s.DocumentSize, Name = s.DocumentName, Disappearing = true
                });
            else if (s.PhotoId > 1)
                App.Root.Navigate(typeof(PhotoPage), new PhotoArgs
                {
                    PhotoId = s.PhotoId, AccessHash = s.PhotoAccessHash, FileReference = s.PhotoFileReference,
                    Size = s.PhotoFullThumbSize ?? "y", Title = _chat.Title, Disappearing = true, Seconds = ttl
                });
        }

        async Task ReadSecretAsync(int id)
        {
            try
            {
                await TgSession.EnsureConnectedAsync();
                await new MessagesService(TgSession.RpcEngine).ReadContentsAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, id);
            }
            catch { }
        }

        // ---------------- photos ----------------

        void Photo_Tapped(object sender, TappedRoutedEventArgs e)
        {
            var msg = (sender as FrameworkElement)?.DataContext as MessageItemViewModel;
            var player = msg != null ? msg.StickerPlayer as IStickerPlayer : null;
            if (player != null) { e.Handled = true; player.Play(); return; }
            if (msg != null && msg.IsVideo && msg.DocumentId > 1)
            {
                e.Handled = true;
                StopVoice();
                App.Root.Navigate(typeof(VideoPage), new VideoArgs
                {
                    Id = msg.DocumentId, AccessHash = msg.DocumentAccessHash, FileReference = msg.DocumentFileReference,
                    Size = msg.DocumentSize, IsGif = msg.IsGif, Name = msg.DocumentName
                });
                return;
            }
            if (msg == null || msg.PhotoId <= 1) return;
            e.Handled = true;
            App.Root.Navigate(typeof(PhotoPage), new PhotoArgs
            {
                PhotoId = msg.PhotoId, AccessHash = msg.PhotoAccessHash, FileReference = msg.PhotoFileReference,
                Size = !string.IsNullOrEmpty(msg.PhotoFullThumbSize) ? msg.PhotoFullThumbSize : "y",
                Preview = msg.PhotoImage, Title = _chat.Title,
            });
        }

        // ---------------- helpers ----------------

        ScrollViewer _scroller;
        /// <summary>True when the list is at (or close to) the newest message.</summary>
        bool NearEnd(bool fallback)
        {
            if (_scroller == null) _scroller = Ui.FindChild<ScrollViewer>(MessagesList);
            if (_scroller == null) return fallback;
            return _scroller.VerticalOffset >= _scroller.ScrollableHeight - 120;
        }

        void ScrollToEnd()
        {
            if (_chat.Messages.Count > 0) MessagesList.ScrollIntoView(_chat.Messages[_chat.Messages.Count - 1]);
        }

        void SetBusy(bool busy)
        {
            _busy = busy;
            Busy.IsIndeterminate = busy;
            Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            AttachButton.IsEnabled = !busy;
        }

        Task OnUi(DispatchedHandler action)
        {
            if (Dispatcher.HasThreadAccess) { action(); return Task.FromResult(true); }
            return Dispatcher.RunAsync(CoreDispatcherPriority.Normal, action).AsTask();
        }

        Task OnUi(Func<Task> action)
        {
            var done = new TaskCompletionSource<bool>();
            var unused = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, async () =>
            {
                try { await action(); done.TrySetResult(true); }
                catch (Exception ex) { CrashLog.Write("chat ui", ex); done.TrySetResult(false); }
            });
            return done.Task;
        }
    }
}
