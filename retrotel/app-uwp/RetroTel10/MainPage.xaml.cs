// Chats and contacts. The lists come from the shared core (TL/DialogsService.cs,
// TL/ContactsService.cs); profile pictures load one by one after the list shows.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.Services;
using MetroTelegram.TL;
using MetroTelegram.Crypto;
using MetroTelegram.ViewModels;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RetroTel
{
    /// <summary>What a chat page opens with.</summary>
    public sealed class ChatArgs
    {
        public long Id;
        public long AccessHash;
        public int PeerType;      // 1 user, 2 group, 3 channel
        public string Title;
        public int TopicId;       // a forum topic, 0 for the whole chat
        public string TopicTitle;
        public string StartParam;   // a bot opened from a t.me/bot?start=... link

        /// <summary>Forum groups open on their topic list, other chats directly.</summary>
        public static void Open(Frame frame, ChatItemViewModel chat)
        {
            var args = new ChatArgs { Id = chat.Id, AccessHash = chat.AccessHash, PeerType = chat.PeerType, Title = chat.Title };
            frame.Navigate(chat.IsForum ? typeof(TopicsPage) : typeof(ChatPage), args);
        }
    }

    public sealed partial class MainPage : Page
    {
        /// <summary>The chats and contacts, kept while the app runs (the chat page updates unread counts).</summary>
        public static readonly MainViewModel Model = new MainViewModel();

        bool _loading, _loadedOnce;

        public MainPage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required;
            ChatsList.ItemsSource = Model.Dialogs;
            // press and hold (or right-click) your picture: switch account or add one
            var accounts = new MenuFlyout();
            accounts.Opening += (s, e) => FillAccountsMenu(accounts);
            Ui.SetContextMenu(MeButton, accounts);
            SetUpWide();
            // rows carry their kind (never names or text) as an automation id, for UI checks
            ChatsList.ContainerContentChanging += (s, a) =>
            {
                var c = a.Item as ChatItemViewModel;
                if (c != null && a.ItemContainer != null) Windows.UI.Xaml.Automation.AutomationProperties.SetAutomationId(a.ItemContainer, c.RowKind);
            };
            StartListening();
        }

        static void FillAccountsMenu(MenuFlyout menu)
        {
            menu.Items.Clear();
            foreach (var a in AuthKeyStorage.SignedInAccounts())
            {
                string name = string.IsNullOrEmpty(a.CurrentUserName) ? "+" + a.CurrentUserPhone : a.CurrentUserName;
                int slot = a.Slot;
                var item = new ToggleMenuFlyoutItem { Text = name, IsChecked = slot == TgSession.Storage.Slot };
                item.Click += (s, e) => { if (slot != TgSession.Storage.Slot) SettingsPage.SwitchTo(slot); else ((ToggleMenuFlyoutItem)s).IsChecked = true; };
                menu.Items.Add(item);
            }
            if (AuthKeyStorage.FreeSlot() >= 0)
            {
                menu.Items.Add(new MenuFlyoutSeparator());
                var add = new MenuFlyoutItem { Text = "Add account" };
                add.Click += (s, e) => SettingsPage.AddAccount();
                menu.Items.Add(add);
            }
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            string crash = CrashLog.TakeLast();
            if (crash != null)
            {
                // after the window is up and the list is loading, never before: a dialog during launch can keep
                // the window from activating
                if (crash.Length > 600) crash = crash.Substring(0, 600) + "...";
                var later = Dispatcher.RunAsync(CoreDispatcherPriority.Low, async () =>
                {
                    await Task.Delay(1500);
                    try { await Ui.AlertAsync("RetroTel ran into a problem last time. Details for the developer:\n\n" + crash); } catch { }
                });
            }
            SecretChats.Changed += OnSecretChanged;
            ShowBackButton();
            bool stale = _reloadOnReturn;
            _reloadOnReturn = false;
            if (!_loadedOnce || stale || e.NavigationMode != NavigationMode.Back) await LoadAsync();
            else AddSecretChats();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            SecretChats.Changed -= OnSecretChanged;
            base.OnNavigatedFrom(e);
        }

        void OnSecretChanged(object sender, SecretChatEventArgs e)
        {
            var u = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, AddSecretChats);
        }

        /// <summary>Back on screen after being away: the chat list catches up on its own.</summary>
        public void RefreshOnResume() { var unused = LoadAsync(); }


        void Search_Click(object sender, RoutedEventArgs e) { OpenList(ChatListPage.Search); }

        void Settings_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(SettingsPage)); }

        void Saved_Click(object sender, RoutedEventArgs e)
        {
            TgSession.Init();
            long self = TgSession.Storage != null ? TgSession.Storage.CurrentUserId : 0;
            if (self == 0) return;
            ChatFrame.Navigate(typeof(ChatPage), new ChatArgs { Id = self, PeerType = 1, Title = "Saved Messages" });
            ChatOpened(null);
        }



        // Telegram chat folders as a strip of toggle buttons over the chat list: All, then each folder
        ChatFolder _folder;

        void ShowFolders(List<ChatFolder> folders)
        {
            FolderButtons.Children.Clear();
            FolderStrip.Visibility = folders.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (folders.Count == 0) { SelectFolder(null); return; }
            AddFolderButton("All", null);
            foreach (var f in folders) AddFolderButton(f.Title, f);
            var same = folders.FirstOrDefault(f => _folder != null && f.Title == _folder.Title);
            SelectFolder(same);
        }

        void AddFolderButton(string title, ChatFolder folder)
        {
            var b = new Windows.UI.Xaml.Controls.Primitives.ToggleButton { Content = title, Tag = folder, Margin = new Thickness(4, 0, 4, 0), MinWidth = 48 };
            b.Click += (s, e) => SelectFolder(folder);
            FolderButtons.Children.Add(b);
        }

        void SelectFolder(ChatFolder folder)
        {
            _folder = folder;
            foreach (var b in FolderButtons.Children.OfType<Windows.UI.Xaml.Controls.Primitives.ToggleButton>())
                b.IsChecked = b.Tag == folder;
            if (folder == null) ChatsList.ItemsSource = Model.Dialogs;
            else ChatsList.ItemsSource = folder.Filter(Model.Dialogs);
        }

        // ---------------- calls and settings tabs ----------------

        bool _callsLoaded, _meShown;

        async void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AddContactButton.Visibility = Tabs.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
            if (Tabs.SelectedIndex == 1 && !_callsLoaded) await LoadCallsAsync();
        }

        async Task LoadCallsAsync()
        {
            try
            {
                await TgSession.EnsureConnectedAsync();
                var calls = await new MessagesService(TgSession.RpcEngine).GetCallsAsync();
                CallsList.ItemsSource = calls;
                CallsEmpty.Visibility = calls.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                _callsLoaded = true;
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't load your calls.", ex); }
        }

        void Call_Click(object sender, ItemClickEventArgs e)
        {
            var c = e.ClickedItem as CallItem;
            if (c == null) return;
            ChatFrame.Navigate(typeof(ChatPage), new ChatArgs { Id = c.PeerId, AccessHash = c.AccessHash, PeerType = 1, Title = c.Name });
            ChatOpened(null);
        }

        void ChatsList_RightTapped(object sender, Windows.UI.Xaml.Input.RightTappedRoutedEventArgs e)
        {
            ChatMenu.Show(ChatsList, e, chat =>
            {
                // archived chats leave the main list
                if (chat.IsArchived) Model.Dialogs.Remove(chat);
            });
        }

        void Chat_Click(object sender, ItemClickEventArgs e)
        {
            var chat = e.ClickedItem as ChatItemViewModel;
            if (chat == null) return;
            if (chat.SpecialRow == 1) { OpenList(ChatListPage.Archive); return; }
            if (chat.SpecialRow == 2) { ChatFrame.Navigate(typeof(SecretChatPage), chat.SecretChatId); ChatOpened(chat); return; }
            if (chat.SpecialRow == 4) { Frame.Navigate(typeof(StoriesPage)); return; }
            if (chat.SpecialRow == 3) { ChatFrame.Navigate(typeof(ChatPage), new ChatArgs { Id = chat.Id, AccessHash = chat.AccessHash, PeerType = 1, Title = chat.Title }); ChatOpened(chat); return; }
            ChatArgs.Open(ChatFrame, chat);
            ChatOpened(chat);
        }

        static ChatItemViewModel ArchiveRow(List<ChatItemViewModel> archived)
        {
            return new ChatItemViewModel
            {
                SpecialRow = 1,
                Title = "Archived chats",
                AvatarInitials = "",
                IconGlyph = Ui.Glyph("\uE7B8"),   // MDL2 Package, a box
                LastMessage = string.Join(", ", archived.Take(5).Select(c => c.Title)),
                Date = archived.Max(c => c.Date),
                UnreadCount = archived.Sum(c => c.UnreadCount),
                IsMuted = true,
            };
        }

        // secret chats live on this phone: they go in among the others by date
        void AddSecretChats()
        {
            foreach (var row in Model.Dialogs.Where(d => d.SpecialRow == 2).ToList()) Model.Dialogs.Remove(row);
            foreach (var c in SecretChats.All)
            {
                var last = c.Last;
                var row = new ChatItemViewModel
                {
                    SpecialRow = 2, SecretChatId = c.Id, Id = c.PeerId, PeerType = 1,
                    Title = "\U0001F512 " + c.Title,
                    AvatarInitials = TgApi.Initials(c.Title),
                    LastMessage = c.State == 0 ? "Waiting for " + c.Title + " to come online..." : c.State == 2 ? "Secret chat ended"
                        : last == null ? "Secret chat started" : (last.Out ? "You: " : "") + last.Text,
                    Date = TgApi.FromUnix(last != null ? last.Date : c.Date),
                    UnreadCount = c.Unread,
                };
                int at = Model.Dialogs.Count;
                for (int i = 0; i < Model.Dialogs.Count; i++)
                {
                    var d = Model.Dialogs[i];
                    if (d.SpecialRow == 1 || d.IsPinned) continue;
                    if (d.Date < row.Date) { at = i; break; }
                }
                Model.Dialogs.Insert(at, row);
            }
        }

        void Contact_Click(object sender, ItemClickEventArgs e)
        {
            var c = e.ClickedItem as ContactItemViewModel;
            if (c == null) return;
            ChatFrame.Navigate(typeof(ChatPage), new ChatArgs { Id = c.UserId, AccessHash = c.AccessHash, PeerType = 1, Title = c.FullName });
            ChatOpened(null);
        }

        /// <param name="quiet">only the chat list, merged in place, with no status text (a change while the app is open)</param>
        async Task LoadAsync(bool quiet = false)
        {
            if (_loading) return;
            _loading = true;
            // last time's list from the phone first, so it shows at once; Telegram's answer replaces it
            if (Model.Dialogs.Count == 0)
            {
                var cached = DialogsService.GetCachedDialogs(0);
                if (cached.Count > 0)
                {
                    var cachedArchive = DialogsService.GetCachedDialogs(1);
                    if (cachedArchive.Count > 0) Model.Dialogs.Add(ArchiveRow(cachedArchive));
                    foreach (var d in cached) if (!d.IsArchived) Model.Dialogs.Add(d);
                    AddSecretChats();
                    var pics = LoadAvatarsAsync(cached);
                }
            }
            if (!quiet) SetBusy(true, "Connecting...");
            try
            {
                await TgSession.EnsureConnectedAsync(s => { if (!quiet) SetBusy(true, s); });
                if (!quiet) SetBusy(true, "Updating chats...");
                var dialogs = await new DialogsService(TgSession.RpcEngine).GetDialogsAsync(100);
                List<ChatItemViewModel> archived = null;
                try { archived = await new DialogsService(TgSession.RpcEngine).GetDialogsAsync(20, 1); }
                catch { }
                await OnUi(() =>
                {
                    // keep pictures already shown, so rows don't flash back to initials
                    var shown = Model.Dialogs.Where(d => d.AvatarImage != null).GroupBy(d => d.Id).ToDictionary(g => g.Key, g => g.First());
                    foreach (var d in dialogs)
                    {
                        ChatItemViewModel old;
                        if (shown.TryGetValue(d.Id, out old) && old.PhotoId == d.PhotoId) d.AvatarImage = old.AvatarImage;
                    }
                    // archived chats stay out of the list; one row on top opens them
                    var fresh = new List<ChatItemViewModel>();
                    if (archived != null && archived.Count > 0) fresh.Add(ArchiveRow(archived));
                    foreach (var d in dialogs) if (!d.IsArchived) fresh.Add(d);
                    Model.Merge(fresh);
                    AddSecretChats();
                    ChatsEmpty.Visibility = Model.Dialogs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                });
                _loadedOnce = true;
                if (quiet)
                {
                    await LoadAvatarsAsync(Model.Dialogs.ToList());
                    return;
                }

                try
                {
                    var folders = await new DialogsService(TgSession.RpcEngine).GetFoldersAsync();
                    await OnUi(() => ShowFolders(folders));
                }
                catch (Exception ex) { CrashLog.Note("folders", ex); }

                // secret chat news that came while RetroTel was closed
                try { await SecretChats.CatchUpAsync(); }
                catch (Exception ex) { CrashLog.Note("secret chats", ex); }

                SetBusy(true, "Updating contacts...");
                try
                {
                    List<ContactItemViewModel> contacts = await new ContactsService(TgSession.RpcEngine).GetContactsAsync();
                    var groups = AlphaKeyGroup<ContactItemViewModel>.CreateGroups(contacts);
                    await OnUi(() =>
                    {
                        ContactGroups.Source = groups;
                        ContactsEmpty.Visibility = groups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                    });
                }
                catch (Exception ex) { CrashLog.Note("contacts", ex); }

                SetBusy(false);
                await ShowTopRowsAsync();
                if (!_meShown) { _meShown = true; var me = ShowMeAsync(); }
                await LoadAvatarsAsync(dialogs);
            }
            catch (Exception ex)
            {
                SetBusy(false);
                string raw = ex.Message ?? "";
                if (raw.Contains("AUTH_KEY_UNREGISTERED") || raw.Contains("SESSION_REVOKED") || raw.Contains("UNAUTHORIZED"))
                {
                    TgSession.Disconnect();
                    TgSession.Storage.Clear();
                    await Ui.AlertAsync("You were signed out of Telegram on this device. Sign in again.", "Signed out");
                    App.StartOver(typeof(SignInPage));
                    return;
                }
                if (quiet) { CrashLog.Note("list refresh", ex); return; }
                TgSession.Disconnect();
                await Ui.ErrorAsync("Couldn't update your chats.", ex);
            }
            finally { _loading = false; }
        }

        async Task LoadAvatarsAsync(List<ChatItemViewModel> dialogs)
        {
            var media = new MediaService(TgSession.RpcEngine);
            foreach (var d in dialogs.Where(x => x.PhotoId != 0 && x.AvatarImage == null && !x.IsSelf && x.SpecialRow == 0))
            {
                try
                {
                    byte[] bytes = await media.LoadAvatarBytesAsync(d.Id, d.AccessHash, d.PeerType, d.PhotoId);
                    await OnUi(async () => d.AvatarImage = await Ui.ImageAsync(bytes, 80));
                }
                catch { /* a missing picture keeps the initials */ }
            }
        }

        void SetBusy(bool busy, string text = "")
        {
            var unused = OnUi(() =>
            {
                Busy.IsIndeterminate = busy;
                Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
                StatusText.Text = busy ? (text ?? "") : "";
            });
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
                catch (Exception ex) { done.TrySetException(ex); }
            });
            return done.Task;
        }
    }
}
