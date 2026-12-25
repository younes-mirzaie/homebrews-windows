// The sticker and GIF picker above the text box: recent and favorite stickers, saved GIFs,
// GIF search (through Telegram's @gif bot) and each installed sticker set. Tap to send.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace RetroTel
{
    public sealed class PickerItem : INotifyPropertyChanged
    {
        public MessageItemViewModel Doc { get; set; }     // a sticker or GIF this account has
        public InlineResult Result { get; set; }          // a GIF search answer
        public double Size { get; set; }
        public string Label { get; set; }
        public Visibility LabelVisibility => _image == null && !string.IsNullOrEmpty(Label) ? Visibility.Visible : Visibility.Collapsed;

        ImageSource _image;
        public ImageSource Image
        {
            get { return _image; }
            set
            {
                _image = value;
                var h = PropertyChanged;
                if (h != null) { h(this, new PropertyChangedEventArgs("Image")); h(this, new PropertyChangedEventArgs("LabelVisibility")); }
            }
        }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    public sealed partial class ChatPage
    {
        // sticker sets don't change often; keep them for the session
        static List<StickerSetItem> _stickerSets;
        static readonly Dictionary<long, List<MessageItemViewModel>> _setCache = new Dictionary<long, List<MessageItemViewModel>>();
        int _pickerGen;
        InlineResults _gifResults;
        ResolvedPeer _gifBot;

        StickersService StickerSvc { get { return new StickersService(TgSession.RpcEngine); } }

        async void PickerToggle_Click(object sender, RoutedEventArgs e)
        {
            if (PickerPanel.Visibility == Visibility.Visible) { PickerPanel.Visibility = Visibility.Collapsed; return; }
            KeyboardPanel.Visibility = Visibility.Collapsed;
            HideInline();
            PickerPanel.Visibility = Visibility.Visible;
            await BuildPickerTabsAsync();
        }

        void HidePicker()
        {
            if (PickerPanel.Visibility == Visibility.Visible) PickerPanel.Visibility = Visibility.Collapsed;
        }

        async Task BuildPickerTabsAsync()
        {
            PickerTabs.Children.Clear();
            AddTab("Emoji", () => { ShowEmoji(); return Task.FromResult(0); });
            AddTab("Recent", () => ShowDocsAsync(() => StickerSvc.GetRecentAsync(), false, "No recent stickers yet."));
            AddTab("Favorites", () => ShowDocsAsync(() => StickerSvc.GetFavoritesAsync(), false, "No favorite stickers. Add some in Telegram's official app."));
            AddTab("GIFs", () => ShowGifsAsync());
            var first = PickerTabs.Children.FirstOrDefault() as Button;
            if (first != null) SelectTab(first);
            ShowEmoji();
            Task load = Task.FromResult(0);
            try
            {
                if (_stickerSets == null)
                {
                    await TgSession.EnsureConnectedAsync();
                    _stickerSets = await StickerSvc.GetInstalledSetsAsync();
                }
            }
            catch { return; }
            foreach (var set in _stickerSets)
            {
                var s = set;
                AddTab(s.Title, () => ShowDocsAsync(async () =>
                {
                    List<MessageItemViewModel> docs;
                    if (!_setCache.TryGetValue(s.Id, out docs))
                    {
                        docs = await StickerSvc.GetSetAsync(s.Id, s.AccessHash);
                        _setCache[s.Id] = docs;
                    }
                    return docs;
                }, false, "This set is empty."));
            }
            await load;
        }

        void AddTab(string title, Func<Task> show)
        {
            var b = new Button
            {
                Content = title, Background = new SolidColorBrush(Windows.UI.Colors.Transparent), BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 0, 10, 0), Height = 44, MaxWidth = 160
            };
            b.Click += async (s, e) => { SelectTab(b); await show(); };
            PickerTabs.Children.Add(b);
        }

        void SelectTab(Button selected)
        {
            foreach (var c in PickerTabs.Children.OfType<Button>())
                c.Foreground = c == selected
                    ? (Brush)Application.Current.Resources["SystemControlForegroundAccentBrush"]
                    : (Brush)Application.Current.Resources["SystemControlForegroundBaseMediumBrush"];
        }

        // ---------------- emoji ----------------
        // The phone's own emoji keyboard is years out of date, so RetroTel has its own, drawn with
        // the bundled emoji font: recently used first, then Unicode's categories in their order.

        static List<Tuple<string, List<string>>> _emoji;
        const string RecentEmojiKey = "recentEmoji";

        static List<Tuple<string, List<string>>> EmojiData()
        {
            if (_emoji != null) return _emoji;
            _emoji = new List<Tuple<string, List<string>>>();
            try
            {
                string path = System.IO.Path.Combine(Windows.ApplicationModel.Package.Current.InstalledLocation.Path, "Assets", "emoji.txt");
                foreach (var line in System.IO.File.ReadAllLines(path))
                {
                    int tab = line.IndexOf('\t');
                    if (tab <= 0) continue;
                    _emoji.Add(Tuple.Create(line.Substring(0, tab), line.Substring(tab + 1).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList()));
                }
            }
            catch { }
            return _emoji;
        }

        static List<string> RecentEmoji()
        {
            var v = Windows.Storage.ApplicationData.Current.LocalSettings.Values[RecentEmojiKey] as string;
            return string.IsNullOrEmpty(v) ? new List<string>() : v.Split(' ').Where(x => x.Length > 0).ToList();
        }

        void ShowEmoji()
        {
            ++_pickerGen;
            GifSearch.Visibility = Visibility.Collapsed;
            PickerGrid.Visibility = Visibility.Collapsed;
            PickerEmpty.Visibility = Visibility.Collapsed;
            EmojiGrid.Visibility = Visibility.Visible;
            EmojiCategories.Visibility = Visibility.Visible;
            if (EmojiCategoryButtons.Children.Count == 0)
            {
                var icons = new Dictionary<string, string> {
                    { "Recent", "\U0001F552" }, { "Smileys", "\U0001F600" }, { "People", "\U0001F44B" }, { "Nature", "\U0001F43B" },
                    { "Food", "\U0001F354" }, { "Travel", "\U0001F697" }, { "Activities", "\u26BD" }, { "Objects", "\U0001F4A1" },
                    { "Symbols", "\u2764\uFE0F" }, { "Flags", "\U0001F3F3\uFE0F" } };
                foreach (var name in new[] { "Recent" }.Concat(EmojiData().Select(c => c.Item1)))
                {
                    string n = name, icon;
                    if (!icons.TryGetValue(n, out icon)) icon = n.Substring(0, 1);
                    var b = new Button
                    {
                        Content = icon, FontSize = 20, Width = 44, Height = 40, Padding = new Thickness(0),
                        Background = new SolidColorBrush(Windows.UI.Colors.Transparent), BorderThickness = new Thickness(0),
                        FontFamily = new FontFamily("ms-appx:///Assets/Fonts/RetroTelEmoji.ttf#RetroTel Emoji, Segoe UI Emoji"),
                    };
                    ToolTipService.SetToolTip(b, n);
                    Windows.UI.Xaml.Automation.AutomationProperties.SetName(b, n);
                    b.Click += (s, e) => ShowEmojiCategory(n);
                    EmojiCategoryButtons.Children.Add(b);
                }
            }
            ShowEmojiCategory(RecentEmoji().Count > 0 ? "Recent" : "Smileys");
        }

        void ShowEmojiCategory(string name)
        {
            var list = name == "Recent" ? RecentEmoji() : EmojiData().Where(c => c.Item1 == name).Select(c => c.Item2).FirstOrDefault() ?? new List<string>();
            EmojiGrid.ItemsSource = list;
            PickerEmpty.Text = "Emoji you use show here.";
            PickerEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var b in EmojiCategoryButtons.Children.OfType<Button>())
                b.Opacity = (string)ToolTipService.GetToolTip(b) == name ? 1.0 : 0.5;
        }

        void Emoji_Click(object sender, ItemClickEventArgs e)
        {
            var emoji = e.ClickedItem as string;
            if (string.IsNullOrEmpty(emoji)) return;
            // type it where the cursor is
            string text = ComposeBox.Text ?? "";
            int at = Math.Min(Math.Max(0, ComposeBox.SelectionStart), text.Length);
            int len = Math.Min(ComposeBox.SelectionLength, text.Length - at);
            ComposeBox.Text = text.Substring(0, at) + emoji + text.Substring(at + len);
            ComposeBox.SelectionStart = at + emoji.Length;
            var recent = RecentEmoji();
            recent.Remove(emoji);
            recent.Insert(0, emoji);
            Windows.Storage.ApplicationData.Current.LocalSettings.Values[RecentEmojiKey] = string.Join(" ", recent.Take(32));
        }

        void HideEmoji()
        {
            EmojiGrid.Visibility = Visibility.Collapsed;
            EmojiCategories.Visibility = Visibility.Collapsed;
            PickerGrid.Visibility = Visibility.Visible;
        }

        async Task ShowDocsAsync(Func<Task<List<MessageItemViewModel>>> load, bool gifs, string empty)
        {
            HideEmoji();
            int gen = ++_pickerGen;
            GifSearch.Visibility = gifs ? Visibility.Visible : Visibility.Collapsed;
            PickerGrid.ItemsSource = null;
            PickerEmpty.Visibility = Visibility.Collapsed;
            List<MessageItemViewModel> docs;
            try
            {
                await TgSession.EnsureConnectedAsync();
                docs = await load();
            }
            catch (Exception ex)
            {
                if (gen != _pickerGen) return;
                PickerEmpty.Text = "Couldn't load. " + MetroTelegram.Services.FriendlyErrors.ToText(ex);
                PickerEmpty.Visibility = Visibility.Visible;
                return;
            }
            if (gen != _pickerGen) return;
            var items = docs.Select(d => new PickerItem { Doc = d, Size = gifs ? 104 : 72, Label = gifs ? "GIF" : "Sticker" }).ToList();
            ShowItems(items, empty, gen);
        }

        void ShowItems(List<PickerItem> items, string empty, int gen)
        {
            PickerGrid.ItemsSource = items;
            PickerEmpty.Text = empty;
            PickerEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            var thumbs = LoadPickerThumbsAsync(items, gen);
        }

        async Task ShowGifsAsync()
        {
            await ShowDocsAsync(() => StickerSvc.GetSavedGifsAsync(), true, "No saved GIFs. Search for one above.");
        }

        #if WINDOWS_PHONE_APP
        // Windows Phone 8.1 search boxes are text boxes: Enter submits.
        void GifSearch_QuerySubmitted(object sender, Windows.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            var u = GifSearch_QuerySubmittedAsync(((TextBox)sender).Text);
        }
#else
        void GifSearch_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            var u = GifSearch_QuerySubmittedAsync(args.QueryText);
        }
#endif

        async System.Threading.Tasks.Task GifSearch_QuerySubmittedAsync(string text)
        {
            string query = (text ?? "").Trim();
            if (query.Length == 0) { await ShowGifsAsync(); return; }
            HideEmoji();
            int gen = ++_pickerGen;
            PickerGrid.ItemsSource = null;
            PickerEmpty.Visibility = Visibility.Collapsed;
            try
            {
                await TgSession.EnsureConnectedAsync();
                if (_gifBot == null) _gifBot = await Bots.ResolveAsync("gif");
                if (_gifBot == null) throw new InvalidOperationException("GIF search isn't available.");
                var results = await Bots.GetInlineResultsAsync(_gifBot.Id, _gifBot.AccessHash, _chat.PeerId, _chat.AccessHash, _chat.PeerType, query, "");
                if (gen != _pickerGen) return;
                _gifResults = results;
                var items = results.Results.Select(r => new PickerItem { Result = r, Doc = r.Preview, Size = 104, Label = "GIF" }).ToList();
                ShowItems(items, "No GIFs found.", gen);
            }
            catch (Exception ex)
            {
                if (gen != _pickerGen) return;
                PickerEmpty.Text = "Couldn't search. " + MetroTelegram.Services.FriendlyErrors.ToText(ex);
                PickerEmpty.Visibility = Visibility.Visible;
            }
        }

        async Task LoadPickerThumbsAsync(List<PickerItem> items, int gen)
        {
            var media = new MediaService(TgSession.RpcEngine);
            foreach (var item in items)
            {
                if (gen != _pickerGen) return;
                var d = item.Doc;
                try
                {
                    Uri uri;
                    if (d == null && item.Result != null && item.Result.ThumbUrl != null &&
                        Uri.TryCreate(item.Result.ThumbUrl, UriKind.Absolute, out uri) && uri.Scheme == "https")
                    {
                        item.Image = new Windows.UI.Xaml.Media.Imaging.BitmapImage(uri) { DecodePixelWidth = 160 };
                        continue;
                    }
                    if (d == null) continue;
                    byte[] bytes = null;
                    if (d.DocumentThumb != null) bytes = await media.LoadDocumentThumbAsync(d.DocumentId, d.DocumentAccessHash, d.DocumentFileReference, d.DocumentThumb);
                    else if (d.IsSticker && d.DocumentMime == "image/webp") bytes = await media.LoadStickerAsync(d.DocumentId, d.DocumentAccessHash, d.DocumentFileReference);
                    if (bytes == null) continue;
                    var image = await Ui.ImageAsync(bytes, 160);
                    if (image == null)
                    {
                        byte[] png = await Task.Run(() => WebP.ToPng(bytes));
                        if (png != null) image = await Ui.ImageAsync(png, 160);
                    }
                    if (image != null && gen == _pickerGen) item.Image = image;
                }
                catch { /* the cell keeps its label */ }
            }
        }

        async void PickerItem_Click(object sender, ItemClickEventArgs e)
        {
            var item = e.ClickedItem as PickerItem;
            if (item == null) return;
            var reply = _replyTo;
            int replyId = reply != null ? (int)reply.Id : 0;
            CancelReply_Click(null, null);
            await RunAsync("Couldn't send.", async () =>
            {
                if (item.Result != null && _gifResults != null)
                    await Bots.SendInlineResultAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, _gifResults.QueryId, item.Result.Id, replyId);
                else if (item.Doc != null)
                    await StickerSvc.SendDocumentAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, item.Doc, replyId);
            });
        }
    }
}
