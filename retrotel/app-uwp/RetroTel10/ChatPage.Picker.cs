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
            AddTab("Recent", () => ShowDocsAsync(() => StickerSvc.GetRecentAsync(), false, "No recent stickers yet."));
            AddTab("Favorites", () => ShowDocsAsync(() => StickerSvc.GetFavoritesAsync(), false, "No favorite stickers. Add some in Telegram's official app."));
            AddTab("GIFs", () => ShowGifsAsync());
            var first = PickerTabs.Children.FirstOrDefault() as Button;
            if (first != null) SelectTab(first);
            var load = ShowDocsAsync(() => StickerSvc.GetRecentAsync(), false, "No recent stickers yet.");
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

        async Task ShowDocsAsync(Func<Task<List<MessageItemViewModel>>> load, bool gifs, string empty)
        {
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

        async void GifSearch_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            string query = (args.QueryText ?? "").Trim();
            if (query.Length == 0) { await ShowGifsAsync(); return; }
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
