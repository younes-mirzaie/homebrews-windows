// Watches one person's or channel's stories in order and tells Telegram which were seen.
using System;
using System.Collections.Generic;
using MetroTelegram;
using MetroTelegram.Services;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace RetroTel
{
    public sealed partial class StoryPage : Page
    {
        StoryPeer _peer;
        List<MessageItemViewModel> _stories = new List<MessageItemViewModel>();
        int _index;
        int _readUpTo;
        readonly DispatcherTimer _advance = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };

        public StoryPage()
        {
            InitializeComponent();
            _advance.Tick += (s, e) => { _advance.Stop(); var u = ShowAsync(_index + 1); };
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _peer = e.Parameter as StoryPeer;
            if (_peer == null) return;
            TitleText.Text = _peer.Title;
            try
            {
                await TgSession.EnsureConnectedAsync();
                _stories = await new DialogsService(TgSession.RpcEngine).GetStoriesAsync(_peer);
                if (_stories.Count == 0) { InfoText.Text = "This story has expired."; Busy.Visibility = Visibility.Collapsed; return; }
                await ShowAsync(0);
            }
            catch (Exception ex) { Busy.Visibility = Visibility.Collapsed; await Ui.ErrorAsync("Couldn't load the story.", ex); }
        }

        protected override async void OnNavigatedFrom(NavigationEventArgs e)
        {
            _advance.Stop();
            StopVideo();
            base.OnNavigatedFrom(e);
            if (_readUpTo > 0 && _peer != null)
            {
                try { await new DialogsService(TgSession.RpcEngine).ReadStoriesAsync(_peer, _readUpTo); } catch { }
            }
        }

        void Story_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (_stories.Count == 0) return;
            bool forward = e.GetPosition(this).X > ActualWidth / 3;
            var u = ShowAsync(forward ? _index + 1 : _index - 1);
        }

        async System.Threading.Tasks.Task ShowAsync(int index)
        {
            _advance.Stop();
            if (index < 0) index = 0;
            if (index >= _stories.Count) { if (Frame.CanGoBack) Frame.GoBack(); return; }
            _index = index;
            var s = _stories[index];
            _readUpTo = Math.Max(_readUpTo, (int)s.Id);
            InfoText.Text = (index + 1) + " of " + _stories.Count + ", " + s.Date.ToString("t");
            CaptionText.Text = s.Text ?? "";
            CaptionPanel.Visibility = string.IsNullOrEmpty(s.Text) ? Visibility.Collapsed : Visibility.Visible;
            StopVideo();
            Picture.Source = null;
            Busy.Visibility = Visibility.Visible;
            try
            {
                var media = new MediaService(TgSession.RpcEngine);
                if (s.PhotoId != 0)
                {
                    byte[] bytes = await media.LoadPhotoBytesAsync(s.PhotoId, s.PhotoAccessHash, s.PhotoFileReference,
                        string.IsNullOrEmpty(s.PhotoFullThumbSize) ? "y" : s.PhotoFullThumbSize);
                    if (_index != index) return;
                    Picture.Source = await Ui.ImageAsync(bytes);
                    _advance.Start();
                }
                else if (s.IsVideo && s.DocumentId != 0)
                {
                    string name = "story_" + s.DocumentId + ".mp4";
                    var cache = ApplicationData.Current.LocalCacheFolder;
                    var file = await cache.TryGetItemAsync(name) as StorageFile;
                    if (file == null)
                    {
                        byte[] bytes = await media.LoadDocumentBytesAsync(s.DocumentId, s.DocumentAccessHash, s.DocumentFileReference, s.DocumentSize);
                        file = await cache.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
                        await FileIO.WriteBytesAsync(file, bytes);
                    }
                    if (_index != index) return;
#if WINDOWS_PHONE_APP
                    Player.AutoPlay = true;
                    Player.Tag = index;
                    Player.SetSource(await file.OpenReadAsync(), file.ContentType);
#else
                    var player = new MediaPlayer { Source = MediaSource.CreateFromStorageFile(file), AutoPlay = true };
                    player.MediaEnded += async (p, a) => await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => { var u = ShowAsync(index + 1); });
                    Player.SetMediaPlayer(player);
#endif
                    Player.Visibility = Visibility.Visible;
                }
                else InfoText.Text += ". This kind of story can't be shown here yet.";
            }
            catch (Exception ex) { InfoText.Text += ". " + FriendlyErrors.ToText(ex); }
            finally { if (_index == index) Busy.Visibility = Visibility.Collapsed; }
        }

        void StopVideo()
        {
#if WINDOWS_PHONE_APP
            Player.Stop();
            Player.Source = null;
            Player.Visibility = Visibility.Collapsed;
#else
            var player = Player.MediaPlayer;
            Player.SetMediaPlayer(null);
            Player.Visibility = Visibility.Collapsed;
            if (player != null) { player.Pause(); player.Dispose(); }
#endif
        }

#if WINDOWS_PHONE_APP
        // the 8.1 page's MediaElement raises this; go on to the next story
        void Player_MediaEnded(object sender, RoutedEventArgs e)
        {
            if (Player.Tag is int) { var u = ShowAsync((int)Player.Tag + 1); }
#endif
        }
    }
}
