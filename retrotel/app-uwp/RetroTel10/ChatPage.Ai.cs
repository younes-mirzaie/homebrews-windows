// Telegram's text tools in a chat: translate a message, summarize a long one, turn a voice
// message into text, and the AI editor for what's being typed (fix spelling, translate).
using System;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;
using Windows.UI.Xaml.Controls;

namespace RetroTel
{
    public sealed partial class ChatPage
    {
        AiService Ai { get { return new AiService(TgSession.RpcEngine); } }

        /// <summary>The phone's language, as Telegram's two-letter code.</summary>
        static string MyLanguage()
        {
            try
            {
                var tags = Windows.Globalization.ApplicationLanguages.Languages;
                string tag = tags.Count > 0 ? tags[0] : "en";
                int dash = tag.IndexOf('-');
                return (dash > 0 ? tag.Substring(0, dash) : tag).ToLowerInvariant();
            }
            catch { return "en"; }
        }

        void AddTextTools(MenuFlyout menu, MessageItemViewModel msg)
        {
            if (msg.Id <= 0 || msg.IsService || msg.IsSponsored) return;
            if (msg.OriginalText != null) Add(menu, "Show original", () => ShowOriginal(msg));
            else if (!string.IsNullOrEmpty(msg.Text)) Add(menu, "Translate", () => { var u = TranslateAsync(msg); });
            if (!string.IsNullOrEmpty(msg.Text) && msg.Text.Length >= 400) Add(menu, "Summarize", () => { var u = SummarizeAsync(msg); });
            if (msg.IsVoice || (msg.IsVideo && !msg.IsGif)) Add(menu, "Show as text", () => { var u = TranscribeAsync(msg); });
        }

        async Task TranslateAsync(MessageItemViewModel msg)
        {
            await RunAsync("Couldn't translate.", async () =>
            {
                var t = await Ai.TranslateMessageAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, (int)msg.Id, MyLanguage());
                if (t == null || string.IsNullOrEmpty(t.Text)) throw new InvalidOperationException("No translation");
                msg.OriginalText = msg.Text;
                msg.OriginalEntities = msg.Entities;
                msg.Entities = t.Entities;
                msg.Text = t.Text;
            });
        }

        void ShowOriginal(MessageItemViewModel msg)
        {
            if (msg.OriginalText == null) return;
            msg.Entities = msg.OriginalEntities;
            msg.Text = msg.OriginalText;
            msg.OriginalText = null;
            msg.OriginalEntities = null;
        }

        async Task SummarizeAsync(MessageItemViewModel msg)
        {
            RichText summary = null;
            await RunAsync("Couldn't summarize.", async () =>
            {
                summary = await Ai.SummarizeAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, (int)msg.Id, MyLanguage());
            });
            if (summary != null && !string.IsNullOrEmpty(summary.Text)) await Ui.AlertAsync(summary.Text, "Summary");
        }

        async Task TranscribeAsync(MessageItemViewModel msg)
        {
            Transcription t = null;
            await RunAsync("Couldn't turn this into text.", async () =>
            {
                // Telegram may need a few seconds; ask again until it's done
                for (int i = 0; i < 8; i++)
                {
                    t = await Ai.TranscribeAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, (int)msg.Id);
                    if (!t.Pending) break;
                    await Task.Delay(2500);
                }
            });
            if (t == null) return;
            if (t.Pending && string.IsNullOrEmpty(t.Text)) { await Ui.AlertAsync("Telegram is still working on it. Try again in a moment.", "Show as text"); return; }
            string note = t.TrialsLeft >= 0 ? "\n\n" + t.TrialsLeft + " free tries left without Telegram Premium." : "";
            await Ui.AlertAsync((string.IsNullOrEmpty(t.Text) ? "No words found." : t.Text) + note, "As text");
        }

        // ---------------- AI editor for the text box ----------------

        void AddComposeTools(MenuFlyout menu)
        {
            Add(menu, "Fix spelling with AI", () => { var u = ComposeWithAiAsync(true, null); });
            var translate = new MenuFlyoutSubItem { Text = "Translate before sending" };
            foreach (var lang in new[] { "en:English", "ru:Russian", "hy:Armenian", "fa:Persian", "de:German", "fr:French", "es:Spanish", "ar:Arabic", "tr:Turkish", "zh:Chinese" })
            {
                var parts = lang.Split(':');
                var item = new MenuFlyoutItem { Text = parts[1] };
                string code = parts[0];
                item.Click += (s, a) => { var u = ComposeWithAiAsync(false, code); };
                translate.Items.Add(item);
            }
            menu.Items.Add(translate);
        }

        async Task ComposeWithAiAsync(bool proofread, string lang)
        {
            string text = (ComposeBox.Text ?? "").Trim();
            if (text.Length == 0) { await Ui.AlertAsync("Type a message first."); return; }
            string result = null;
            await RunAsync(proofread ? "Couldn't check the text." : "Couldn't translate.", async () =>
            {
                // proofreading is the AI editor; plain translation works without Premium too
                result = proofread ? await Ai.ComposeAsync(text, true, null) : await Ai.TranslateTextAsync(text, lang);
            });
            if (string.IsNullOrEmpty(result) || (ComposeBox.Text ?? "").Trim() != text) return;
            ComposeBox.Text = result;
            ComposeBox.SelectionStart = result.Length;
        }
    }
}
