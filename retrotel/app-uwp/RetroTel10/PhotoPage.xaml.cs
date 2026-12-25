// A photo at full size. The chat's small copy shows at once while the large one downloads.
using System;
using System.Runtime.InteropServices.WindowsRuntime;
using MetroTelegram;
using MetroTelegram.TL;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace RetroTel
{
    public sealed class PhotoArgs
    {
        public long PhotoId;
        public long AccessHash;
        public byte[] FileReference;
        public string Size;
        public BitmapImage Preview;
        public string Title;
        public bool Disappearing;   // no saving, no screenshots
        public int Seconds;         // closes by itself after this long (0: when you leave)
    }

    public sealed partial class PhotoPage : Page
    {
        byte[] _bytes;
        PhotoArgs _args;

        public PhotoPage()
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
            _args = e.Parameter as PhotoArgs;
            if (_args == null) return;
            if (_args.Preview != null) Picture.Source = _args.Preview;
            if (_args.Disappearing)
            {
                SaveButton.Visibility = Visibility.Collapsed;
                Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().IsScreenCaptureEnabled = false;
            }
            try
            {
                await TgSession.EnsureConnectedAsync();
                _bytes = await new MediaService(TgSession.RpcEngine).LoadPhotoBytesAsync(_args.PhotoId, _args.AccessHash, _args.FileReference, _args.Size);
                var bmp = await Ui.ImageAsync(_bytes);
                if (bmp != null) { Picture.Source = bmp; SaveButton.IsEnabled = !_args.Disappearing; }
                if (_args.Disappearing) { _bytes = null; StartCountdown(); }
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't load the photo.", ex); }
            finally { Busy.Visibility = Visibility.Collapsed; }
        }

        DispatcherTimer _timer;
        int _left;

        void StartCountdown()
        {
            if (_args.Seconds <= 0) { Countdown.Text = "Opens once"; Countdown.Visibility = Visibility.Visible; return; }
            _left = _args.Seconds;
            Countdown.Text = _left.ToString();
            Countdown.Visibility = Visibility.Visible;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (s, e) =>
            {
                _left--;
                Countdown.Text = _left.ToString();
                if (_left > 0) return;
                _timer.Stop();
                if (Frame.CanGoBack) Frame.GoBack();
            };
            _timer.Start();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            _timer?.Stop();
            Picture.Source = null;
            Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().IsScreenCaptureEnabled = true;
            base.OnNavigatedFrom(e);
        }

        // double-tap zooms in on that spot, and back out again
        void Picture_DoubleTapped(object sender, Windows.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
        {
            if (Zoom.ZoomFactor > 1.05f) { Zoom.ChangeView(0, 0, 1); return; }
            var p = e.GetPosition(Picture);
            const float to = 2.5f;
            Zoom.ChangeView(p.X * to - Zoom.ViewportWidth / 2, p.Y * to - Zoom.ViewportHeight / 2, to);
        }

        async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (_bytes == null) return;
            var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary, SuggestedFileName = "RetroTel " + DateTime.Now.ToString("yyyy-MM-dd HHmmss") };
            picker.FileTypeChoices.Add("JPEG picture", new[] { ".jpg" });
            StorageFile file = await Pickers.SaveFileAsync(picker);
            if (file == null) return;
            try { await FileIO.WriteBufferAsync(file, _bytes.AsBuffer()); }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't save the photo.", ex); }
        }
    }
}
