// Small Windows 10 UI helpers: content dialogs (one at a time, as Windows allows), plain-words
// errors from the shared core, and images from downloaded bytes.
using System;
using System.Threading;
using System.Threading.Tasks;
using MetroTelegram.Services;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;

namespace RetroTel
{
    public static class Ui
    {
        static readonly SemaphoreSlim _dialog = new SemaphoreSlim(1);

        static async Task<bool> ShowAsync(string text, string title, string ok, string cancel)
        {
            await _dialog.WaitAsync();
            try
            {
                var d = new ContentDialog
                {
                    Title = title ?? "",
                    Content = new ScrollViewer
                    {
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        Content = new TextBlock
                        {
                            Text = text ?? "", TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
                            FontFamily = (Windows.UI.Xaml.Media.FontFamily)Application.Current.Resources["ContentControlThemeFontFamily"]
                        },
                    },
                    PrimaryButtonText = ok,
                };
                if (cancel != null) d.SecondaryButtonText = cancel;
                return await d.ShowAsync() == ContentDialogResult.Primary;
            }
            catch (Exception e)
            {
                CrashLog.Write("dialog " + title, e);
                return false;
            }
            finally { _dialog.Release(); }
        }

        public static Task AlertAsync(string text, string title = "RetroTel") { return ShowAsync(text, title, "OK", null); }

        /// <summary>Asks to go ahead: the action's own word on the left, Cancel on the right.</summary>
        public static Task<bool> ConfirmAsync(string text, string title, string action) { return ShowAsync(text, title, action, "Cancel"); }

        /// <summary>A failure in plain words, with what was being tried first.</summary>
        public static Task ErrorAsync(string what, Exception e, string title = "RetroTel")
        {
            string reason = FriendlyErrors.ToText(e);
            return AlertAsync(string.IsNullOrEmpty(what) ? reason : what + " " + reason, title);
        }

        /// <summary>A picture from downloaded bytes, or null when they aren't a picture.</summary>
        public static async Task<BitmapImage> ImageAsync(byte[] bytes, int decodeWidth = 0)
        {
            if (bytes == null || bytes.Length == 0) return null;
            try
            {
                var stream = new InMemoryRandomAccessStream();
                using (var w = new DataWriter(stream.GetOutputStreamAt(0)))
                {
                    w.WriteBytes(bytes);
                    await w.StoreAsync();
                    await w.FlushAsync();
                    w.DetachStream();
                }
                stream.Seek(0);
                var bmp = new BitmapImage();
                if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
                await bmp.SetSourceAsync(stream);
                return bmp;
            }
            catch { return null; }
        }

        /// <summary>Initials for a name: "Ada Lovelace" gives "AL".</summary>
        public static string Initials(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "?";
            var words = name.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string s = words.Length >= 2 ? words[0].Substring(0, 1) + words[1].Substring(0, 1) : words[0].Substring(0, 1);
            return s.ToUpperInvariant();
        }

        /// <summary>Copies text. Windows Phone 8.1 apps have no clipboard, so there the text opens in a
        /// box to select and copy with the phone's own copy button.</summary>
        public static void Copy(string text)
        {
#if WINDOWS_PHONE_APP
            var box = new TextBox { Text = text ?? "", TextWrapping = TextWrapping.Wrap, IsReadOnly = true };
            var unused = new ContentDialog { Title = "Copy", Content = box, PrimaryButtonText = "Done" }.ShowAsync();
            box.Loaded += (s, e) => { box.Focus(FocusState.Programmatic); box.SelectAll(); };
#else
            var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
            data.SetText(text ?? "");
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
#endif
        }

#if WINDOWS_PHONE_APP
        public const bool HasClipboard = false;
#else
        public const bool HasClipboard = true;
#endif

        /// <summary>A menu where the finger (or mouse) pressed. Windows Phone 8.1 places menus by element only.</summary>
        public static void ShowMenu(MenuFlyout menu, FrameworkElement owner, Windows.UI.Xaml.Input.RightTappedRoutedEventArgs e)
        {
#if WINDOWS_PHONE_APP
            menu.ShowAt(e.OriginalSource as FrameworkElement ?? owner);
#else
            menu.ShowAt(owner, e.GetPosition(owner));
#endif
        }

        /// <summary>The keyboard for a text box.</summary>
        public static void Scope(TextBox box, Windows.UI.Xaml.Input.InputScopeNameValue name)
        {
            var scope = new Windows.UI.Xaml.Input.InputScope();
            scope.Names.Add(new Windows.UI.Xaml.Input.InputScopeName { NameValue = name });
            box.InputScope = scope;
        }
    }
}
