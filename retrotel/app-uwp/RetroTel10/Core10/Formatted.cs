// Shows a message's text with Telegram's formatting (bold, italic, code, links, mentions...)
// as TextBlock inlines. Bind Formatted.Message to the MessageItemViewModel.
using System;
using System.Collections.Generic;
using System.Linq;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;
using Windows.System;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Documents;
using Windows.UI.Xaml.Media;

namespace RetroTel
{
    public static class Formatted
    {
        /// <summary>Set by the open chat: a tapped /command in a message is sent there.</summary>
        public static Action<string> CommandTapped;

        public static readonly DependencyProperty MessageProperty = DependencyProperty.RegisterAttached(
            "Message", typeof(MessageItemViewModel), typeof(Formatted), new PropertyMetadata(null, (d, e) => Refresh(d as TextBlock)));

        public static MessageItemViewModel GetMessage(DependencyObject d) { return (MessageItemViewModel)d.GetValue(MessageProperty); }
        public static void SetMessage(DependencyObject d, MessageItemViewModel v) { d.SetValue(MessageProperty, v); }

        // the handler watching the current message, so a recycled row stops listening to the old one
        static readonly DependencyProperty HandlerProperty = DependencyProperty.RegisterAttached(
            "Handler", typeof(object), typeof(Formatted), new PropertyMetadata(null));

        static void Refresh(TextBlock tb)
        {
            if (tb == null) return;
            var old = tb.GetValue(HandlerProperty) as Tuple<MessageItemViewModel, System.ComponentModel.PropertyChangedEventHandler>;
            if (old != null) old.Item1.PropertyChanged -= old.Item2;
            tb.ClearValue(HandlerProperty);
            var m = GetMessage(tb);
            if (m != null)
            {
                var weak = new WeakReference(tb);
                System.ComponentModel.PropertyChangedEventHandler h = (s, e) =>
                {
                    if (e.PropertyName != "Text" && e.PropertyName != "Entities") return;
                    var t = weak.Target as TextBlock;
                    if (t != null && GetMessage(t) == m) Build(t, m);
                };
                m.PropertyChanged += h;
                tb.SetValue(HandlerProperty, Tuple.Create(m, h));
            }
            Build(tb, m);
        }

        static void Build(TextBlock tb, MessageItemViewModel m)
        {
            tb.Inlines.Clear();
            if (m == null) return;
            string text = m.Text ?? "";
            tb.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            var spans = (m.Entities ?? new List<TextSpan>())
                .Where(s => s.Length > 0 && s.Offset >= 0 && s.Offset < text.Length).ToList();
            if (spans.Count == 0) { tb.Inlines.Add(new Run { Text = EmojiDisplay.ForDisplay(text) }); return; }

            // cut the text at every span edge, then style each piece by the spans that cover it
            var cuts = new SortedSet<int> { 0, text.Length };
            foreach (var s in spans) { cuts.Add(s.Offset); cuts.Add(Math.Min(text.Length, s.Offset + s.Length)); }
            var points = cuts.ToList();
            Brush linkBrush = m.IsOutgoing ? tb.Foreground : (Brush)Application.Current.Resources["SystemControlForegroundAccentBrush"];
            for (int i = 0; i + 1 < points.Count; i++)
            {
                int a = points[i], b = points[i + 1];
                string piece = text.Substring(a, b - a);
                var on = spans.Where(s => s.Offset <= a && s.Offset + s.Length >= b).ToList();
                var run = new Run { Text = EmojiDisplay.ForDisplay(piece) };
                foreach (var s in on)
                {
                    switch (s.Kind)
                    {
                        case "bold": run.FontWeight = FontWeights.SemiBold; break;
                        case "italic": case "quote": run.FontStyle = FontStyle.Italic; break;
                        case "underline": run.TextDecorations = run.TextDecorations | TextDecorations.Underline; break;
                        case "strike": run.TextDecorations = run.TextDecorations | TextDecorations.Strikethrough; break;
                        case "code": case "pre": run.FontFamily = new FontFamily("Consolas"); break;
                    }
                }
                var command = on.FirstOrDefault(s => s.Kind == "botCommand");
                var link = on.FirstOrDefault(s => LinkFor(s, text) != null);
                var spoiler = on.FirstOrDefault(s => s.Kind == "spoiler");
                if (spoiler != null)
                {
                    // hidden until tapped, like Telegram's apps
                    // hidden until tapped, like Telegram's apps: a field of glittering dots
                    var hidden = new Hyperlink { Foreground = Faded(tb.Foreground), UnderlineStyle = UnderlineStyle.None };
                    var shown = run;
                    var dots = new Run { Text = Noise(Math.Max(1, piece.Length)) };
                    var spark = new Sparkle { Run = new WeakReference(dots), Length = Math.Max(1, piece.Length) };
                    hidden.Inlines.Add(dots);
                    AddSparkle(spark);
                    hidden.Click += (s2, e2) =>
                    {
                        spark.Done = true;
                        hidden.Foreground = tb.Foreground;
                        hidden.Inlines.Clear();
                        hidden.Inlines.Add(shown);
                    };
                    tb.Inlines.Add(hidden);
                }
                else if (command != null && CommandTapped != null)
                {
                    // a /command in a bot's message: tap to send it
                    string cmd = command.Offset + command.Length <= text.Length ? text.Substring(command.Offset, command.Length) : piece;
                    var h = new Hyperlink { Foreground = linkBrush };
                    h.Inlines.Add(run);
                    h.Click += (s2, e2) => { var c = CommandTapped; if (c != null) c(cmd); };
                    tb.Inlines.Add(h);
                }
                else if (link != null)
                {
                    Uri uri = LinkFor(link, text);
                    var h = new Hyperlink { Foreground = linkBrush };
                    h.Inlines.Add(run);
                    h.Click += async (s2, e2) => await Links.OpenAsync(uri);
                    tb.Inlines.Add(h);
                }
                else tb.Inlines.Add(run);
            }
        }

        // ---------------- spoiler glitter ----------------
        // Braille dots redrawn a few times a second read as Telegram's shimmering particles,
        // without a custom renderer. One timer drives every spoiler on screen.

        sealed class Sparkle { public WeakReference Run; public WeakReference Block; public int Length; public bool Done; }
        static readonly List<Sparkle> Sparkles = new List<Sparkle>();
        static DispatcherTimer _timer;
        static readonly Random Rng = new Random();
        static readonly string Dots = "\u2801\u2802\u2804\u2808\u2810\u2820\u2840\u2880\u2805\u2812\u2828\u2850\u2800\u2800\u2800";

        static string Noise(int length)
        {
            var c = new char[length];
            for (int i = 0; i < length; i++) c[i] = Dots[Rng.Next(Dots.Length)];
            return new string(c);
        }

        static Brush Faded(Brush b)
        {
            var solid = b as SolidColorBrush;
            if (solid == null) return b;
            var c = solid.Color;
            return new SolidColorBrush(Windows.UI.Color.FromArgb(170, c.R, c.G, c.B));
        }

        static void AddSparkle(Sparkle s)
        {
            Sparkles.Add(s);
            if (_timer != null) return;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
            _timer.Tick += (a, b) =>
            {
                for (int i = Sparkles.Count - 1; i >= 0; i--)
                {
                    var sp = Sparkles[i];
                    var run = sp.Run != null ? sp.Run.Target as Run : null;
                    var block = sp.Block != null ? sp.Block.Target as TextBlock : null;
                    if (sp.Done || (run == null && block == null)) { Sparkles.RemoveAt(i); continue; }
                    if (run != null) run.Text = Noise(sp.Length);
                    else if (block.Visibility == Visibility.Visible && block.ActualWidth > 0)
                        block.Text = Noise(Math.Max(1, (int)(block.ActualWidth / 7) * Math.Max(1, (int)(block.ActualHeight / 12))));
                }
                if (Sparkles.Count == 0) { _timer.Stop(); _timer = null; }
            };
            _timer.Start();
        }

        /// <summary>Fills a TextBlock with glittering dots (the cover over a spoiler photo or video).</summary>
        public static readonly DependencyProperty GlitterProperty = DependencyProperty.RegisterAttached(
            "Glitter", typeof(bool), typeof(Formatted), new PropertyMetadata(false, (d, e) =>
            {
                var tb = d as TextBlock;
                if (tb == null || !(bool)e.NewValue) return;
                tb.Loaded += (s, a) => AddSparkle(new Sparkle { Block = new WeakReference(tb) });
            }));
        public static bool GetGlitter(DependencyObject d) { return (bool)d.GetValue(GlitterProperty); }
        public static void SetGlitter(DependencyObject d, bool v) { d.SetValue(GlitterProperty, v); }

        static Uri LinkFor(TextSpan s, string text)
        {
            string piece = s.Offset + s.Length <= text.Length ? text.Substring(s.Offset, s.Length) : "";
            string url = null;
            switch (s.Kind)
            {
                case "textUrl": url = s.Url; break;
                case "url": url = piece.Contains("://") ? piece : "http://" + piece; break;
                case "email": url = "mailto:" + piece; break;
                case "phone": url = "tel:" + piece; break;
                case "mention": url = "https://t.me/" + piece.TrimStart('@'); break;
            }
            Uri uri;
            return url != null && Uri.TryCreate(url, UriKind.Absolute, out uri) ? uri : null;
        }
    }
}
