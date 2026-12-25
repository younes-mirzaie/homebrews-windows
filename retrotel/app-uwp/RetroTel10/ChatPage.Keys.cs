#if !WINDOWS_PHONE_APP
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation.Metadata;
using Windows.Storage;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace RetroTel
{
    // keyboard and clipboard in the compose box
    public sealed partial class ChatPage
    {
        void InitKeys()
        {
            // Enter sends, Shift+Enter starts a new line. Only where the key can be seen before the box
            // takes it (1803 and later, so PCs); phones keep Enter as a new line, as their keyboard expects.
            if (ApiInformation.IsEventPresent("Windows.UI.Xaml.UIElement", "PreviewKeyDown"))
                ComposeBox.PreviewKeyDown += ComposeBox_PreviewKeyDown;
            ComposeBox.Paste += ComposeBox_Paste;
        }

        static bool IsDown(VirtualKey key) =>
            (Window.Current.CoreWindow.GetKeyState(key) & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;

        async void ComposeBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter) return;
            if (IsDown(VirtualKey.Shift) || IsDown(VirtualKey.Control) || IsDown(VirtualKey.Menu)) return;
            e.Handled = true;
            if (string.IsNullOrWhiteSpace(ComposeBox.Text) || _busy) return;
            await SendTextAsync(false, 0);
        }

        // Ctrl+V with a picture (a screenshot, or image files copied in File Explorer): send it with a caption step
        async void ComposeBox_Paste(object sender, TextControlPasteEventArgs e)
        {
            DataPackageView clip;
            try { clip = Clipboard.GetContent(); }
            catch { return; }
            if (clip.Contains(StandardDataFormats.Text)) return; // text pastes as usual
            bool bitmap = clip.Contains(StandardDataFormats.Bitmap);
            bool files = clip.Contains(StandardDataFormats.StorageItems);
            if (!bitmap && !files) return;
            e.Handled = true;
            if (_busy) return;
            try
            {
                var pictures = new List<StorageFile>();
                if (files)
                {
                    foreach (var item in await clip.GetStorageItemsAsync())
                    {
                        var f = item as StorageFile;
                        if (f == null) continue;
                        string ext = (f.FileType ?? "").ToLowerInvariant();
                        if (ext == ".jpg" || ext == ".jpeg" || ext == ".png" || ext == ".bmp" || ext == ".gif") pictures.Add(f);
                    }
                }
                else
                {
                    var stream = await clip.GetBitmapAsync();
                    var file = await ApplicationData.Current.TemporaryFolder.CreateFileAsync("pasted.png", CreationCollisionOption.GenerateUniqueName);
                    using (var src = await stream.OpenReadAsync())
                    using (var dst = await file.OpenAsync(FileAccessMode.ReadWrite))
                        await Windows.Storage.Streams.RandomAccessStream.CopyAsync(src, dst);
                    pictures.Add(file);
                }
                if (pictures.Count == 0) return;
                if (pictures.Count > 1) await SendAlbumAsync(pictures.Take(10).ToList());
                else await SendPhotoFileAsync(pictures[0]);
            }
            catch (Exception ex)
            {
                await Ui.ErrorAsync("Couldn't paste the picture.", ex, "Not pasted");
            }
        }
    }
}
#endif
