// A forum group opens on its list of topics; each topic opens as its own chat.
using System;
using MetroTelegram;
using MetroTelegram.TL;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace RetroTel
{
    public sealed partial class TopicsPage : Page
    {
        ChatArgs _chat;

        public TopicsPage() { InitializeComponent(); }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            var args = e.Parameter as ChatArgs;
            if (args != null) _chat = args;
            if (_chat == null) return;
            TitleText.Text = _chat.Title;
            try
            {
                Busy.Visibility = Visibility.Visible;
                await TgSession.EnsureConnectedAsync();
                var topics = await new DialogsService(TgSession.RpcEngine).GetTopicsAsync(_chat.Id, _chat.AccessHash, _chat.PeerType);
                List.ItemsSource = topics;
                EmptyText.Text = "No topics yet.";
                EmptyText.Visibility = topics.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't load the topics.", ex); }
            finally { Busy.Visibility = Visibility.Collapsed; }
        }

        void Topic_Click(object sender, ItemClickEventArgs e)
        {
            var t = e.ClickedItem as ForumTopic;
            if (t == null) return;
            Frame.Navigate(typeof(ChatPage), new ChatArgs
            {
                Id = _chat.Id, AccessHash = _chat.AccessHash, PeerType = _chat.PeerType, Title = _chat.Title,
                TopicId = t.Id, TopicTitle = t.Title
            });
        }

        void Title_Click(object sender, RoutedEventArgs e) { Title_Tapped(sender, null); }

        void Title_Tapped(object sender, TappedRoutedEventArgs e)
        {
            Frame.Navigate(typeof(ProfilePage), new ProfileArgs { Id = _chat.Id, AccessHash = _chat.AccessHash, PeerType = _chat.PeerType, Title = _chat.Title });
        }
    }
}
