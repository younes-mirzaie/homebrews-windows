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

        async void Search_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            string q = (args.QueryText ?? "").Trim();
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
            Frame.Navigate(typeof(ChatPage), new ChatArgs { Id = chat.Id, AccessHash = chat.AccessHash, PeerType = chat.PeerType, Title = chat.Title });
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
