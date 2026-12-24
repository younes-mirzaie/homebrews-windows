// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using RawPhotos.Core;
using Windows.Devices.Enumeration;
using Windows.Graphics.Display;
using Windows.Graphics.Imaging;
using Windows.Media;
using Windows.Media.Capture;
using Windows.Media.Devices;
using Windows.Media.MediaProperties;
using Windows.System.Display;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RawPhotos
{
    /// <summary>Links the computer whose QR code the camera sees.</summary>
    public sealed partial class ScanPage : Page
    {
        const string Hint = "Point the camera at the code in Raw Photos Sync on your computer.";
        readonly DisplayRequest _screen = new DisplayRequest();
        bool _here;
        Task _camera = Task.CompletedTask;   // the one use of the camera at a time

        public ScanPage() { InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            DisplayInformation.AutoRotationPreferences = DisplayOrientations.Portrait;   // turning would restart the picture
            Window.Current.VisibilityChanged += Visible_Changed;
            Start();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            Window.Current.VisibilityChanged -= Visible_Changed;
            DisplayInformation.AutoRotationPreferences = DisplayOrientations.None;
            _here = false;
        }

        // another app may want the camera while this one is out of sight
        void Visible_Changed(object sender, VisibilityChangedEventArgs e) { if (e.Visible) Start(); else _here = false; }

        async void Start()
        {
            _here = true;
            await _camera;
            if (!_here) return;
            _camera = ScanAsync();
        }

        async Task ScanAsync()
        {
            Note.Text = Hint;
            Allow.Visibility = Visibility.Collapsed;
            MediaCapture camera = null;
            bool playing = false, linked = false;
            _screen.RequestActive();
            try
            {
                var all = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
                var back = all.FirstOrDefault(d => d.EnclosureLocation?.Panel == Windows.Devices.Enumeration.Panel.Back) ?? all.FirstOrDefault();
                if (back == null) { Note.Text = "This device has no camera. Type the phone's code on the computer instead."; return; }
                camera = new MediaCapture();
                await camera.InitializeAsync(new MediaCaptureInitializationSettings
                {
                    VideoDeviceId = back.Id,
                    StreamingCaptureMode = StreamingCaptureMode.Video,
                    PhotoCaptureSource = PhotoCaptureSource.VideoPreview
                });
                var size = await UseModestSizeAsync(camera.VideoDeviceController);
                if (back.EnclosureLocation != null) camera.SetPreviewRotation(Turn(back.EnclosureLocation.RotationAngleInDegreesClockwise));
                Preview.Source = camera;
                await camera.StartPreviewAsync();
                playing = true;
                await FocusAsync(camera.VideoDeviceController.FocusControl);
                linked = await LookAsync(camera, (int)size.Width, (int)size.Height);
            }
            catch (UnauthorizedAccessException)
            {
                Note.Text = "Raw Photos isn't allowed to use the camera. Allow it in Settings, then come back.";
                Allow.Visibility = Visibility.Visible;
            }
            catch (Exception)
            {
                Note.Text = "The camera couldn't start. Close other apps that use it, then try again.";
            }
            finally
            {
                if (playing) try { await camera.StopPreviewAsync(); } catch (Exception) { }   // the camera went away by itself
                Preview.Source = null;
                camera?.Dispose();
                _screen.RequestRelease();
            }
            if (linked && _here && Frame.CanGoBack) Frame.GoBack();
        }

        async Task<bool> LookAsync(MediaCapture camera, int width, int height)
        {
            string wrong = null;
            while (_here)
            {
                byte[] pixels;
                int w, h;
                using (var frame = new VideoFrame(BitmapPixelFormat.Bgra8, width, height))
                {
                    await camera.GetPreviewFrameAsync(frame);
                    w = frame.SoftwareBitmap.PixelWidth;
                    h = frame.SoftwareBitmap.PixelHeight;
                    pixels = new byte[w * h * 4];
                    frame.SoftwareBitmap.CopyToBuffer(pixels.AsBuffer());
                }
                string text = await Task.Run(() => QrReader.Read(pixels, w, h));
                if (text != null && text != wrong)
                {
                    if (App.Web.Pairing.Link(text)) return true;
                    wrong = text;
                    Note.Text = "That code isn't from Raw Photos Sync. " + Hint;
                }
                await Task.Delay(100);
            }
            return false;
        }

        /// <summary>About 720 lines: enough for the code, and quick to search.</summary>
        static async Task<VideoEncodingProperties> UseModestSizeAsync(VideoDeviceController c)
        {
            var best = c.GetAvailableMediaStreamProperties(MediaStreamType.VideoPreview).OfType<VideoEncodingProperties>()
                .Where(p => p.Height >= 480).OrderBy(p => Math.Abs((int)p.Height - 720)).FirstOrDefault();
            if (best != null) await c.SetMediaStreamPropertiesAsync(MediaStreamType.VideoPreview, best);
            return (VideoEncodingProperties)c.GetMediaStreamProperties(MediaStreamType.VideoPreview);
        }

        static async Task FocusAsync(FocusControl f)
        {
            if (!f.Supported) return;
            try
            {
                if (f.SupportedFocusModes.Contains(FocusMode.Continuous))
                    f.Configure(new FocusSettings { Mode = FocusMode.Continuous, AutoFocusRange = AutoFocusRange.FullRange });
                await f.FocusAsync();
            }
            catch (Exception) { }   // it may still be sharp enough
        }

        static VideoRotation Turn(uint clockwise)
        {
            return clockwise == 90 ? VideoRotation.Clockwise90Degrees : clockwise == 180 ? VideoRotation.Clockwise180Degrees
                 : clockwise == 270 ? VideoRotation.Clockwise270Degrees : VideoRotation.None;
        }
    }
}
