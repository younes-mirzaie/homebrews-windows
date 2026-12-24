using System;
using System.Collections.Generic;
using System.Threading.Tasks;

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
            return new ResolvedPeer
            {
                Id = id, AccessHash = info.AccessHash, PeerType = type, Title = info.Title,
                IsBot = info.IsBot, IsForum = info.IsForum
            };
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
