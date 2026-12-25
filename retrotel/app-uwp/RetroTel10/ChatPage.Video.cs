// Recording or picking a video to send, and round video messages (square, up to a minute).
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Effects;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Controls;

namespace RetroTel
{
    public sealed partial class ChatPage
    {
        const int RoundSize = 384;

        void AddVideoAttachments(MenuFlyout menu)
        {
#if WINDOWS_PHONE_APP
            // Windows Phone 8.1 apps can't record video through the system camera, so only picking is offered
            Add(menu, "Video", () => { var u = PickVideoAsync(); });
#else
            var sub = new MenuFlyoutSubItem { Text = "Video" };
            var record = new MenuFlyoutItem { Text = "Record a video" };
            record.Click += (s, a) => { var u = RecordVideoAsync(false); };
            var pick = new MenuFlyoutItem { Text = "Choose a video" };
            pick.Click += (s, a) => { var u = PickVideoAsync(); };
            sub.Items.Add(record);
            sub.Items.Add(pick);
            menu.Items.Add(sub);
            Add(menu, "Video message", () => { var u = RecordVideoAsync(true); });
#endif
        }

#if !WINDOWS_PHONE_APP
        async Task RecordVideoAsync(bool round)
        {
            StorageFile file;
            try
            {
                var ui = new CameraCaptureUI();
                ui.VideoSettings.Format = CameraCaptureUIVideoFormat.Mp4;
                ui.VideoSettings.MaxResolution = round ? CameraCaptureUIMaxVideoResolution.StandardDefinition : CameraCaptureUIMaxVideoResolution.HighDefinition;
                if (round) ui.VideoSettings.MaxDurationInSeconds = 60;
                file = await ui.CaptureFileAsync(CameraCaptureUIMode.Video);
            }
            catch (Exception)
            {
                await Ui.AlertAsync("RetroTel couldn't open the camera. Check that it can use the camera in Settings, Privacy, Camera.", "No camera");
                return;
            }
            if (file == null) return;
            await SendVideoFileAsync(file, round);
        }
#endif

        async Task PickVideoAsync()
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.VideosLibrary };
            foreach (var t in new[] { ".mp4", ".mov", ".m4v", ".3gp", ".wmv", ".avi" }) picker.FileTypeFilter.Add(t);
            var file = await Pickers.PickFileAsync(picker);
            if (file != null) await SendVideoFileAsync(file, false);
        }

        async Task SendVideoFileAsync(StorageFile file, bool round)
        {
            string caption = round ? "" : await AskCaptionAsync(new List<StorageFile> { file });
            if (caption == null) return;
            MessageItemViewModel local = null;
            try
            {
                SetBusy(true);
                if (round || !file.FileType.Equals(".mp4", StringComparison.OrdinalIgnoreCase)) file = await ConvertAsync(file, round);
                var props = await file.GetBasicPropertiesAsync();
                if (props.Size > 100UL * 1024 * 1024)
                {
                    await Ui.AlertAsync("RetroTel can send videos up to 100 MB for now.", "Video too big");
                    return;
                }
                var vp = await file.Properties.GetVideoPropertiesAsync();
                int w = (int)vp.Width, h = (int)vp.Height;
                if (vp.Orientation == VideoOrientation.Rotate90 || vp.Orientation == VideoOrientation.Rotate270) { int t = w; w = h; h = t; }
                if (round) w = h = RoundSize;
                double seconds = Math.Max(1, vp.Duration.TotalSeconds);
                byte[] bytes = await ReadAllAsync(file);
                byte[] thumb = await ThumbAsync(file);

                if (!round) ComposeBox.Text = "";
                local = new MessageItemViewModel
                {
                    Id = 0, Text = caption, Date = DateTime.Now, IsOutgoing = true, DeliveryStatus = 0,
                    DocumentId = 1, DocumentName = round ? "Video message" : file.Name, DocumentSize = bytes.Length,
                };
                _chat.Messages.Add(local);
                ScrollToEnd();
                await TgSession.EnsureConnectedAsync();
                var upload = new MediaUploadService(TgSession.RpcEngine);
                var input = await upload.UploadFileAsync(bytes, round ? "round.mp4" : Path.ChangeExtension(file.Name, ".mp4"));
                var thumbInput = thumb != null ? await upload.UploadFileAsync(thumb, "thumb.jpg") : null;
                await upload.SendVideoAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, input, thumbInput, w, h, seconds, round, file.Name, caption);
                local.DeliveryStatus = 1;
            }
            catch (Exception ex)
            {
                if (local != null) _chat.Messages.Remove(local);
                if (!round) ComposeBox.Text = caption;
                TgSession.Disconnect();
                await Ui.ErrorAsync(round ? "Couldn't send the video message." : "Couldn't send the video.", ex, "Not sent");
            }
            finally { SetBusy(false); }
        }

        /// <summary>Re-encodes to H.264 MP4; for a round message, crops the middle square and scales it to 384 px.</summary>
        static async Task<StorageFile> ConvertAsync(StorageFile source, bool round)
        {
            var output = await ApplicationData.Current.TemporaryFolder.CreateFileAsync(round ? "round.mp4" : "video.mp4", CreationCollisionOption.GenerateUniqueName);
            var profile = MediaEncodingProfile.CreateMp4(round ? VideoEncodingQuality.Vga : VideoEncodingQuality.HD720p);
            var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
#if !WINDOWS_PHONE_APP
            if (round)
            {
                var vp = await source.Properties.GetVideoPropertiesAsync();
                uint side = Math.Min(vp.Width, vp.Height);
                profile.Video.Width = profile.Video.Height = RoundSize;
                profile.Video.Bitrate = 1000000;
                var crop = new VideoTransformEffectDefinition
                {
                    CropRectangle = new Rect((vp.Width - side) / 2.0, (vp.Height - side) / 2.0, side, side),
                    OutputSize = new Size(RoundSize, RoundSize),
                    // phones store portrait video sideways with a rotation flag that re-encoding drops
                    Rotation = vp.Orientation == VideoOrientation.Rotate90 ? MediaRotation.Clockwise90Degrees
                        : vp.Orientation == VideoOrientation.Rotate180 ? MediaRotation.Clockwise180Degrees
                        : vp.Orientation == VideoOrientation.Rotate270 ? MediaRotation.Clockwise270Degrees : MediaRotation.None,
                };
                transcoder.AddVideoEffect(crop.ActivatableClassId, true, crop.Properties);
            }
            else
#endif
            {
                // keep the source size instead of stretching to 720p
                var vp = await source.Properties.GetVideoPropertiesAsync();
                if (vp.Width > 0 && vp.Height > 0 && vp.Width <= 1280 && vp.Height <= 1280)
                {
                    profile.Video.Width = vp.Width & ~1u;
                    profile.Video.Height = vp.Height & ~1u;
                }
            }
            var prepared = await transcoder.PrepareFileTranscodeAsync(source, output, profile);
            if (!prepared.CanTranscode) throw new InvalidOperationException("This video can't be converted to a format Telegram plays.");
            await prepared.TranscodeAsync();
            return output;
        }

        static async Task<byte[]> ReadAllAsync(StorageFile file)
        {
            using (var stream = await file.OpenStreamForReadAsync())
            using (var ms = new MemoryStream())
            {
                await stream.CopyToAsync(ms);
                return ms.ToArray();
            }
        }

        /// <summary>A JPEG preview up to 320 px for the message, or null if Windows can't make one.</summary>
        static async Task<byte[]> ThumbAsync(StorageFile file)
        {
            try
            {
                using (var thumb = await file.GetThumbnailAsync(ThumbnailMode.VideosView, 320))
                {
                    if (thumb == null) return null;
                    var decoder = await BitmapDecoder.CreateAsync(thumb);
                    double scale = Math.Min(1.0, 320.0 / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
                    using (var outStream = new InMemoryRandomAccessStream())
                    {
                        var encoder = await BitmapEncoder.CreateForTranscodingAsync(outStream, decoder);
                        encoder.BitmapTransform.ScaledWidth = (uint)Math.Max(1, decoder.PixelWidth * scale);
                        encoder.BitmapTransform.ScaledHeight = (uint)Math.Max(1, decoder.PixelHeight * scale);
                        await encoder.FlushAsync();
                        var bytes = new byte[outStream.Size];
                        outStream.Seek(0);
                        await outStream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
                        return bytes;
                    }
                }
            }
            catch (Exception) { return null; }
        }
    }
}
