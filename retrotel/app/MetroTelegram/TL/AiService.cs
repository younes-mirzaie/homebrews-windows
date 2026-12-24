using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace MetroTelegram.TL
{
    /// <summary>Text with its formatting, as Telegram's translation and AI tools return it.</summary>
    public class RichText
    {
        public string Text;
        public List<TextSpan> Entities;
    }

    public class Transcription
    {
        public bool Pending;
        public string Text;
        public int TrialsLeft = -1;   // free tries left without Premium, -1 when Telegram didn't say
    }

    /// <summary>Telegram's translation, voice-to-text and AI text tools. Some need Premium; the server says so.</summary>
    public class AiService
    {
        readonly TelegramRpcEngine _rpc;
        public AiService(TelegramRpcEngine rpc) { _rpc = rpc; }

        static RichText Rich(TlObject t)
        {
            if (t == null) return null;
            return new RichText { Text = t.Str("text"), Entities = TgApi.MapEntities(t, 0) };
        }

        static TlObject Plain(string text)
        {
            return Tl.New("textWithEntities", "text", text ?? "", "entities", new List<object>());
        }

        /// <summary>A message translated into the given language (two-letter code like "en").</summary>
        public async Task<RichText> TranslateMessageAsync(long peerId, long accessHash, int peerType, int msgId, string toLang)
        {
            var r = await _rpc.CallObjAsync(Tl.New("messages.translateText",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "id", new List<object> { msgId }, "to_lang", toLang), 20000);
            foreach (var t in r != null ? r.Objs("result") : new TlObject[0]) return Rich(t);
            return null;
        }

        /// <summary>Any text translated, for writing in another language.</summary>
        public async Task<string> TranslateTextAsync(string text, string toLang)
        {
            var r = await _rpc.CallObjAsync(Tl.New("messages.translateText",
                "text", new List<object> { Plain(text) }, "to_lang", toLang), 20000);
            foreach (var t in r != null ? r.Objs("result") : new TlObject[0]) return t.Str("text");
            return null;
        }

        /// <summary>A short summary of a long message.</summary>
        public async Task<RichText> SummarizeAsync(long peerId, long accessHash, int peerType, int msgId, string toLang)
        {
            var call = Tl.New("messages.summarizeText", "peer", TgApi.InputPeer(peerId, accessHash, peerType), "id", msgId);
            if (!string.IsNullOrEmpty(toLang)) call["to_lang"] = toLang;
            return Rich(await _rpc.CallObjAsync(call, 30000));
        }

        /// <summary>A voice or video message as text. Pending means Telegram is still working on it; ask again.</summary>
        public async Task<Transcription> TranscribeAsync(long peerId, long accessHash, int peerType, int msgId)
        {
            var r = await _rpc.CallObjAsync(Tl.New("messages.transcribeAudio",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "msg_id", msgId), 30000);
            if (r == null) return new Transcription { Pending = true };
            return new Transcription
            {
                Pending = r.Flag("pending"),
                Text = r.Str("text"),
                TrialsLeft = r.Has("trial_remains_num") ? r.Int("trial_remains_num") : -1
            };
        }

        /// <summary>Telegram's AI editor: fix spelling and grammar, or rewrite in another language.</summary>
        public async Task<string> ComposeAsync(string text, bool proofread, string translateTo)
        {
            var call = Tl.New("messages.composeMessageWithAI", "text", Plain(text));
            if (proofread) call["proofread"] = true;
            if (!string.IsNullOrEmpty(translateTo)) call["translate_to_lang"] = translateTo;
            var r = await _rpc.CallObjAsync(call, 30000);
            var result = r != null ? r.Obj("result_text") : null;
            return result != null ? result.Str("text") : null;
        }
    }
}
