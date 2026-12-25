// Archived chats (Telegram's folder 1), or search: people and chats by name, then messages
// that contain the text, from TL/DialogsService.cs.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace RetroTel
{
    public sealed partial class ChatListPage : Page
    {
        public const string Archive = "archive", Search = "search";
        readonly ObservableCollection<ChatItemViewModel> _items = new ObservableCollection<ChatItemViewModel>();
        string _mode;

        public ChatListPage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Enabled;
            List.ItemsSource = _items;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            // over the list in a wide window: the list's own (acrylic) background shows through
            if (Frame != App.Root) Background = null;
            if (e.NavigationMode == NavigationMode.Back) return;
            _mode = e.Parameter as string ?? Archive;
            _items.Clear();
            EmptyText.Visibility = Visibility.Collapsed;
            if (_mode == Search)
            {
                TitleText.Text = "SEARCH";
                SearchBox.Visibility = Visibility.Visible;
                SearchBox.Focus(FocusState.Programmatic);
                return;
            }
            TitleText.Text = "ARCHIVED CHATS";
            await LoadAsync(async d => await d.GetDialogsAsync(100, 1), "No archived chats.");
        }

        #if WINDOWS_PHONE_APP
        // Windows Phone 8.1 search boxes are text boxes: Enter submits.
        void Search_QuerySubmitted(object sender, Windows.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            var u = Search_QuerySubmittedAsync(((TextBox)sender).Text);
        }
#else
        void Search_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            var u = Search_QuerySubmittedAsync(args.QueryText);
        }
#endif

        async System.Threading.Tasks.Task Search_QuerySubmittedAsync(string text)
        {
            string q = (text ?? "").Trim();
            if (q.Length == 0) return;
            await LoadAsync(async d => await d.SearchAsync(q, 30), "Nothing found for \"" + q + "\".");
        }

        async Task LoadAsync(Func<DialogsService, Task<List<ChatItemViewModel>>> load, string empty)
        {
            Busy.IsIndeterminate = true;
            Busy.Visibility = Visibility.Visible;
            try
            {
                await TgSession.EnsureConnectedAsync();
                var rows = await load(new DialogsService(TgSession.RpcEngine));
                _items.Clear();
                foreach (var r in rows) _items.Add(r);
                EmptyText.Text = empty;
                EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                await LoadAvatarsAsync(rows);
            }
            catch (Exception ex)
            {
                TgSession.Disconnect();
                await Ui.ErrorAsync(_mode == Search ? "Couldn't search." : "Couldn't load archived chats.", ex);
            }
            finally
            {
                Busy.IsIndeterminate = false;
                Busy.Visibility = Visibility.Collapsed;
            }
        }

        async Task LoadAvatarsAsync(List<ChatItemViewModel> rows)
        {
            var media = new MediaService(TgSession.RpcEngine);
            foreach (var d in rows.Where(x => x.PhotoId != 0 && x.AvatarImage == null))
            {
                try { d.AvatarImage = await Ui.ImageAsync(await media.LoadAvatarBytesAsync(d.Id, d.AccessHash, d.PeerType, d.PhotoId), 80); }
                catch { }
            }
        }

        void Chat_Click(object sender, ItemClickEventArgs e)
        {
            var chat = e.ClickedItem as ChatItemViewModel;
            if (chat == null) return;
            if (MainPage.OpenFromList(this, chat)) return;   // wide window: the chat opens on the right
            ChatArgs.Open(Frame, chat);
        }

        void List_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            ChatMenu.Show(List, e, chat =>
            {
                // leaving the archive: show it in the chat list on the next refresh
                if (_mode == Archive && !chat.IsArchived) _items.Remove(chat);
            });
        }
    }
}
