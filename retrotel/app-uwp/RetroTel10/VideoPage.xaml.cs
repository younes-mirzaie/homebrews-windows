// A video or GIF from a chat. The file downloads to the app's cache, then plays with the system player.
using System;
using System.IO;
using MetroTelegram;
using MetroTelegram.TL;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RetroTel
{
    public sealed class VideoArgs
    {
        public long Id;
        public long AccessHash;
        public byte[] FileReference;
        public long Size;
        public bool IsGif;
        public string Name;
        public bool Disappearing;   // plays once, no saving, no screenshots, no copy kept
    }

    public sealed partial class VideoPage : Page
    {
        VideoArgs _args;
        StorageFile _file;

        public VideoPage()
        {
            InitializeComponent();
#if !WINDOWS_PHONE_APP
            // Esc goes back, Ctrl+S saves, as in the Photos app
            Keys.On(this, (key, ctrl) =>
            {
                if (key == Windows.System.VirtualKey.Escape && Frame != null && Frame.CanGoBack) { Frame.GoBack(); return true; }
                if (key == Windows.System.VirtualKey.S && ctrl && SaveButton.IsEnabled) { Save_Click(SaveButton, null); return true; }
                return false;
            });
#endif
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _args = e.Parameter as VideoArgs;
            if (_args == null) return;
            if (_args.Disappearing)
            {
                SaveButton.Visibility = Visibility.Collapsed;
                Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().IsScreenCaptureEnabled = false;
            }
            try
            {
                string name = (_args.Disappearing ? "once_" : "video_") + _args.Id + ".mp4";
                var cache = ApplicationData.Current.LocalCacheFolder;
                _file = await cache.TryGetItemAsync(name) as StorageFile;
                if (_file == null || (await _file.GetBasicPropertiesAsync()).Size == 0)
                {
                    await TgSession.EnsureConnectedAsync();
                    byte[] bytes = await new MediaService(TgSession.RpcEngine).LoadDocumentBytesAsync(
                        _args.Id, _args.AccessHash, _args.FileReference, _args.Size, (done, total) =>
                        {
                            var u = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                            {
                                if (total > 0) Progress.Value = done * 100.0 / total;
                                ProgressText.Text = TgApi.SizeText(done) + (total > 0 ? " of " + TgApi.SizeText(total) : "");
                            });
                        });
                    _file = await cache.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
                    await FileIO.WriteBytesAsync(_file, bytes);
                }
#if WINDOWS_PHONE_APP
                Player.IsLooping = _args.IsGif;
                Player.IsMuted = _args.IsGif;
                Player.AutoPlay = true;
                Player.AreTransportControlsEnabled = !_args.IsGif;
                if (_args.Disappearing) Player.MediaEnded += (s, a) => { if (Frame.CanGoBack) Frame.GoBack(); };
                Player.SetSource(await _file.OpenReadAsync(), _file.ContentType);
#else
                var player = new MediaPlayer
                {
                    Source = MediaSource.CreateFromStorageFile(_file),
                    IsLoopingEnabled = _args.IsGif,
                    IsMuted = _args.IsGif,
                    AutoPlay = true
                };
                Player.AreTransportControlsEnabled = !_args.IsGif;
                if (_args.Disappearing)
                    player.MediaEnded += (s, a) => { var u = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => { if (Frame.CanGoBack) Frame.GoBack(); }); };
                Player.SetMediaPlayer(player);
#endif
                SaveButton.IsEnabled = !_args.Disappearing;
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't load the video.", ex); }
            finally { LoadingPanel.Visibility = Visibility.Collapsed; }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
#if WINDOWS_PHONE_APP
            Player.Stop();
            Player.Source = null;
#else
            var player = Player.MediaPlayer;
            Player.SetMediaPlayer(null);
            if (player != null) { player.Pause(); player.Dispose(); }
#endif
            if (_args != null && _args.Disappearing)
            {
                Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().IsScreenCaptureEnabled = true;
                var f = _file;
                _file = null;
                if (f != null) { var u = f.DeleteAsync(StorageDeleteOption.PermanentDelete); }
            }
            base.OnNavigatedFrom(e);
        }

        async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (_file == null) return;
            string suggested = !string.IsNullOrEmpty(_args.Name) && _args.Name.Contains(".")
                ? Path.GetFileNameWithoutExtension(_args.Name)
                : "RetroTel " + DateTime.Now.ToString("yyyy-MM-dd HHmmss");
            var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.VideosLibrary, SuggestedFileName = suggested };
            picker.FileTypeChoices.Add("MP4 video", new[] { ".mp4" });
            StorageFile target = await Pickers.SaveFileAsync(picker);
            if (target == null) return;
            try { await _file.CopyAndReplaceAsync(target); }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't save the video.", ex); }
        }
    }
}
