using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MetroTelegram.ViewModels;

namespace MetroTelegram.TL
{
    /// <summary>What a bot answered when a button under its message was tapped.</summary>
    public class BotAnswer
    {
        public string Message { get; set; }
        public bool Alert { get; set; }   // show it as a dialog, not a passing note
        public string Url { get; set; }   // a game, or a link the bot wants opened
    }

    /// <summary>One of a bot's commands, as its menu shows them.</summary>
    public class BotCommandItem
    {
        public string Command { get; set; }
        public string Description { get; set; }
        public long BotId { get; set; }
        public string BotUsername { get; set; }

        // in a group with more than one bot, the command names its bot
        public string SendText(bool many)
        {
            return "/" + Command + (many && !string.IsNullOrEmpty(BotUsername) ? "@" + BotUsername : "");
        }
    }

    /// <summary>A bot chat's commands and its menu button.</summary>
    public class BotChatInfo
    {
        public List<BotCommandItem> Commands = new List<BotCommandItem>();
        public int BotCount;
        public string MenuText;   // a menu button that opens a Mini App
        public string MenuUrl;
        public string Description;
        public long BotId;
        public long BotAccessHash;
        public string BotUsername;
        public bool IsBot => BotCount > 0;
    }

    public class ResolvedPeer
    {
        public long Id, AccessHash;
        public int PeerType;
        public string Title;
        public bool IsBot, IsForum;
        public bool HasInline;           // answers "@name query" in any chat
        public string InlinePlaceholder;
    }

    /// <summary>One answer an inline bot gave to "@bot query".</summary>
    public class InlineResult
    {
        public string Id { get; set; }
        public string Type { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string ThumbUrl { get; set; }              // a web picture
        public MessageItemViewModel Preview { get; set; } // a Telegram photo, sticker, GIF or file
    }

    public class InlineResults
    {
        public long QueryId;
        public string NextOffset;
        public bool Gallery;
        public string SwitchPmText, SwitchPmParam;
        public List<InlineResult> Results = new List<InlineResult>();
    }

    public class BotsService
    {
        readonly TelegramRpcEngine _rpc;
        public BotsService(TelegramRpcEngine rpc) { _rpc = rpc; }

        public async Task<BotAnswer> GetCallbackAnswerAsync(long peerId, long accessHash, int peerType, int msgId, byte[] data, bool game)
        {
            var call = Tl.New("messages.getBotCallbackAnswer",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "msg_id", msgId);
            if (data != null) call["data"] = data;
            if (game) call["game"] = true;
            var r = await _rpc.CallObjAsync(call, 20000);
            if (r == null) return new BotAnswer();
            return new BotAnswer
            {
                Message = r.Has("message") ? r.Str("message") : null,
                Alert = r.Flag("alert"),
                Url = r.Has("url") ? r.Str("url") : null
            };
        }

        /// <summary>The commands of the bot in a private chat, or of every bot in a group. Empty when there are none.</summary>
        public async Task<BotChatInfo> GetChatInfoAsync(long peerId, long accessHash, int peerType)
        {
            var info = new BotChatInfo();
            TlObject call;
            if (peerType == TgApi.PeerUser) call = Tl.New("users.getFullUser", "id", TgApi.InputUser(peerId, accessHash));
            else if (TgApi.IsChannelPeer(peerType, accessHash)) call = Tl.New("channels.getFullChannel", "channel", TgApi.InputChannel(peerId, accessHash));
            else call = Tl.New("messages.getFullChat", "chat_id", Math.Abs(peerId));
            var r = await _rpc.CallObjAsync(call, 15000);
            if (r == null) return info;
            var peers = TgApi.IndexPeers(r);

            var bots = new List<TlObject>();
            var full = r.Obj("full_user");
            if (full != null)
            {
                if (full.Obj("bot_info") != null) bots.Add(full.Obj("bot_info"));
            }
            else if (r.Obj("full_chat") != null)
            {
                foreach (var b in r.Obj("full_chat").Objs("bot_info")) bots.Add(b);
            }

            foreach (var bot in bots)
            {
                long botId = bot.Has("user_id") ? bot.Long("user_id") : peerId;
                var who = TgApi.Find(peers, botId);
                info.BotCount++;
                if (info.BotId == 0)
                {
                    info.BotId = botId;
                    info.BotAccessHash = who != null ? who.AccessHash : accessHash;
                    info.BotUsername = who != null ? who.Username : null;
                }
                if (bot.Has("description") && info.Description == null) info.Description = bot.Str("description");
                foreach (var c in bot.Objs("commands"))
                    info.Commands.Add(new BotCommandItem
                    {
                        Command = c.Str("command"),
                        Description = c.Str("description"),
                        BotId = botId,
                        BotUsername = who != null ? who.Username : null
                    });
                var menu = bot.Obj("menu_button");
                if (menu != null && menu.Is("botMenuButton") && info.MenuUrl == null)
                {
                    info.MenuText = menu.Str("text");
                    info.MenuUrl = menu.Str("url");
                }
            }
            return info;
        }

        /// <summary>Shares this account's phone number with a bot that asked for it.</summary>
        public async Task SendMyContactAsync(long peerId, long accessHash, int peerType, string phone, string firstName, string lastName)
        {
            await _rpc.CallAsync(TgApi.InTopic(peerId, Tl.New("messages.sendMedia",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "media", Tl.New("inputMediaContact", "phone_number", phone ?? "", "first_name", firstName ?? "",
                    "last_name", lastName ?? "", "vcard", ""),
                "message", "", "random_id", TgApi.RandomId())));
        }

        /// <summary>Starts a bot, with an optional start parameter from a t.me/bot?start=... link.</summary>
        public async Task StartBotAsync(long botId, long botAccessHash, long peerId, long accessHash, int peerType, string startParam)
        {
            await _rpc.CallAsync(Tl.New("messages.startBot",
                "bot", TgApi.InputUser(botId, botAccessHash),
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "random_id", TgApi.RandomId(), "start_param", startParam ?? ""));
        }

        /// <summary>Finds a public user, bot, group or channel by its username (t.me/name). Null if there's none.</summary>
        public async Task<ResolvedPeer> ResolveAsync(string username)
        {
            var r = await _rpc.CallObjAsync(Tl.New("contacts.resolveUsername", "username", username), 15000);
            if (r == null) return null;
            int type;
            long id = TgApi.PeerId(r.Obj("peer"), out type);
            var info = TgApi.Find(TgApi.IndexPeers(r), id);
            if (id == 0 || info == null) return null;
            var peer = new ResolvedPeer
            {
                Id = id, AccessHash = info.AccessHash, PeerType = type, Title = info.Title,
                IsBot = info.IsBot, IsForum = info.IsForum
            };
            foreach (var u in r.Objs("users"))
                if (u.Long("id") == id && u.Has("bot_inline_placeholder"))
                {
                    peer.HasInline = true;
                    peer.InlinePlaceholder = u.Str("bot_inline_placeholder");
                }
            return peer;
        }

        /// <summary>Asks an inline bot for answers to a query typed as "@bot query".</summary>
        public async Task<InlineResults> GetInlineResultsAsync(long botId, long botAccessHash, long peerId, long accessHash, int peerType,
            string query, string offset)
        {
            var r = await _rpc.CallObjAsync(Tl.New("messages.getInlineBotResults",
                "bot", TgApi.InputUser(botId, botAccessHash), "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "query", query ?? "", "offset", offset ?? ""), 20000);
            var list = new InlineResults();
            if (r == null) return list;
            list.QueryId = r.Long("query_id");
            list.NextOffset = r.Has("next_offset") ? r.Str("next_offset") : null;
            list.Gallery = r.Flag("gallery");
            var pm = r.Obj("switch_pm");
            if (pm != null) { list.SwitchPmText = pm.Str("text"); list.SwitchPmParam = pm.Str("start_param"); }
            foreach (var x in r.Objs("results"))
            {
                var item = new InlineResult
                {
                    Id = x.Str("id"), Type = x.Str("type"), Title = x.Str("title"), Description = x.Str("description")
                };
                if (x.Is("botInlineResult"))
                {
                    var thumb = x.Obj("thumb") ?? x.Obj("content");
                    if (thumb != null && (thumb.Str("mime_type").StartsWith("image/"))) item.ThumbUrl = thumb.Str("url");
                    if (item.Title.Length == 0 && x.Has("url")) item.Title = x.Str("url");
                }
                else if (x.Is("botInlineMediaResult"))
                {
                    var vm = new MessageItemViewModel();
                    var photo = x.Obj("photo");
                    if (photo != null && photo.Is("photo"))
                    {
                        vm.PhotoId = photo.Long("id");
                        vm.PhotoAccessHash = photo.Long("access_hash");
                        vm.PhotoFileReference = photo.Bytes("file_reference");
                        string small, full;
                        TgApi.PhotoSizes(photo, out small, out full);
                        vm.PhotoThumbSize = small ?? full;
                    }
                    var doc = x.Obj("document");
                    if (doc != null && doc.Is("document")) TgApi.MapDocument(doc, vm);
                    if (vm.PhotoId != 0 || vm.DocumentId != 0) item.Preview = vm;
                    if (item.Title.Length == 0) item.Title = vm.IsSticker ? "Sticker" : vm.IsGif ? "GIF" : vm.HasDocument ? (vm.DocumentName ?? "File") : "Photo";
                }
                if (item.Title.Length == 0) item.Title = item.Description.Length > 0 ? item.Description : item.Type;
                list.Results.Add(item);
            }
            return list;
        }

        /// <summary>Sends the picked inline answer to the chat.</summary>
        public async Task SendInlineResultAsync(long peerId, long accessHash, int peerType, long queryId, string id, int replyToMsgId)
        {
            var call = Tl.New("messages.sendInlineBotResult",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "random_id", TgApi.RandomId(), "query_id", queryId, "id", id);
            TgApi.SetReplyTo(call, peerId, replyToMsgId);
            await _rpc.CallAsync(call);
        }

        // ---------- Mini Apps ----------

        /// <summary>A Mini App's address, and the query id to keep alive while it's open (0 when there's none).</summary>
        public class WebApp { public string Url; public long QueryId; public bool Fullscreen; }

        static WebApp ToWebApp(TlObject r)
        {
            if (r == null) return null;
            return new WebApp { Url = r.Str("url"), QueryId = r.Long("query_id"), Fullscreen = r.Flag("fullscreen") };
        }

        static TlObject Theme(string themeJson)
        {
            return string.IsNullOrEmpty(themeJson) ? null : Tl.New("dataJSON", "data", themeJson);
        }

        /// <summary>Opens a Mini App from a button under a message or the bot's menu button.</summary>
        public async Task<WebApp> RequestWebViewAsync(long botId, long botAccessHash, long peerId, long accessHash, int peerType,
            string url, bool fromMenu, string themeJson, string platform, int replyToMsgId)
        {
            var call = Tl.New("messages.requestWebView",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "bot", TgApi.InputUser(botId, botAccessHash), "platform", platform);
            if (!string.IsNullOrEmpty(url)) call["url"] = url;
            if (fromMenu) call["from_bot_menu"] = true;
            var theme = Theme(themeJson);
            if (theme != null) call["theme_params"] = theme;
            TgApi.SetReplyTo(call, peerId, replyToMsgId);
            return ToWebApp(await _rpc.CallObjAsync(call, 20000));
        }

        /// <summary>Opens a Mini App from a reply keyboard button or an inline bot's offer.</summary>
        public async Task<WebApp> RequestSimpleWebViewAsync(long botId, long botAccessHash, string url, bool fromSwitch, string themeJson, string platform)
        {
            var call = Tl.New("messages.requestSimpleWebView", "bot", TgApi.InputUser(botId, botAccessHash), "platform", platform);
            if (!string.IsNullOrEmpty(url)) call["url"] = url;
            if (fromSwitch) call["from_switch_webview"] = true;
            var theme = Theme(themeJson);
            if (theme != null) call["theme_params"] = theme;
            return ToWebApp(await _rpc.CallObjAsync(call, 20000));
        }

        /// <summary>Opens a bot's main Mini App (t.me/bot?startapp=...).</summary>
        public async Task<WebApp> RequestMainWebViewAsync(long botId, long botAccessHash, long peerId, long accessHash, int peerType,
            string startParam, string themeJson, string platform)
        {
            var call = Tl.New("messages.requestMainWebView",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "bot", TgApi.InputUser(botId, botAccessHash), "platform", platform);
            if (!string.IsNullOrEmpty(startParam)) call["start_param"] = startParam;
            var theme = Theme(themeJson);
            if (theme != null) call["theme_params"] = theme;
            return ToWebApp(await _rpc.CallObjAsync(call, 20000));
        }

        /// <summary>Opens a bot's named Mini App (t.me/bot/app?startapp=...).</summary>
        public async Task<WebApp> RequestAppWebViewAsync(long botId, long botAccessHash, string shortName, long peerId, long accessHash, int peerType,
            string startParam, string themeJson, string platform)
        {
            var call = Tl.New("messages.requestAppWebView",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "app", Tl.New("inputBotAppShortName", "bot_id", TgApi.InputUser(botId, botAccessHash), "short_name", shortName),
                "platform", platform);
            if (!string.IsNullOrEmpty(startParam)) call["start_param"] = startParam;
            var theme = Theme(themeJson);
            if (theme != null) call["theme_params"] = theme;
            return ToWebApp(await _rpc.CallObjAsync(call, 20000));
        }

        /// <summary>Tells Telegram the Mini App is still open (every minute), so the bot can still answer its query.</summary>
        public async Task ProlongWebViewAsync(long botId, long botAccessHash, long peerId, long accessHash, int peerType, long queryId, int replyToMsgId)
        {
            var call = Tl.New("messages.prolongWebView",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "bot", TgApi.InputUser(botId, botAccessHash), "query_id", queryId);
            TgApi.SetReplyTo(call, peerId, replyToMsgId);
            await _rpc.CallAsync(call, 15000);
        }

        /// <summary>Data a Mini App opened from a reply keyboard button sends back to its bot.</summary>
        public async Task SendWebViewDataAsync(long botId, long botAccessHash, string buttonText, string data)
        {
            await _rpc.CallAsync(Tl.New("messages.sendWebViewData", "bot", TgApi.InputUser(botId, botAccessHash),
                "random_id", TgApi.RandomId(), "button_text", buttonText ?? "", "data", data ?? ""));
        }

        /// <summary>This account's own user object (for its phone number and name).</summary>
        public async Task<TlObject> GetSelfAsync()
        {
            var r = await _rpc.CallAsync(Tl.New("users.getUsers", "id", new List<object> { Tl.New("inputUserSelf") }), 10000);
            var list = r as List<object>;
            return list != null && list.Count > 0 ? list[0] as TlObject : null;
        }
    }
}
