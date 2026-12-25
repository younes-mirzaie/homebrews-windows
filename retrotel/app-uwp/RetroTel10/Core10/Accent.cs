#if !WINDOWS_PHONE_APP
using System;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;

namespace RetroTel
{
    /// <summary>
    /// The accent color: the Windows one (default) or one of the 48 Windows 10 accent swatches.
    /// App.xaml keeps its own copies of the accent brushes, so changing their color repaints the app at once.
    /// Accent text gets a lighter or darker shade where needed, so it stays readable on light and dark.
    /// </summary>
    public static class Accent
    {
        public const string Key = "accent";   // "" = Windows, else "RRGGBB"

        public static readonly string[] Swatches =
        {
            "FFB900","E74856","0078D7","0099BC","7A7574","767676",
            "FF8C00","E81123","0063B1","2D7D9A","5D5A58","4C4A48",
            "F7630C","EA005E","8E8CD8","00B7C3","68768A","69797E",
            "CA5010","C30052","6B69D6","038387","515C6B","4A5459",
            "DA3B01","E3008C","8764B8","00B294","567C73","647C64",
            "EF6950","BF0077","744DA9","018574","486860","525E54",
            "D13438","C239B3","B146C2","00CC6A","498205","847545",
            "FF4343","9A0089","881798","10893E","107C10","7E735F",
        };

        static readonly UISettings _ui = new UISettings();
        static bool _hooked;

        public static string Choice
        {
            get { return Windows.Storage.ApplicationData.Current.LocalSettings.Values[Key] as string ?? ""; }
            set { Windows.Storage.ApplicationData.Current.LocalSettings.Values[Key] = value ?? ""; Apply(); }
        }

        public static Color Parse(string hex)
        {
            uint v = Convert.ToUInt32(hex, 16);
            return Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        }

        public static Color Current
        {
            get
            {
                string c = Choice;
                if (c.Length == 6) { try { return Parse(c); } catch { } }
                return _ui.GetColorValue(UIColorType.Accent);
            }
        }

        public static void Apply()
        {
            if (!_hooked)
            {
                _hooked = true;
                var dispatcher = Window.Current.Dispatcher;
                _ui.ColorValuesChanged += (s, e) =>
                {
                    var u = dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => { if (Choice == "") Apply(); });
                };
            }
            Color accent = Current;
            var res = Application.Current.Resources;
            res["SystemAccentColor"] = accent;
            foreach (var theme in new[] { "Light", "Default" })
            {
                object o;
                if (!res.ThemeDictionaries.TryGetValue(theme, out o)) continue;
                var dict = o as ResourceDictionary;
                if (dict == null) continue;
                bool dark = theme == "Default";
                Color text = Readable(accent, dark);
                foreach (var key in new[] { "SystemControlBackgroundAccentBrush", "SystemControlHighlightAccentBrush", "SystemControlHighlightAltAccentBrush",
                                            "SystemControlDisabledAccentBrush", "SystemControlHighlightListAccentLowBrush",
                                            "SystemControlHighlightListAccentMediumBrush", "SystemControlHighlightListAccentHighBrush",
                                            "SystemControlHighlightAltListAccentLowBrush", "SystemControlHighlightAltListAccentMediumBrush",
                                            "SystemControlHighlightAltListAccentHighBrush" })
                    Set(dict, key, accent);
                foreach (var key in new[] { "SystemControlForegroundAccentBrush", "SystemControlHyperlinkTextBrush" })
                    Set(dict, key, text);
            }
            TitleBar.ApplyColors();
        }

        static void Set(ResourceDictionary dict, string key, Color c)
        {
            object o;
            if (dict.TryGetValue(key, out o) && o is SolidColorBrush) ((SolidColorBrush)o).Color = c;
        }

        // ---- contrast (WCAG): accent text should reach 4.5:1 on the page ----

        static double Lum(Color c)
        {
            Func<byte, double> ch = v => { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); };
            return 0.2126 * ch(c.R) + 0.7152 * ch(c.G) + 0.0722 * ch(c.B);
        }

        static double Contrast(Color a, Color b)
        {
            double x = Lum(a), y = Lum(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        static Color Mix(Color c, Color to, double t) =>
            Color.FromArgb(255, (byte)(c.R + (to.R - c.R) * t), (byte)(c.G + (to.G - c.G) * t), (byte)(c.B + (to.B - c.B) * t));

        /// <summary>The accent, lightened on dark pages or darkened on light ones until text in it is easy to read.</summary>
        public static Color Readable(Color accent, bool dark)
        {
            Color page = dark ? Colors.Black : Colors.White;
            Color toward = dark ? Colors.White : Colors.Black;
            for (int i = 0; i <= 10; i++)
            {
                var c = Mix(accent, toward, i / 10.0);
                if (Contrast(c, page) >= 4.5) return c;
            }
            return toward;
        }
    }
}
#endif
