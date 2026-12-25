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
            // keyboard shortcuts while this chat is on screen: Ctrl+F search, Esc closes search or the reply
            Loaded += (s, e) =>
            {
                Window.Current.CoreWindow.Dispatcher.AcceleratorKeyActivated += OnAccelerator;
                // with a hardware keyboard on a PC, you can type right away (phones don't pop the keyboard up)
                if (Windows.System.Profile.AnalyticsInfo.VersionInfo.DeviceFamily == "Windows.Desktop"
                    && new Windows.Devices.Input.KeyboardCapabilities().KeyboardPresent > 0
                    && ComposeBox.Visibility == Visibility.Visible)
                    ComposeBox.Focus(FocusState.Programmatic);
            };
            Unloaded += (s, e) => Window.Current.CoreWindow.Dispatcher.AcceleratorKeyActivated -= OnAccelerator;
        }

        void OnAccelerator(CoreDispatcher sender, AcceleratorKeyEventArgs e)
        {
            if (e.EventType != CoreAcceleratorKeyEventType.KeyDown || e.Handled) return;
            if (Windows.UI.Xaml.Media.VisualTreeHelper.GetOpenPopups(Window.Current).Count > 0) return;   // a menu or dialog takes the key
            if (e.VirtualKey == VirtualKey.F && IsDown(VirtualKey.Control))
            {
                e.Handled = true;
                SearchBar.Visibility = Visibility.Visible;
                SearchBox.Focus(FocusState.Programmatic);
            }
            else if (e.VirtualKey == VirtualKey.Escape)
            {
                if (SearchBar.Visibility == Visibility.Visible) { e.Handled = true; CloseSearch_Click(null, null); }
                else if (ReplyBar.Visibility == Visibility.Visible) { e.Handled = true; CancelReply_Click(this, null); }
            }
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
