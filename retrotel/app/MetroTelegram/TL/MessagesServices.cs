using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using MetroTelegram.ViewModels;

namespace MetroTelegram.TL
{
    /// <summary>One call in your call history.</summary>
    public class CallItem
    {
        public long PeerId { get; set; }
        public long AccessHash { get; set; }
        public Windows.UI.Xaml.Media.Brush AvatarBrush => PeerColors.Avatar(PeerId);
        public string Name { get; set; }
        public string Initials { get; set; }
        public bool Outgoing { get; set; }
        public bool Missed { get; set; }
        public bool Video { get; set; }
        public int Seconds { get; set; }
        public DateTime Date { get; set; }
        public string Detail
        {
            get
            {
                string kind = (Video ? "video call" : "call");
                string what = Missed ? (Outgoing ? "Canceled " : "Missed ") + kind : (Outgoing ? "Outgoing " : "Incoming ") + kind;
                if (!Missed && Seconds > 0) what += ", " + (Seconds >= 3600 ? (Seconds / 3600) + ":" + (Seconds / 60 % 60).ToString("00") : (Seconds / 60).ToString()) + ":" + (Seconds % 60).ToString("00");
                return what + ", " + Date.ToString("g");
            }
        }
    }

    public class MessagesService
    {
        private readonly TelegramRpcEngine _rpcEngine;

        public MessagesService(TelegramRpcEngine rpcEngine)
        {
            _rpcEngine = rpcEngine;
        }

        /// <summary>Messages of one forum topic (1 is General).</summary>
        public async Task<List<MessageItemViewModel>> GetTopicHistoryAsync(long peerId, long accessHash, int peerType, int topicId, int limit = 50)
        {
            if (topicId == 1)
            {
                // General has no root message; take the chat's history and keep what isn't in another topic
                var all = await GetHistoryAsync(peerId, accessHash, peerType, 100);
                return all.Where(m => m.TopicId == 0 || m.TopicId == 1).ToList();
            }
            var result = await _rpcEngine.CallObjAsync(Tl.New("messages.getReplies",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "msg_id", topicId,
                "offset_id", 0, "offset_date", 0, "add_offset", 0, "limit", limit, "max_id", 0, "min_id", 0, "hash", 0L));
            return MapHistory(result, peerType);
        }

        /// <summary>The newest of your messages the other side has read (0 if none).</summary>
        public async Task<int> GetReadOutboxMaxIdAsync(long peerId, long accessHash, int peerType)
        {
            var result = await _rpcEngine.CallObjAsync(Tl.New("messages.getPeerDialogs", "peers", new List<object> {
                Tl.New("inputDialogPeer", "peer", TgApi.InputPeer(peerId, accessHash, peerType)) }));
            if (result == null) return 0;
            foreach (var d in result.Objs("dialogs"))
                if (d.Is("dialog")) return d.Int("read_outbox_max_id");
            return 0;
        }

        /// <summary>Whether notifications for this chat are muted.</summary>
        public async Task<bool> IsMutedAsync(long peerId, long accessHash, int peerType)
        {
            var result = await _rpcEngine.CallObjAsync(Tl.New("messages.getPeerDialogs", "peers", new List<object> {
                Tl.New("inputDialogPeer", "peer", TgApi.InputPeer(peerId, accessHash, peerType)) }));
            if (result == null) return false;
            foreach (var d in result.Objs("dialogs"))
            {
                var n = d.Obj("notify_settings");
                return n != null && n.Has("mute_until") && n.Int("mute_until") > TgApi.ToUnix(DateTime.UtcNow);
            }
            return false;
        }

        public Task SetMutedAsync(long peerId, long accessHash, int peerType, bool muted)
        {
            return _rpcEngine.CallAsync(Tl.New("account.updateNotifySettings",
                "peer", Tl.New("inputNotifyPeer", "peer", TgApi.InputPeer(peerId, accessHash, peerType)),
                "settings", Tl.New("inputPeerNotifySettings", "mute_until", muted ? int.MaxValue : 0)));
        }

        /// <summary>For a channel: whether it's a broadcast channel and whether you can post in it.</summary>
        public async Task<bool[]> ChannelRightsAsync(long channelId, long accessHash)
        {
            var result = await _rpcEngine.CallObjAsync(Tl.New("channels.getChannels", "id", new List<object> { TgApi.InputChannel(channelId, accessHash) }));
            if (result != null)
                foreach (var c in result.Objs("chats"))
                {
                    if (!c.Is("channel")) continue;
                    var rights = c.Obj("admin_rights");
                    bool post = c.Flag("creator") || (rights != null && rights.Flag("post_messages"));
                    return new[] { c.Flag("broadcast"), post || !c.Flag("broadcast") };
                }
            return new[] { false, true };
        }

        /// <summary>Shared media of one kind (filter: photoVideo, document, url, roundVoice, music), newest first.</summary>
        public async Task<List<MessageItemViewModel>> GetSharedAsync(long peerId, long accessHash, int peerType, string filter, int limit = 60, int offsetId = 0)
        {
            string name = filter == "photoVideo" ? "inputMessagesFilterPhotoVideo" : filter == "document" ? "inputMessagesFilterDocument"
                : filter == "url" ? "inputMessagesFilterUrl" : filter == "music" ? "inputMessagesFilterMusic" : "inputMessagesFilterRoundVoice";
            var result = await _rpcEngine.CallObjAsync(Tl.New("messages.search",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "q", "", "filter", Tl.New(name),
                "min_date", 0, "max_date", 0, "offset_id", offsetId, "add_offset", 0, "limit", limit,
                "max_id", 0, "min_id", 0, "hash", 0L));
            var list = MapHistory(result, peerType);
            list.Reverse();
            return list;
        }

        /// <summary>Your recent calls, newest first.</summary>
        public async Task<List<CallItem>> GetCallsAsync()
        {
            var result = await _rpcEngine.CallObjAsync(Tl.New("messages.search",
                "peer", Tl.New("inputPeerEmpty"), "q", "", "filter", Tl.New("inputMessagesFilterPhoneCalls"),
                "min_date", 0, "max_date", 0, "offset_id", 0, "add_offset", 0, "limit", 100,
                "max_id", 0, "min_id", 0, "hash", 0L));
            return MapCalls(result);
        }

        public static List<CallItem> MapCalls(TlObject result)
        {
            var list = new List<CallItem>();
            if (result == null) return list;
            var peers = TgApi.IndexPeers(result);
            foreach (var m in result.Objs("messages"))
            {
                var action = m.Obj("action");
                if (!m.Is("messageService") || action == null || !action.Is("messageActionPhoneCall")) continue;
                long peerId = TgApi.PeerId(m.Obj("peer_id"));
                var info = TgApi.Find(peers, peerId);
                var reason = action.Obj("reason");
                list.Add(new CallItem
                {
                    PeerId = peerId, AccessHash = info != null ? info.AccessHash : 0,
                    Name = info != null ? info.Title : "Someone", Initials = info != null ? info.Initials : "?",
                    Outgoing = m.Flag("out"), Video = action.Flag("video"), Seconds = action.Int("duration"),
                    Missed = reason != null && (reason.Is("phoneCallDiscardReasonMissed") || reason.Is("phoneCallDiscardReasonBusy")),
                    Date = TgApi.FromUnix(m.Int("date")),
                });
            }
            return list;
        }

        /// <summary>About 40 messages around one message, oldest first.</summary>
        public async Task<List<MessageItemViewModel>> GetHistoryAroundAsync(long peerId, long accessHash, int peerType, int messageId)
        {
            var result = await _rpcEngine.CallObjAsync(Tl.New("messages.getHistory",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "offset_id", messageId, "offset_date", 0, "add_offset", -20, "limit", 40,
                "max_id", 0, "min_id", 0, "hash", 0L));
            return MapHistory(result, peerType);
        }

        /// <summary>The chat's pinned messages, newest first.</summary>
        public async Task<List<MessageItemViewModel>> GetPinnedAsync(long peerId, long accessHash, int peerType)
        {
            var result = await _rpcEngine.CallObjAsync(Tl.New("messages.search",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "q", "", "filter", Tl.New("inputMessagesFilterPinned"),
                "min_date", 0, "max_date", 0, "offset_id", 0, "add_offset", 0, "limit", 20,
                "max_id", 0, "min_id", 0, "hash", 0L));
            var list = MapHistory(result, peerType);
            list.Reverse();
            return list;
        }

        /// <summary>Marks your messages up to maxId as read (two checks), the rest as sent.</summary>
        public static void ApplyReadOutbox(IEnumerable<MessageItemViewModel> messages, int maxId, bool everythingRead)
        {
            foreach (var m in messages)
                if (m.IsOutgoing && m.Id > 0 && m.DeliveryStatus != 0)
                    m.DeliveryStatus = everythingRead || m.Id <= maxId ? 2 : 1;
        }

        /// <summary>A chat's messages as they were last time, from the phone (empty if none).</summary>
        public static List<MessageItemViewModel> GetCachedHistory(long peerId, int peerType)
        {
            try { return MapHistory(LocalCache.LoadAnswer("history_" + peerId), peerType); }
            catch { return new List<MessageItemViewModel>(); }
        }

        public async Task<List<MessageItemViewModel>> GetHistoryAsync(long peerId, long accessHash, int peerType, int limit = 30)
        {
            var call = Tl.New("messages.getHistory",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "offset_id", 0, "offset_date", 0, "add_offset", 0, "limit", limit,
                "max_id", 0, "min_id", 0, "hash", 0L);
            var result = await _rpcEngine.CallObjAsync(call);
            LocalCache.SaveAnswer("history_" + peerId, result);
            return MapHistory(result, peerType);
        }

        public static List<MessageItemViewModel> MapHistory(TlObject result, int peerType)
        {
            var list = new List<MessageItemViewModel>();
            if (result == null || result.Is("messages.messagesNotModified")) return list;

            var peers = TgApi.IndexPeers(result);
            foreach (var m in result.Objs("messages"))
            {
                var vm = TgApi.MapMessage(m, peers);
                if (vm == null || vm.Id == 0) continue;
                if (!vm.IsOutgoing && vm.FromId != 0 && string.IsNullOrEmpty(vm.AuthorName) && peerType != TgApi.PeerUser)
                    vm.AuthorName = TgSession.GetUserName(vm.FromId);
                list.Add(vm);
            }

            var byId = new Dictionary<long, MessageItemViewModel>();
            foreach (var m in list)
                if (!byId.ContainsKey(m.Id)) byId[m.Id] = m;

            foreach (var m in list)
            {
                if (m.ReplyToMsgId <= 0) continue;
                MessageItemViewModel target;
                if (byId.TryGetValue(m.ReplyToMsgId, out target))
                {
                    m.ReplyAuthor = target.IsOutgoing ? "You" : (target.AuthorName ?? TgSession.GetUserName(target.FromId));
                    m.ReplyText = !string.IsNullOrEmpty(target.Text) ? target.Text : (target.HasPhoto ? "[Photo]" : "[Message]");
                }
                else if (!string.IsNullOrEmpty(m.ReplyQuoteText))
                {
                    m.ReplyAuthor = "";
                    m.ReplyText = m.ReplyQuoteText;
                }
                else
                {
                    m.ReplyAuthor = "";
                    m.ReplyText = "Earlier message";
                }
            }

            list.Reverse(); // oldest first
            return list;
        }

        // Official sponsored messages for a public channel. Empty for other chats or on any error.
        public async Task<List<MessageItemViewModel>> GetSponsoredAsync(long peerId, long accessHash, int peerType)
        {
            if (peerType != TgApi.PeerChannel || accessHash == 0) return new List<MessageItemViewModel>();
            try
            {
                var result = await _rpcEngine.CallObjAsync(Tl.New("messages.getSponsoredMessages",
                    "peer", TgApi.InputPeer(peerId, accessHash, peerType)), 10000);
                return MapSponsored(result);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[MessagesService] sponsored: " + ex.Message);
                return new List<MessageItemViewModel>();
            }
        }

        public static List<MessageItemViewModel> MapSponsored(TlObject result)
        {
            var list = new List<MessageItemViewModel>();
            if (result == null || !result.Is("messages.sponsoredMessages")) return list;
            foreach (var s in result.Objs("messages"))
            {
                string text = s.Str("message");
                string info = s.Str("sponsor_info");
                if (!string.IsNullOrEmpty(s.Str("additional_info"))) info = (info.Length > 0 ? info + "\n" : "") + s.Str("additional_info");
                list.Add(new MessageItemViewModel
                {
                    Id = 0,
                    AuthorName = s.Flag("recommended") ? "Recommended" : "Sponsored",
                    SponsorTitle = s.Str("title"),
                    SponsorButton = s.Str("button_text"),
                    Text = text,
                    Date = DateTime.Now,
                    SponsoredRandomId = s.Bytes("random_id"),
                    SponsoredUrl = s.Str("url"),
                    SponsorInfo = info
                });
            }
            return list;
        }

        public async Task ViewSponsoredAsync(byte[] randomId)
        {
            try { await _rpcEngine.CallAsync(Tl.New("messages.viewSponsoredMessage", "random_id", randomId), 10000); }
            catch { }
        }

        public async Task ClickSponsoredAsync(byte[] randomId)
        {
            try { await _rpcEngine.CallAsync(Tl.New("messages.clickSponsoredMessage", "random_id", randomId), 10000); }
            catch { }
        }

        /// <summary>Sends text. silent: no notification sound for the others. scheduleUnix: deliver later (0 sends now).</summary>
        public async Task<long> SendMessageAsync(long peerId, long accessHash, int peerType, string text, int replyToMsgId = 0,
            bool silent = false, int scheduleUnix = 0)
        {
            long randomId = TgApi.RandomId();
            var call = Tl.New("messages.sendMessage",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "message", text ?? "",
                "random_id", randomId);
            TgApi.SetReplyTo(call, peerId, replyToMsgId);
            if (silent) call["silent"] = true;
            if (scheduleUnix > 0) call["schedule_date"] = scheduleUnix;
            await _rpcEngine.CallAsync(call);
            return randomId;
        }

        // ---------------- scheduled messages ----------------

        public async Task<List<MessageItemViewModel>> GetScheduledAsync(long peerId, long accessHash, int peerType)
        {
            var result = await _rpcEngine.CallObjAsync(Tl.New("messages.getScheduledHistory",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "hash", 0L));
            return MapHistory(result, peerType);
        }

        public async Task SendScheduledNowAsync(long peerId, long accessHash, int peerType, int id)
        {
            await _rpcEngine.CallAsync(Tl.New("messages.sendScheduledMessages",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "id", new List<object> { id }));
        }

        public async Task DeleteScheduledAsync(long peerId, long accessHash, int peerType, int id)
        {
            await _rpcEngine.CallAsync(Tl.New("messages.deleteScheduledMessages",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "id", new List<object> { id }));
        }

        public async Task EditMessageAsync(long peerId, long accessHash, int peerType, int messageId, string text)
        {
            await _rpcEngine.CallAsync(Tl.New("messages.editMessage",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "id", messageId, "message", text ?? ""));
        }

        /// <summary>Sets this account's reaction on a message (null removes it). Returns the message's new reactions, or null.</summary>
        public async Task<TlObject> SendReactionAsync(long peerId, long accessHash, int peerType, int messageId, string emoticon)
        {
            var call = Tl.New("messages.sendReaction",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "msg_id", messageId);
            call["reaction"] = string.IsNullOrEmpty(emoticon)
                ? new List<object>()
                : new List<object> { Tl.New("reactionEmoji", "emoticon", emoticon) };
            if (!string.IsNullOrEmpty(emoticon)) call["add_to_recent"] = true;
            var result = await _rpcEngine.CallObjAsync(call);
            TlObject found;
            return ReactionsIn(result).TryGetValue(messageId, out found) ? found : null;
        }

        static string _quickReaction;
        public static void ForgetAccount() { _quickReaction = null; }

        /// <summary>The account's quick reaction (double tap), from Telegram's config; a thumbs up if it has none.</summary>
        public async Task<string> GetQuickReactionAsync()
        {
            if (_quickReaction != null) return _quickReaction;
            string quick = "\U0001F44D";
            try
            {
                var config = await _rpcEngine.CallObjAsync(Tl.New("help.getConfig"));
                var r = config != null ? config.Obj("reactions_default") : null;
                if (r != null && r.Is("reactionEmoji")) quick = r.Str("emoticon");
            }
            catch { }
            return _quickReaction = quick;
        }

        /// <summary>Current reactions of these messages. Telegram doesn't push every change, so open chats ask now and then.</summary>
        public async Task<Dictionary<int, TlObject>> GetReactionsAsync(long peerId, long accessHash, int peerType, List<int> ids)
        {
            if (ids == null || ids.Count == 0) return new Dictionary<int, TlObject>();
            var list = new List<object>();
            foreach (int id in ids) list.Add(id);
            var result = await _rpcEngine.CallObjAsync(Tl.New("messages.getMessagesReactions",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "id", list));
            return ReactionsIn(result);
        }

        /// <summary>Message id to reactions, from reaction updates and edited messages in an Updates answer.</summary>
        public static Dictionary<int, TlObject> ReactionsIn(TlObject updates)
        {
            var map = new Dictionary<int, TlObject>();
            if (updates == null) return map;
            var list = new List<TlObject>(updates.Objs("updates"));
            var single = updates.Obj("update");
            if (single != null) list.Add(single);
            foreach (var u in list)
            {
                if (u.Is("updateMessageReactions")) map[u.Int("msg_id")] = u.Obj("reactions") ?? Tl.New("messageReactions", "results", new List<object>());
                else if (u.Is("updateEditMessage") || u.Is("updateEditChannelMessage"))
                {
                    var m = u.Obj("message");
                    if (m != null) map[m.Int("id")] = m.Obj("reactions") ?? Tl.New("messageReactions", "results", new List<object>());
                }
            }
            return map;
        }

        /// <summary>Votes in a poll (no options takes the vote back). Returns the poll's new results, or null.</summary>
        public async Task<TlObject> VoteAsync(long peerId, long accessHash, int peerType, int messageId, IEnumerable<byte[]> options)
        {
            var list = new List<object>();
            if (options != null) foreach (var o in options) list.Add(o);
            var result = await _rpcEngine.CallObjAsync(Tl.New("messages.sendVote",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "msg_id", messageId, "options", list));
            if (result == null) return null;
            foreach (var u in result.Objs("updates"))
                if (u.Is("updateMessagePoll")) return u;
            return null;
        }

        public async Task SendLocationAsync(long peerId, long accessHash, int peerType, double lat, double lon)
        {
            await _rpcEngine.CallAsync(TgApi.InTopic(peerId, Tl.New("messages.sendMedia",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "media", Tl.New("inputMediaGeoPoint", "geo_point", Tl.New("inputGeoPoint", "lat", lat, "long", lon)),
                "message", "", "random_id", TgApi.RandomId())));
        }

        public async Task SetMessagePinnedAsync(long peerId, long accessHash, int peerType, int messageId, bool pinned)
        {
            var call = Tl.New("messages.updatePinnedMessage",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "id", messageId);
            if (!pinned) call["unpin"] = true;
            await _rpcEngine.CallAsync(call);
        }

        /// <summary>Keeps unsent text on Telegram so every device shows it; empty text clears it.</summary>
        public async Task SaveDraftAsync(long peerId, long accessHash, int peerType, string text)
        {
            try
            {
                await _rpcEngine.CallAsync(Tl.New("messages.saveDraft",
                    "peer", TgApi.InputPeer(peerId, accessHash, peerType), "message", text ?? ""), 8000);
            }
            catch (Exception ex) { Debug.WriteLine("[MessagesService] draft: " + ex.Message); }
        }

        /// <summary>Messages in one chat that contain the text, newest last.</summary>
        public async Task<List<MessageItemViewModel>> SearchAsync(long peerId, long accessHash, int peerType, string query, int limit = 50)
        {
            var result = await _rpcEngine.CallObjAsync(Tl.New("messages.search",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "q", query ?? "", "filter", Tl.New("inputMessagesFilterEmpty"),
                "min_date", 0, "max_date", 0, "offset_id", 0, "add_offset", 0, "limit", limit,
                "max_id", 0, "min_id", 0, "hash", 0L));
            return MapHistory(result, peerType);
        }

        public async Task SetTypingAsync(long peerId, long accessHash, int peerType)
        {
            try
            {
                var call = Tl.New("messages.setTyping",
                    "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                    "action", Tl.New("sendMessageTypingAction"));
                await _rpcEngine.CallAsync(call, 5000);
            }
            catch { }
        }

        /// <summary>Tells Telegram a disappearing photo or video was opened, which starts its timer.</summary>
        public async Task ReadContentsAsync(long peerId, long accessHash, int peerType, int messageId)
        {
            var ids = new List<object> { messageId };
            var call = TgApi.IsChannelPeer(peerType, accessHash)
                ? Tl.New("channels.readMessageContents", "channel", TgApi.InputChannel(peerId, accessHash), "id", ids)
                : Tl.New("messages.readMessageContents", "id", ids);
            await _rpcEngine.CallAsync(call, 15000);
        }

        public async Task DeleteMessagesAsync(long peerId, long accessHash, int peerType, int messageId, bool revoke = true)
        {
            var ids = new List<object> { messageId };
            TlObject call;
            if (TgApi.IsChannelPeer(peerType, accessHash))
                call = Tl.New("channels.deleteMessages", "channel", TgApi.InputChannel(peerId, accessHash), "id", ids);
            else
            {
                call = Tl.New("messages.deleteMessages", "id", ids);
                if (revoke) call["revoke"] = true;
            }
            Debug.WriteLine(string.Format("[MessagesService] delete {0} in {1}", messageId, peerId));
            await _rpcEngine.CallAsync(call, 10000);
        }

        public async Task ForwardMessagesAsync(long fromPeerId, long fromAccessHash, int fromPeerType, long toPeerId, long toAccessHash, int toPeerType, int messageId)
        {
            var call = Tl.New("messages.forwardMessages",
                "from_peer", TgApi.InputPeer(fromPeerId, fromAccessHash, fromPeerType),
                "id", new List<object> { messageId },
                "random_id", new List<object> { TgApi.RandomId() },
                "to_peer", TgApi.InputPeer(toPeerId, toAccessHash, toPeerType));
            await _rpcEngine.CallAsync(call, 15000);
        }
    }
}
