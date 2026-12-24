// Inline bots: typing "@bot query" in the text box lists the bot's answers above it;
// tapping one sends it to this chat.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.Services;
using MetroTelegram.TL;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace RetroTel
{
    /// <summary>One row of the inline answers list.</summary>
    public sealed class InlineItem : INotifyPropertyChanged
    {
        public InlineResult Result { get; set; }
        public string SwitchPmParam { get; set; }   // the "open the bot" row
        public string Title { get; set; }
        public string Description { get; set; }
        public Visibility DescriptionVisibility => string.IsNullOrEmpty(Description) ? Visibility.Collapsed : Visibility.Visible;

        ImageSource _image;
        public ImageSource Image
        {
            get { return _image; }
            set { _image = value; var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("Image")); }
        }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    public sealed partial class ChatPage
    {
        static readonly Regex InlineQuery = new Regex(@"^@([A-Za-z0-9_]{4,32})\s(.*)$", RegexOptions.Singleline);
        readonly Dictionary<string, ResolvedPeer> _inlineBots = new Dictionary<string, ResolvedPeer>(StringComparer.OrdinalIgnoreCase);
        readonly DispatcherTimer _inlineTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        InlineResults _inline;
        ResolvedPeer _inlineBot;
        int _inlineGen;

        void InitInline()
        {
            _inlineTimer.Tick += async (s, e) => { _inlineTimer.Stop(); await QueryInlineAsync(); };
        }

        void OnInlineTextChanged()
        {
            if (_editing != null || !InlineQuery.IsMatch(ComposeBox.Text ?? "")) { HideInline(); return; }
            _inlineTimer.Stop();
            _inlineTimer.Start();
        }

        void HideInline()
        {
            _inlineTimer.Stop();
            _inlineGen++;
            _inline = null;
            if (InlineList.Visibility == Visibility.Visible)
            {
                InlineList.Visibility = Visibility.Collapsed;
                InlineList.ItemsSource = null;
            }
        }

        async Task QueryInlineAsync()
        {
            var m = InlineQuery.Match(ComposeBox.Text ?? "");
            if (!m.Success) { HideInline(); return; }
            string name = m.Groups[1].Value, query = m.Groups[2].Value;
            int gen = ++_inlineGen;
            try
            {
                await TgSession.EnsureConnectedAsync();
                ResolvedPeer bot;
                if (!_inlineBots.TryGetValue(name, out bot))
                {
                    try { bot = await Bots.ResolveAsync(name); } catch { bot = null; }
                    _inlineBots[name] = bot;
                }
                if (gen != _inlineGen) return;
                if (bot == null || !bot.IsBot || !bot.HasInline) { HideInline(); return; }
                var results = await Bots.GetInlineResultsAsync(bot.Id, bot.AccessHash, _chat.PeerId, _chat.AccessHash, _chat.PeerType, query, "");
                if (gen != _inlineGen) return;
                _inline = results;
                _inlineBot = bot;
                var items = new List<InlineItem>();
                if (!string.IsNullOrEmpty(results.SwitchPmText))
                    items.Add(new InlineItem { Title = results.SwitchPmText, Description = "Opens " + bot.Title, SwitchPmParam = results.SwitchPmParam ?? "" });
                foreach (var r in results.Results)
                    items.Add(new InlineItem { Result = r, Title = r.Title, Description = r.Description });
                if (items.Count == 0) { HideInline(); return; }
                InlineList.ItemsSource = items;
                InlineList.Visibility = Visibility.Visible;
                KeyboardPanel.Visibility = Visibility.Collapsed;
                await LoadInlineThumbsAsync(items, gen);
            }
            catch (Exception ex)
            {
                // a bot that doesn't answer just shows nothing; the text can still be sent as a message
                CrashLog.Write("inline", ex);
                if (gen == _inlineGen) HideInline();
            }
        }

        async Task LoadInlineThumbsAsync(List<InlineItem> items, int gen)
        {
            var media = new MediaService(TgSession.RpcEngine);
            foreach (var item in items)
            {
                if (gen != _inlineGen) return;
                var r = item.Result;
                if (r == null) continue;
                try
                {
                    Uri uri;
                    if (r.ThumbUrl != null && Uri.TryCreate(r.ThumbUrl, UriKind.Absolute, out uri) && uri.Scheme == "https")
                    {
                        item.Image = new BitmapImage(uri) { DecodePixelWidth = 96 };
                        continue;
                    }
                    var p = r.Preview;
                    if (p == null) continue;
                    byte[] bytes = null;
                    if (p.PhotoId != 0) bytes = await media.LoadPhotoBytesAsync(p.PhotoId, p.PhotoAccessHash, p.PhotoFileReference, p.PhotoThumbSize);
                    else if (p.DocumentThumb != null) bytes = await media.LoadDocumentThumbAsync(p.DocumentId, p.DocumentAccessHash, p.DocumentFileReference, p.DocumentThumb);
                    if (bytes == null) continue;
                    var image = await Ui.ImageAsync(bytes, 96);
                    if (image == null)
                    {
                        // sticker thumbnails are WebP
                        byte[] png = await Task.Run(() => WebP.ToPng(bytes));
                        if (png != null) image = await Ui.ImageAsync(png, 96);
                    }
                    if (image != null) item.Image = image;
                }
                catch { /* the row keeps its text */ }
            }
        }

        async void InlineResult_Click(object sender, ItemClickEventArgs e)
        {
            var item = e.ClickedItem as InlineItem;
            var results = _inline;
            var bot = _inlineBot;
            if (item == null || results == null || bot == null) return;
            if (item.SwitchPmParam != null)
            {
                HideInline();
                Frame.Navigate(typeof(ChatPage), new ChatArgs
                {
                    Id = bot.Id, AccessHash = bot.AccessHash, PeerType = 1, Title = bot.Title,
                    StartParam = item.SwitchPmParam.Length > 0 ? item.SwitchPmParam : null
                });
                return;
            }
            var reply = _replyTo;
            HideInline();
            string typed = ComposeBox.Text;
            ComposeBox.Text = "";
            _draftAtOpen = "";
            CancelReply_Click(null, null);
            await RunAsync("Couldn't send.", async () =>
            {
                try
                {
                    await TgSession.EnsureConnectedAsync();
                    await Bots.SendInlineResultAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, results.QueryId, item.Result.Id,
                        reply != null ? (int)reply.Id : 0);
                }
                catch
                {
                    ComposeBox.Text = typed;
                    throw;
                }
            });
        }
    }
}
