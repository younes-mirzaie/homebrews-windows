// Stories from people and channels you follow. Tap someone to watch theirs.
using System;
using MetroTelegram;
using MetroTelegram.TL;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RetroTel
{
    public sealed partial class StoriesPage : Page
    {
        public StoriesPage() { InitializeComponent(); }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            try
            {
                Busy.Visibility = Visibility.Visible;
                await TgSession.EnsureConnectedAsync();
                var peers = await new DialogsService(TgSession.RpcEngine).GetStoryPeersAsync();
                List.ItemsSource = peers;
                EmptyText.Visibility = peers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't load stories.", ex); }
            finally { Busy.Visibility = Visibility.Collapsed; }
        }

        void Peer_Click(object sender, ItemClickEventArgs e)
        {
            var p = e.ClickedItem as StoryPeer;
            if (p != null) Frame.Navigate(typeof(StoryPage), p);
        }
    }
}
