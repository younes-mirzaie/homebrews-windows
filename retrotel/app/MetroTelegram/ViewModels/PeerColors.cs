using System;
using System.Collections.Generic;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;

namespace MetroTelegram.ViewModels
{
    /// <summary>
    /// The color of a person's or chat's placeholder picture and name, the same one official Telegram apps pick:
    /// the color the peer chose (sent by Telegram) or else its id modulo 7, through Telegram Desktop's palette order.
    /// </summary>
    public static class PeerColors
    {
        // Telegram Desktop palette (historyPeer1..8): red, green, yellow (unused), blue, purple, pink, sea, orange
        static readonly uint[] Top = { 0xFF845E, 0x9AD164, 0xE5CA77, 0x5CAFFA, 0xB694F9, 0xFF8AAC, 0x5BCBE3, 0xFEBB5B };
        static readonly uint[] Bottom = { 0xD45246, 0x46BA43, 0xE5CA77, 0x408ACF, 0x6C61DF, 0xD95574, 0x359AD4, 0xF68136 };
        static readonly uint[] NameLight = { 0xC03D33, 0x4FAD2D, 0xD09306, 0x168ACD, 0x8544D6, 0xCD4073, 0x2996AD, 0xCE671B };
        // color index (0..6) to palette slot
        static readonly int[] Map = { 0, 7, 4, 1, 6, 3, 5 };

        static readonly Dictionary<long, int> _chosen = new Dictionary<long, int>();
        static readonly Brush[] _avatars = new Brush[8];
        static readonly Brush[] _names = new Brush[16];

        /// <summary>Set by the app when its theme changes: names use lighter colors on dark.</summary>
        public static bool Dark { get; set; }

        /// <summary>A peer's own color (the color field of user or channel), when it set one.</summary>
        public static void Remember(long id, int colorIndex)
        {
            lock (_chosen) _chosen[Math.Abs(id)] = colorIndex;
        }

        static int Slot(long id)
        {
            id = Math.Abs(id);
            int chosen;
            bool has;
            lock (_chosen) has = _chosen.TryGetValue(id, out chosen);
            int index = has && chosen >= 0 ? chosen % 7 : (int)(id % 7);
            return Map[index];
        }

        static Color C(uint rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

        /// <summary>Top to bottom gradient behind the initials.</summary>
        public static Brush Avatar(long id)
        {
            if (id == 0) return Accent;
            int s = Slot(id);
            if (_avatars[s] == null)
            {
                var g = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(0, 1) };
                g.GradientStops.Add(new GradientStop { Color = C(Top[s]), Offset = 0 });
                g.GradientStops.Add(new GradientStop { Color = C(Bottom[s]), Offset = 1 });
                _avatars[s] = g;
            }
            return _avatars[s];
        }

        /// <summary>A sender's name in groups, readable on both themes.</summary>
        public static Brush Name(long id)
        {
            if (id == 0) return Accent;
            int s = Slot(id);
            int k = s + (Dark ? 8 : 0);
            if (_names[k] == null) _names[k] = new SolidColorBrush(C(Dark ? Top[s] : NameLight[s]));
            return _names[k];
        }

        public static Brush Accent => Application.Current.Resources["SystemControlBackgroundAccentBrush"] as Brush;
    }
}
