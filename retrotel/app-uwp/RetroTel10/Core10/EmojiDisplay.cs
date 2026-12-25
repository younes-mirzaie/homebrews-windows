// Flags the phone's text engine can't join (England, Scotland and Wales are a black flag plus hidden
// tag characters; the pirate, rainbow and transgender flags are joined with U+200D) show as their
// parts on Windows 10 Mobile. RetroTel Emoji gives each one a private code too (tools/emoji-font/finish.py,
// same order), and text is swapped to those codes only when it is drawn: what is sent, copied or
// typed keeps the standard emoji.
using System;
using Windows.UI.Xaml.Data;

namespace RetroTel
{
    public static class EmojiDisplay
    {
        static readonly string[] Sequences =
        {
            "\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F",   // England
            "\U0001F3F4\U000E0067\U000E0062\U000E0073\U000E0063\U000E0074\U000E007F",   // Scotland
            "\U0001F3F4\U000E0067\U000E0062\U000E0077\U000E006C\U000E0073\U000E007F",   // Wales
            "\U0001F3F4\u200D\u2620",     // pirate flag
            "\U0001F3F3\u200D\U0001F308", // rainbow flag
            "\U0001F3F3\u200D\u26A7",     // transgender flag
        };

        /// <summary>The text with those flags swapped for the font's private codes.</summary>
        public static string ForDisplay(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('\uD83C') < 0) return text;
            // the same sequences are often typed with U+FE0F after a part
            if (text.IndexOf("\U0001F3F4", StringComparison.Ordinal) < 0 && text.IndexOf("\U0001F3F3", StringComparison.Ordinal) < 0) return text;
            string s = text.Replace("\U0001F3F3\uFE0F", "\U0001F3F3").Replace("\u2620\uFE0F", "\u2620").Replace("\u26A7\uFE0F", "\u26A7");
            bool changed = false;
            for (int i = 0; i < Sequences.Length; i++)
            {
                if (s.IndexOf(Sequences[i], StringComparison.Ordinal) < 0) continue;
                s = s.Replace(Sequences[i], char.ConvertFromUtf32(0xF0001 + i));
                changed = true;
            }
            return changed ? s : text;
        }
    }

    /// <summary>For bindings: {Binding X, Converter={StaticResource EmojiText}}.</summary>
    public class EmojiTextConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language) { return EmojiDisplay.ForDisplay(value as string); }
        public object ConvertBack(object value, Type targetType, object parameter, string language) { return value; }
    }
}
