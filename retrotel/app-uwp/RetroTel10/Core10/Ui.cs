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

        /// <summary>The first element of a type inside another one's template (a list's ScrollViewer).</summary>
        public static T FindChild<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null) return null;
            int n = Windows.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var c = Windows.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
                var hit = c as T ?? FindChild<T>(c);
                if (hit != null) return hit;
            }
            return null;
        }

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

#if WINDOWS_PHONE_APP
        // Segoe MDL2 Assets isn't on Windows Phone 8.1: the same icons in Segoe UI Symbol
        static readonly System.Collections.Generic.Dictionary<char, char> Mdl2ToSymbol = new System.Collections.Generic.Dictionary<char, char>
        {
            { '\uE707', '\uE139' },
            { '\uE70F', '\uE104' },
            { '\uE710', '\uE109' },
            { '\uE711', '\uE10A' },
            { '\uE712', '\uE10C' },
            { '\uE713', '\uE115' },
            { '\uE714', '\uE116' },
            { '\uE716', '\uE125' },
            { '\uE717', '\uE13A' },
            { '\uE718', '\uE141' },
            { '\uE71A', '\uE15B' },
            { '\uE720', '\uE1D6' },
            { '\uE721', '\uE11A' },
            { '\uE722', '\uE114' },
            { '\uE723', '\uE16C' },
            { '\uE724', '\uE122' },
            { '\uE72A', '\uE111' },
            { '\uE72C', '\uE149' },
            { '\uE72E', '\uE1F6' },
            { '\uE734', '\uE1CE' },
            { '\uE735', '\uE1CF' },
            { '\uE748', '\uE1A6' },
            { '\uE74B', '\uE118' },
            { '\uE74D', '\uE107' },
            { '\uE74E', '\uE105' },
            { '\uE74F', '\uE198' },
            { '\uE765', '\uE144' },
            { '\uE767', '\uE15D' },
            { '\uE768', '\uE102' },
            { '\uE769', '\uE103' },
            { '\uE76E', '\uE11D' },
            { '\uE774', '\uE12B' },
            { '\uE77B', '\uE13D' },
            { '\uE787', '\uE163' },
            { '\uE7B8', '\uE19C' },
            { '\uE7E8', '\uE11F' },
            { '\uE821', '\uE14D' },
            { '\uE823', '\uE121' },
            { '\uE8A5', '\uE130' },
            { '\uE8A7', '\uE17C' },
            { '\uE8B7', '\uE188' },
            { '\uE8C8', '\uE16F' },
            { '\uE8FA', '\uE1E2' },
            { '\uE8FB', '\uE10B' },
            { '\uE943', '\uE1A5' },
            { '\uE97A', '\uE13C' },
            { '\uEB51', '\uE19F' }
        };
#endif

        /// <summary>An MDL2 icon for this system's icon font.</summary>
        public static string Glyph(string mdl2)
        {
#if WINDOWS_PHONE_APP
            char c;
            if (!string.IsNullOrEmpty(mdl2) && mdl2.Length == 1 && Mdl2ToSymbol.TryGetValue(mdl2[0], out c)) return c.ToString();
#endif
            return mdl2;
        }

        /// <summary>A new file for a download: Downloads on Windows 10; on 8.1 (no Downloads folder for apps) RetroTel's own.</summary>
        public static async System.Threading.Tasks.Task<Windows.Storage.StorageFile> CreateDownloadAsync(string name)
        {
#if WINDOWS_PHONE_APP
            var folder = await Windows.Storage.ApplicationData.Current.LocalFolder.CreateFolderAsync("Downloads", Windows.Storage.CreationCollisionOption.OpenIfExists);
            return await folder.CreateFileAsync(name, Windows.Storage.CreationCollisionOption.GenerateUniqueName);
#else
            return await Windows.Storage.DownloadsFolder.CreateFileAsync(name, Windows.Storage.CreationCollisionOption.GenerateUniqueName);
#endif
        }

        /// <summary>A menu for press and hold (and right-click on Windows 10).</summary>
        public static void SetContextMenu(FrameworkElement element, MenuFlyout menu)
        {
#if WINDOWS_PHONE_APP
            element.Holding += (s, e) =>
            {
                if (e.HoldingState != Windows.UI.Input.HoldingState.Started) return;
                e.Handled = true;
                menu.ShowAt(element);
            };
#else
            element.ContextFlyout = menu;
#endif
        }

        /// <summary>A plain list row with room around it. Windows Phone 8.1 panels have no padding.</summary>
        public static StackPanel PaddedPanel(Thickness padding)
        {
#if WINDOWS_PHONE_APP
            return new StackPanel { Margin = padding };
#else
            return new StackPanel { Padding = padding };
#endif
        }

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
