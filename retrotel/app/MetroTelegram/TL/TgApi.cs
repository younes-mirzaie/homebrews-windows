using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MetroTelegram.ViewModels;

namespace MetroTelegram.TL
{
    // Shared helpers for talking to Telegram through the schema-driven TL layer (Tl.cs).
    // Every service builds its calls with Tl.New(...) and reads results as TlObject trees,
    // so a new API layer only needs a fresh schema/api.tl and tools/gen-tl.py run.
    // One formatting run of a message (bold, link, mention...). Offsets are UTF-16 units, like C# strings.
    public class TextSpan
    {
        public int Offset { get; set; }
        public int Length { get; set; }
        public string Kind { get; set; }   // bold italic underline strike code pre url textUrl mention mentionName hashtag email phone spoiler quote
        public string Url { get; set; }    // textUrl
        public long UserId { get; set; }   // mentionName
    }

    public static class TgApi
    {
        /// <summary>The signed-in user's id; chats with it are Saved Messages (inputPeerSelf).</summary>
        public static long SelfId { get; set; }

        // ---------- forum topics ----------

        /// <summary>The topic open in the chat page (peer and topic id), so sends from there land in it. 0 when none.</summary>
        public static long TopicPeerId { get; set; }
        public static int TopicId { get; set; }

        public static TlObject InTopic(long peerId, TlObject call) { SetReplyTo(call, peerId, 0); return call; }

        /// <summary>Sets reply_to on a send call: a reply, the open topic, or both.</summary>
        public static void SetReplyTo(TlObject call, long peerId, int replyToMsgId)
        {
            int topic = TopicId > 1 && Math.Abs(TopicPeerId) == Math.Abs(peerId) ? TopicId : 0;
            if (replyToMsgId <= 0 && topic == 0) return;
            var r = Tl.New("inputReplyToMessage", "reply_to_msg_id", replyToMsgId > 0 ? replyToMsgId : topic);
            if (topic != 0) r["top_msg_id"] = topic;
            call["reply_to"] = r;
        }

        private static readonly Random _random = new Random();
        private static readonly object _randomLock = new object();

        public const int PeerUser = 1, PeerChat = 2, PeerChannel = 3;

        // ---------- calls ----------

        public static async Task<object> CallAsync(this TelegramRpcEngine engine, TlObject call, int timeoutMs = 25000, bool wrapInitConnection = false)
        {
            byte[] query = Tl.Serialize(call);
            byte[] response = await engine.SendRpcQueryAsync(query, wrapInitConnection, timeoutMs);
            return Tl.DeserializeResult(response, call);
        }

        public static async Task<TlObject> CallObjAsync(this TelegramRpcEngine engine, TlObject call, int timeoutMs = 25000, bool wrapInitConnection = false)
        {
            return await CallAsync(engine, call, timeoutMs, wrapInitConnection) as TlObject;
        }

        public static long RandomId()
        {
            byte[] b = new byte[8];
            lock (_randomLock) _random.NextBytes(b);
            return BitConverter.ToInt64(b, 0);
        }

        // ---------- input peers ----------

        public static TlObject InputPeer(long peerId, long accessHash, int peerType)
        {
            long rawId = Math.Abs(peerId);
            if (peerType == PeerUser && SelfId != 0 && rawId == SelfId)
                return Tl.New("inputPeerSelf");
            if (peerType == PeerUser)
                return Tl.New("inputPeerUser", "user_id", rawId, "access_hash", accessHash);
            if (peerType == PeerChat && accessHash == 0)
                return Tl.New("inputPeerChat", "chat_id", rawId);
            return Tl.New("inputPeerChannel", "channel_id", rawId, "access_hash", accessHash);
        }

        public static TlObject InputChannel(long peerId, long accessHash)
        {
            return Tl.New("inputChannel", "channel_id", Math.Abs(peerId), "access_hash", accessHash);
        }

        public static TlObject InputUser(long userId, long accessHash)
        {
            return Tl.New("inputUser", "user_id", Math.Abs(userId), "access_hash", accessHash);
        }

        public static bool IsChannelPeer(int peerType, long accessHash)
        {
            return peerType == PeerChannel || (peerType == PeerChat && accessHash != 0);
        }

        // ---------- peers ----------

        public static long PeerId(TlObject peer, out int peerType)
        {
            peerType = PeerUser;
            if (peer == null) return 0;
            if (peer.Is("peerUser")) { peerType = PeerUser; return peer.Long("user_id"); }
            if (peer.Is("peerChat")) { peerType = PeerChat; return peer.Long("chat_id"); }
            if (peer.Is("peerChannel")) { peerType = PeerChannel; return peer.Long("channel_id"); }
            return 0;
        }

        public static long PeerId(TlObject peer)
        {
            int t;
            return PeerId(peer, out t);
        }

        /// <summary>A textWithEntities with no formatting.</summary>
        public static TlObject PlainText(string text)
        {
            return Tl.New("textWithEntities", "text", text ?? "", "entities", new List<object>());
        }

        static readonly Dictionary<long, long[]> Photos = new Dictionary<long, long[]>();

        /// <summary>The access hash and profile photo id last seen for a user, or false.</summary>
        public static bool TryGetPhoto(long userId, out long accessHash, out long photoId)
        {
            long[] v;
            lock (Photos) Photos.TryGetValue(userId, out v);
            accessHash = v != null ? v[0] : 0;
            photoId = v != null ? v[1] : 0;
            return v != null;
        }

        public static PeerInfo UserInfo(TlObject user)
        {
            if (user == null || !user.Is("user")) return null;
            string name = (user.Str("first_name") + " " + user.Str("last_name")).Trim();
            if (user.Flag("deleted") && name.Length == 0) name = "Deleted account";
            if (name.Length == 0) name = user.Str("username");
            if (name.Length == 0) name = "User " + user.Long("id");
            RememberColor(user);
            var photo = user.Obj("photo");
            if (photo != null && photo.Long("photo_id") != 0)
                lock (Photos) Photos[user.Long("id")] = new[] { user.Long("access_hash"), photo.Long("photo_id") };
            return new PeerInfo
            {
                Id = user.Long("id"),
                AccessHash = user.Long("access_hash"),
                PhotoId = photo != null ? photo.Long("photo_id") : 0,
                Title = name,
                Initials = Initials(name),
                IsChannel = false,
                IsGroup = false,
                IsContact = user.Flag("contact"),
                IsBot = user.Flag("bot"),
                Username = user.Str("username")
            };
        }

        static void RememberColor(TlObject peer)
        {
            var color = peer.Obj("color");
            if (color != null && color.Is("peerColor") && color.Has("color"))
                MetroTelegram.ViewModels.PeerColors.Remember(peer.Long("id"), color.Int("color"));
        }

        public static PeerInfo ChatInfo(TlObject chat)
        {
            if (chat == null) return null;
            if (!(chat.Is("chat") || chat.Is("chatForbidden") || chat.Is("channel") || chat.Is("channelForbidden"))) return null;
            bool isChannel = chat.Is("channel") || chat.Is("channelForbidden");
            bool broadcast = isChannel && chat.Flag("broadcast");
            string title = chat.Str("title");
            var photo = chat.Obj("photo");
            RememberColor(chat);
            return new PeerInfo
            {
                Id = chat.Long("id"),
                AccessHash = chat.Long("access_hash"),
                PhotoId = photo != null ? photo.Long("photo_id") : 0,
                Title = title,
                Initials = Initials(title),
                IsChannel = broadcast,
                IsGroup = !broadcast,
                IsForum = chat.Flag("forum"),
                IsCreator = chat.Flag("creator"),
                CanManage = chat.Flag("creator") || chat.Has("admin_rights")
            };
        }

        // Indexes users and chats from any result (dialogs, history, updates). Chats and channels are
        // stored by id and by -id because older code keys groups by negative ids.
        public static Dictionary<long, PeerInfo> IndexPeers(TlObject container)
        {
            var peers = new Dictionary<long, PeerInfo>();
            if (container == null) return peers;
            foreach (var u in container.Objs("users"))
            {
                var info = UserInfo(u);
                if (info == null || info.Id == 0) continue;
                peers[info.Id] = info;
                TgSession.CacheUser(info.Id, info.Title);
                if (info.AccessHash != 0) TgSession.CacheAccessHash(info.Id, info.AccessHash);
            }
            foreach (var c in container.Objs("chats"))
            {
                var info = ChatInfo(c);
                if (info == null || info.Id == 0) continue;
                peers[info.Id] = info;
                peers[-info.Id] = info;
                if (info.AccessHash != 0) TgSession.CacheAccessHash(info.Id, info.AccessHash);
            }
            return peers;
        }

        public static PeerInfo Find(Dictionary<long, PeerInfo> peers, long id)
        {
            PeerInfo p;
            if (peers.TryGetValue(id, out p)) return p;
            if (peers.TryGetValue(Math.Abs(id), out p)) return p;
            return null;
        }

        // ---------- messages ----------

        public static string MediaLabel(TlObject media)
        {
            if (media == null) return null;
            switch (media.Name)
            {
                case "messageMediaEmpty": return null;
                case "messageMediaPhoto": return "[Photo]";
                case "messageMediaGeo":
                case "messageMediaGeoLive":
                case "messageMediaVenue": return "[Location]";
                case "messageMediaContact":
                    string who = (media.Str("first_name") + " " + media.Str("last_name")).Trim();
                    string phone = media.Str("phone_number");
                    if (phone.Length > 0 && !phone.StartsWith("+")) phone = "+" + phone;
                    return "[Contact] " + (who.Length > 0 ? who : "") + (who.Length > 0 && phone.Length > 0 ? ", " : "") + phone;
                case "messageMediaPoll": return "[Poll]";
                case "messageMediaDice": return "[Dice]";
                case "messageMediaGame": return "[Game]";
                case "messageMediaInvoice": return "[Invoice]";
                case "messageMediaStory": return "[Story]";
                case "messageMediaGiveaway":
                case "messageMediaGiveawayResults": return "[Giveaway]";
                case "messageMediaPaidMedia": return "[Paid media]";
                case "messageMediaToDo": return "[Checklist]";
                case "messageMediaWebPage": return null; // link preview, text already has the link
                case "messageMediaDocument": return DocumentLabel(media.Obj("document"));
                default: return "[Attachment]";
            }
        }

        private static string DocumentLabel(TlObject doc)
        {
            if (doc == null || !doc.Is("document")) return "[File]";
            foreach (var a in doc.Objs("attributes"))
            {
                switch (a.Name)
                {
                    case "documentAttributeSticker": return string.IsNullOrEmpty(a.Str("alt")) ? "[Sticker]" : a.Str("alt") + " [Sticker]";
                    case "documentAttributeAnimated": return "[GIF]";
                    case "documentAttributeAudio": return a.Flag("voice") ? "[Voice message]" : "[Music]";
                    case "documentAttributeVideo": return a.Flag("round_message") ? "[Video message]" : "[Video]";
                }
            }
            foreach (var a in doc.Objs("attributes"))
                if (a.Is("documentAttributeFilename")) return "[File] " + a.Str("file_name");
            return "[File]";
        }

        public static string ServiceText(TlObject action)
        {
            if (action == null) return "[Service message]";
            switch (action.Name)
            {
                case "messageActionChatCreate": return "Group created";
                case "messageActionChannelCreate": return "Channel created";
                case "messageActionChatEditTitle": return "Title changed to " + action.Str("title");
                case "messageActionChatEditPhoto": return "Photo changed";
                case "messageActionChatDeletePhoto": return "Photo removed";
                case "messageActionChatAddUser": return "Member joined";
                case "messageActionChatJoinedByLink":
                case "messageActionChatJoinedByRequest": return "Member joined by link";
                case "messageActionChatDeleteUser": return "Member left";
                case "messageActionPinMessage": return "Message pinned";
                case "messageActionPhoneCall": return "Call";
                case "messageActionScreenshotTaken": return "Screenshot taken";
                case "messageActionContactSignUp": return "Joined Telegram";
                case "messageActionHistoryClear": return "History cleared";
                case "messageActionGroupCall": return "Voice chat";
                case "messageActionChatMigrateTo":
                case "messageActionChannelMigrateFrom": return "Group upgraded";
                default: return "[Service message]";
            }
        }

        public static int ToUnix(DateTime utc)
        {
            return (int)(utc.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        public static DateTime FromUnix(int unix)
        {
            if (unix <= 1000000000) return DateTime.Now;
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(unix).ToLocalTime();
        }

        // Picks the best small and large photo sizes for a photo object.
        public static void PhotoSizes(TlObject photo, out string thumb, out string full)
        {
            thumb = "m";
            full = "x";
            if (photo == null) return;
            int bestFullW = 0;
            bool haveThumb = false;
            foreach (var s in photo.Objs("sizes"))
            {
                if (!(s.Is("photoSize") || s.Is("photoSizeProgressive"))) continue;
                string type = s.Str("type");
                int w = s.Int("w");
                if (!haveThumb && (type == "m" || type == "s")) { thumb = type; haveThumb = type == "m"; }
                if (w > bestFullW && w <= 1280) { bestFullW = w; full = type; }
            }
        }

        // Maps message / messageService / messageEmpty to the shared view model. Returns null for empty ones.
        public static MessageItemViewModel MapMessage(TlObject m, Dictionary<long, PeerInfo> peers)
        {
            if (m == null || m.Is("messageEmpty")) return null;

            var vm = new MessageItemViewModel
            {
                Id = m.Int("id"),
                FromId = PeerId(m.Obj("from_id")),
                Date = FromUnix(m.Int("date")),
                IsOutgoing = m.Flag("out")
            };

            // Saved Messages: everything is ours (right side) except what was forwarded from someone else,
            // which shows on the left under its original sender, as in official apps
            var fwd = m.Obj("fwd_from");
            if (fwd != null && SelfId != 0 && PeerId(m.Obj("peer_id")) == SelfId)
            {
                long orig = PeerId(fwd.Obj("from_id"));
                if (orig != SelfId)
                {
                    PeerInfo who = orig != 0 ? Find(peers, orig) : null;
                    string name = who != null && !string.IsNullOrEmpty(who.Title) ? who.Title : fwd.Str("from_name");
                    if (string.IsNullOrEmpty(name)) name = "Forwarded message";
                    vm.IsOutgoing = false;
                    vm.FromId = orig;
                    vm.AuthorName = name;
                    vm.AuthorInitials = Initials(name);
                }
                else vm.IsOutgoing = true;
            }

            var reply = m.Obj("reply_to");
            if (reply != null && reply.Is("messageReplyHeader"))
            {
                vm.ReplyToMsgId = reply.Int("reply_to_msg_id");
                if (reply.Flag("forum_topic"))
                {
                    // in a forum, a message in a topic "replies" to the topic; only a reply_to_top_id makes it a real reply
                    if (reply.Has("reply_to_top_id")) vm.TopicId = reply.Int("reply_to_top_id");
                    else { vm.TopicId = vm.ReplyToMsgId; vm.ReplyToMsgId = 0; }
                }
                if (reply.Has("quote_text")) vm.ReplyQuoteText = reply.Str("quote_text");
            }

            if (m.Is("messageService"))
            {
                vm.IsService = true;
                vm.Text = ServiceText(m.Obj("action"));
                return vm;
            }

            string text = m.Str("message");
            var media = m.Obj("media");
            // a paid post: once bought, its first photo or video shows like any other; until then, its price
            if (media != null && media.Is("messageMediaPaidMedia"))
            {
                vm.PaidStars = media.Long("stars_amount");
                TlObject inner = null;
                int count = 0;
                foreach (var x in media.Objs("extended_media"))
                {
                    count++;
                    if (inner == null && x.Is("messageExtendedMedia")) inner = x.Obj("media");
                }
                if (inner != null)
                {
                    vm.PaidUnlocked = true;
                    media = inner;
                }
                else
                {
                    vm.Entities = MapEntities(m, 0);
                    FinishMessage(m, vm, peers);
                    string what = count > 1 ? count + " photos or videos" : "A photo or video";
                    string label = "\u2B50 " + what + " for " + vm.PaidStars + " Stars." + (vm.IsOutgoing ? "" : " Tap to unlock.");
                    vm.Entities = ShiftEntities(vm.Entities, string.IsNullOrEmpty(text) ? 0 : label.Length + 1);
                    vm.Text = string.IsNullOrEmpty(text) ? label : label + "\n" + text;
                    return vm;
                }
            }
            // a photo or video that disappears: nothing shows in the chat until it is opened
            if (media != null && (media.Is("messageMediaPhoto") || media.Is("messageMediaDocument")) && media.Has("ttl_seconds"))
            {
                bool isVideo = media.Is("messageMediaDocument");
                var inner = new MessageItemViewModel();
                var photo = media.Obj("photo");
                if (photo != null && photo.Is("photo"))
                {
                    inner.PhotoId = photo.Long("id");
                    inner.PhotoAccessHash = photo.Long("access_hash");
                    inner.PhotoFileReference = photo.Bytes("file_reference");
                    string thumb, full;
                    PhotoSizes(photo, out thumb, out full);
                    inner.PhotoFullThumbSize = full ?? thumb;
                }
                if (isVideo && media.Obj("document") != null) MapDocument(media.Obj("document"), inner);
                bool gone = inner.PhotoId == 0 && inner.DocumentId == 0;
                vm.SecretTtl = media.Int("ttl_seconds");
                vm.SecretMedia = gone ? null : inner;
                vm.Entities = MapEntities(m, 0);
                FinishMessage(m, vm, peers);
                string what = isVideo ? "video" : "photo";
                string how = vm.SecretTtl >= 0x7FFFFFFF ? "Opens once" : "Shows for " + vm.SecretTtl + " seconds";
                vm.Text = gone ? "\U0001F525 Disappearing " + what + " (gone)"
                    : vm.IsOutgoing ? "\U0001F525 You sent a disappearing " + what + ". " + how + "."
                    : "\U0001F525 Disappearing " + what + ". " + how + ". Tap to open.";
                return vm;
            }
            if (media != null && media.Is("messageMediaPhoto"))
            {
                var photo = media.Obj("photo");
                if (photo != null && photo.Is("photo"))
                {
                    vm.PhotoId = photo.Long("id");
                    vm.PhotoAccessHash = photo.Long("access_hash");
                    vm.PhotoFileReference = photo.Bytes("file_reference");
                    string thumb, full;
                    PhotoSizes(photo, out thumb, out full);
                    vm.PhotoThumbSize = thumb;
                    vm.PhotoFullThumbSize = full;
                    foreach (var sz in photo.Objs("sizes"))
                        if (sz.Int("w") > vm.MediaWidth && sz.Has("h")) { vm.MediaWidth = sz.Int("w"); vm.MediaHeight = sz.Int("h"); }
                }
                vm.MediaSpoiler = media.Flag("spoiler");
            }
            else
            {
                string label = MediaLabel(media);
                int shift = 0;
                if (media != null && media.Is("messageMediaDocument"))
                {
                    MapDocument(media.Obj("document"), vm);
                    vm.MediaSpoiler = media.Flag("spoiler") && vm.IsVideo && !vm.IsSticker;
                }
                // a sticker shows as a picture; its emoji and "[Sticker]" stay as the fallback text
                if (vm.IsSticker)
                {
                    vm.StickerFallback = label;
                    label = null;
                }
                if (media != null && media.Is("messageMediaWebPage")) MapWebPage(media.Obj("webpage"), vm);
                if (media != null && media.Is("messageMediaPoll")) { ApplyPoll(media.Obj("poll"), media.Obj("results"), vm); label = null; }
                if (media != null && media.Is("messageMediaToDo")) { ApplyTodo(media, vm); label = null; }
                if (media != null && (media.Is("messageMediaGeo") || media.Is("messageMediaGeoLive") || media.Is("messageMediaVenue")))
                {
                    var geo = media.Obj("geo");
                    if (geo != null && geo.Is("geoPoint"))
                    {
                        vm.HasGeo = true;
                        vm.GeoLat = geo.Double("lat");
                        vm.GeoLong = geo.Double("long");
                        vm.GeoTitle = media.Is("messageMediaVenue") ? media.Str("title") : media.Is("messageMediaGeoLive") ? "Live location" : "Location";
                        vm.GeoAddress = media.Is("messageMediaVenue") ? media.Str("address") : null;
                        label = null;
                    }
                }
                // plain files, voice and previewed videos show only their row; the rest also keep a label
                bool ownRow = vm.HasDocument && label != null && (label.StartsWith("[File]") || vm.IsVoice || (vm.IsVideo && vm.DocumentThumb != null));
                if (label != null && !ownRow)
                {
                    shift = string.IsNullOrEmpty(text) ? 0 : label.Length + 1;
                    text = string.IsNullOrEmpty(text) ? label : label + " " + text;
                }
                vm.Entities = MapEntities(m, shift);
                vm.Text = text;
                FinishMessage(m, vm, peers);
                return vm;
            }
            vm.Entities = MapEntities(m, 0);
            vm.Text = text;
            FinishMessage(m, vm, peers);
            return vm;
        }

        static List<TextSpan> ShiftEntities(List<TextSpan> spans, int shift)
        {
            if (spans == null || shift == 0) return spans;
            foreach (var x in spans) x.Offset += shift;
            return spans;
        }

        static void FinishMessage(TlObject m, MessageItemViewModel vm, Dictionary<long, PeerInfo> peers)
        {
            vm.IsEdited = m.Has("edit_date") && !m.Flag("edit_hide");
            vm.IsPinned = m.Flag("pinned");
            vm.GroupedId = m.Long("grouped_id");
            ApplyReactions(m.Obj("reactions"), vm);
            ApplyMarkup(m.Obj("reply_markup"), vm);
            if (m.Has("via_bot_id") && peers != null)
            {
                var bot = Find(peers, m.Long("via_bot_id"));
                vm.ViaBotId = m.Long("via_bot_id");
                if (bot != null) vm.ViaBotAccessHash = bot.AccessHash;
                vm.ViaBot = bot == null ? "via a bot" : "via @" + (string.IsNullOrEmpty(bot.Username) ? bot.Title : bot.Username);
            }

            if (!vm.IsOutgoing && vm.FromId != 0 && peers != null)
            {
                var author = Find(peers, vm.FromId);
                if (author != null)
                {
                    vm.AuthorName = author.Title;
                    vm.AuthorAccessHash = author.AccessHash;
                    vm.AuthorPhotoId = author.PhotoId;
                    vm.AuthorInitials = author.Initials;
                }
            }
            else if (!vm.IsOutgoing && vm.FromId == 0 && m.Has("post_author"))
            {
                vm.AuthorName = m.Str("post_author");
            }
        }

        // ---------- bot buttons ----------

        /// <summary>Reads a message's reply_markup: inline buttons go under the message, a reply keyboard goes to the chat.</summary>
        public static void ApplyMarkup(TlObject markup, MessageItemViewModel vm)
        {
            vm.BotRows = null;
            vm.Keyboard = null;
            if (markup == null) return;
            if (markup.Is("replyInlineMarkup"))
            {
                vm.BotRows = MapRows(markup, vm, true);
                return;
            }
            if (markup.Is("replyKeyboardHide")) { vm.Keyboard = new BotKeyboard { Hide = true }; return; }
            if (markup.Is("replyKeyboardForceReply"))
            {
                vm.Keyboard = new BotKeyboard { ForceReply = true, Placeholder = markup.Str("placeholder") };
                return;
            }
            if (markup.Is("replyKeyboardMarkup"))
                vm.Keyboard = new BotKeyboard
                {
                    Rows = MapRows(markup, vm, false),
                    SingleUse = markup.Flag("single_use"),
                    Persistent = markup.Flag("persistent"),
                    Placeholder = markup.Str("placeholder")
                };
        }

        static List<BotButtonRow> MapRows(TlObject markup, MessageItemViewModel vm, bool inline)
        {
            var rows = new List<BotButtonRow>();
            foreach (var row in markup.Objs("rows"))
            {
                var buttons = new List<BotButton>();
                foreach (var b in row.Objs("buttons"))
                {
                    var button = MapButton(b, inline);
                    if (button == null) continue;
                    button.Owner = vm;
                    buttons.Add(button);
                }
                if (buttons.Count > 0) rows.Add(new BotButtonRow { Buttons = buttons });
            }
            return rows.Count > 0 ? rows : null;
        }

        public static BotButton MapButton(TlObject b, bool inline)
        {
            if (b == null) return null;
            var button = new BotButton { Text = b.Str("text") };
            var type = b.Obj("type");
            if (type == null) { button.Kind = inline ? "disabled" : "text"; return button; }
            switch (type.Name)
            {
                // reply keyboard
                case "buttonTypeDefault": button.Kind = "text"; break;
                case "buttonTypeRequestPhone": button.Kind = "phone"; break;
                case "buttonTypeRequestGeoLocation": button.Kind = "location"; break;
                case "buttonTypeRequestPoll": button.Kind = "poll"; break;
                case "buttonTypeRequestPeer": case "inputButtonTypeRequestPeer": button.Kind = "peer"; break;
                case "buttonTypeSimpleWebView": button.Kind = "webview"; button.Url = type.Str("url"); break;
                // inline buttons
                case "inlineButtonTypeUrl": button.Kind = "url"; button.Url = type.Str("url"); break;
                case "inlineButtonTypeUrlAuth": case "inputInlineButtonTypeUrlAuth": button.Kind = "login"; button.Url = type.Str("url"); break;
                case "inlineButtonTypeWebView": button.Kind = "webview"; button.Url = type.Str("url"); break;
                case "inlineButtonTypeCallback":
                    button.Kind = type.Flag("requires_password") ? "password" : "callback";
                    button.Data = type.Bytes("data");
                    break;
                case "inlineButtonTypeGame": button.Kind = "game"; break;
                case "inlineButtonTypeBuy": button.Kind = "buy"; break;
                case "inlineButtonTypeSwitchInline":
                    button.Kind = "switch";
                    button.Query = type.Str("query");
                    button.SamePeer = type.Flag("same_peer");
                    break;
                case "inlineButtonTypeUserProfile": button.Kind = "profile"; button.UserId = type.Long("user_id"); break;
                case "inlineButtonTypeCopy": button.Kind = "copy"; button.Query = type.Str("copy_text"); break;
                default: button.Kind = inline ? "disabled" : "text"; break;
            }
            return button;
        }

        // ---------- reactions ----------

        /// <summary>Fills ReactionsText ("👍 3  ❤ 1") and MyReaction from a messageReactions object.</summary>
        public static void ApplyReactions(TlObject reactions, MessageItemViewModel vm)
        {
            string text, mine;
            MapReactions(reactions, out text, out mine);
            vm.MyReaction = mine;
            var chips = MapReactionChips(reactions);
            // the open chat re-reads reactions every few seconds; keep the same chips (and their pictures) when nothing changed
            if (ChipsKey(chips) != ChipsKey(vm.ReactionChips)) vm.ReactionChips = chips;
            vm.ReactionsText = text;
        }

        /// <summary>
        /// One chip per reaction. Like Telegram's apps, a chip shows the faces of who reacted while
        /// Telegram lists all of them (up to 3); past that, or in channels, it shows the count.
        /// </summary>
        static string ChipsKey(List<ReactionChip> chips)
        {
            if (chips == null) return "";
            var parts = new List<string>();
            foreach (var c in chips)
            {
                var ids = new List<string>();
                foreach (var f in c.Faces) ids.Add(f.UserId.ToString());
                parts.Add(c.Label + ":" + c.Count + ":" + c.Mine + ":" + string.Join(",", ids));
            }
            return string.Join("|", parts);
        }

        public static List<ReactionChip> MapReactionChips(TlObject reactions)
        {
            if (reactions == null) return null;
            var recent = reactions.Objs("recent_reactions");
            var chips = new List<ReactionChip>();
            foreach (var r in reactions.Objs("results"))
            {
                var reaction = r.Obj("reaction");
                string label = ReactionLabel(reaction);
                if (label == null) continue;
                int count = r.Int("count");
                var who = new List<long>();
                foreach (var p in recent)
                {
                    var pr = p.Obj("reaction");
                    if (pr == null || ReactionLabel(pr) != label || pr.Name != reaction.Name) continue;
                    var peer = p.Obj("peer_id");
                    long id = peer != null && peer.Is("peerUser") ? peer.Long("user_id") : 0;
                    if (p.Flag("my") && id == 0) id = SelfId;
                    if (id != 0 && !who.Contains(id)) who.Add(id);
                }
                var chip = new ReactionChip { Label = label, Count = count, Mine = r.Has("chosen_order") };
                if (count <= 3 && who.Count == count && !reaction.Is("reactionPaid"))
                    foreach (var id in who) chip.Faces.Add(new ReactionFace { UserId = id, Initials = Initials(TgSession.GetUserName(id)) });
                chips.Add(chip);
            }
            return chips.Count > 0 ? chips : null;
        }

        public static void MapReactions(TlObject reactions, out string text, out string mine)
        {
            text = null;
            mine = null;
            if (reactions == null) return;
            var parts = new List<string>();
            foreach (var r in reactions.Objs("results"))
            {
                var reaction = r.Obj("reaction");
                string label = ReactionLabel(reaction);
                if (label == null) continue;
                if (r.Has("chosen_order") && reaction.Is("reactionEmoji")) mine = label;
                parts.Add(label + " " + r.Int("count"));
            }
            text = parts.Count > 0 ? string.Join("   ", parts) : null;
        }

        static string ReactionLabel(TlObject reaction)
        {
            if (reaction == null) return null;
            if (reaction.Is("reactionEmoji")) return reaction.Str("emoticon");
            if (reaction.Is("reactionPaid")) return "\u2B50";          // star
            if (reaction.Is("reactionCustomEmoji")) return "\u2726";   // custom emoji can't be drawn here
            return null;
        }

        public static List<TextSpan> MapEntities(TlObject m, int shift)
        {
            var list = new List<TextSpan>();
            foreach (var e in m.Objs("entities"))
            {
                string kind = EntityKind(e.Name);
                if (kind == null) continue;
                list.Add(new TextSpan
                {
                    Offset = e.Int("offset") + shift,
                    Length = e.Int("length"),
                    Kind = kind,
                    Url = e.Has("url") ? e.Str("url") : null,
                    UserId = e.Long("user_id")
                });
            }
            return list.Count > 0 ? list : null;
        }

        static string EntityKind(string name)
        {
            switch (name)
            {
                case "messageEntityBold": return "bold";
                case "messageEntityItalic": return "italic";
                case "messageEntityUnderline": return "underline";
                case "messageEntityStrike": return "strike";
                case "messageEntityCode": return "code";
                case "messageEntityPre": return "pre";
                case "messageEntityUrl": return "url";
                case "messageEntityTextUrl": return "textUrl";
                case "messageEntityMention": return "mention";
                case "messageEntityBotCommand": return "botCommand";
                case "messageEntityMentionName": return "mentionName";
                case "messageEntityHashtag":
                case "messageEntityCashtag": return "hashtag";
                case "messageEntityEmail": return "email";
                case "messageEntityPhone": return "phone";
                case "messageEntitySpoiler": return "spoiler";
                case "messageEntityBlockquote": return "quote";
                default: return null;
            }
        }

        public static void MapDocument(TlObject doc, MessageItemViewModel vm)
        {
            if (doc == null || !doc.Is("document")) return;
            vm.DocumentId = doc.Long("id");
            vm.DocumentAccessHash = doc.Long("access_hash");
            vm.DocumentFileReference = doc.Bytes("file_reference");
            vm.DocumentMime = doc.Str("mime_type");
            vm.DocumentSize = doc.Long("size");
            string label = DocumentLabel(doc);
            string name = null;
            foreach (var a in doc.Objs("attributes"))
            {
                if (a.Is("documentAttributeFilename")) name = a.Str("file_name");
                if (a.Is("documentAttributeAudio") && a.Flag("voice"))
                {
                    vm.IsVoice = true;
                    vm.VoiceSeconds = a.Int("duration");
                }
                if (a.Is("documentAttributeVideo"))
                {
                    vm.IsVideo = true;
                    vm.VideoSeconds = (int)Math.Round(a.Double("duration"));
                    vm.IsRound = a.Flag("round_message");
                    vm.MediaWidth = a.Int("w");
                    vm.MediaHeight = a.Int("h");
                    // a video without sound loops in the chat like a GIF, as Telegram's apps do
                    if (a.Flag("nosound") && !vm.IsRound) vm.IsGif = true;
                }
                if (a.Is("documentAttributeAnimated")) vm.IsGif = true;
                if (a.Is("documentAttributeSticker")) vm.IsSticker = true;
            }
            if (vm.IsSticker) { vm.IsVideo = vm.IsGif = false; vm.IsVoice = false; }
            if (vm.IsGif) vm.IsVideo = true;
            // static stickers are small WebP files shown whole; animated and video ones show their WebP preview
            if (vm.IsSticker && vm.DocumentMime != "image/webp") vm.DocumentThumb = ThumbType(doc);
            if (vm.IsVideo) vm.DocumentThumb = ThumbType(doc);
            vm.DocumentName = !string.IsNullOrEmpty(name) ? name : label.Trim('[', ']');
        }

        // ---------- polls ----------

        /// <summary>Fills the poll fields; results may be partial (min), so a null keeps what the poll had.</summary>
        /// <summary>A checklist, shown with the poll layout: items in order, done ones marked.</summary>
        public static void ApplyTodo(TlObject media, MessageItemViewModel vm)
        {
            var todo = media.Obj("todo");
            if (todo == null) return;
            var done = new HashSet<int>();
            foreach (var c in media.Objs("completions")) done.Add(c.Int("id"));
            vm.IsTodo = true;
            vm.TodoOthersCanComplete = todo.Flag("others_can_complete");
            var title = todo.Obj("title");
            vm.PollQuestion = title != null ? title.Str("text") : "Checklist";
            var options = new List<PollOption>();
            foreach (var item in todo.Objs("list"))
            {
                var t = item.Obj("title");
                int id = item.Int("id");
                options.Add(new PollOption { Text = t != null ? t.Str("text") : "", TodoId = id, Chosen = done.Contains(id) });
            }
            vm.PollOptions = options;
            vm.RefreshPoll();
        }

        public static void ApplyPoll(TlObject poll, TlObject results, MessageItemViewModel vm)
        {
            if (poll != null && poll.Is("poll"))
            {
                vm.PollId = poll.Long("id");
                var q = poll.Obj("question");
                vm.PollQuestion = q != null ? q.Str("text") : "";
                vm.PollClosed = poll.Flag("closed");
                vm.PollMultiple = poll.Flag("multiple_choice");
                vm.PollQuiz = poll.Flag("quiz");
                var options = new List<PollOption>();
                foreach (var a in poll.Objs("answers"))
                {
                    var t = a.Obj("text");
                    options.Add(new PollOption { Text = t != null ? t.Str("text") : "", Option = a.Bytes("option") });
                }
                vm.PollOptions = options;
            }
            if (results == null || vm.PollOptions == null) { if (vm.PollOptions != null) vm.RefreshPoll(); return; }
            if (results.Has("total_voters")) vm.PollTotal = results.Int("total_voters");
            if (results.Has("results"))
            {
                foreach (var r in results.Objs("results"))
                {
                    byte[] key = r.Bytes("option");
                    foreach (var o in vm.PollOptions)
                        if (SameBytes(o.Option, key))
                        {
                            o.Chosen = r.Flag("chosen");
                            o.Correct = r.Flag("correct");
                            o.Voters = r.Int("voters");
                        }
                }
            }
            vm.RefreshPoll();
        }

        static bool SameBytes(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>The largest JPEG preview of a document up to 320 px, or null.</summary>
        static string ThumbType(TlObject doc)
        {
            string best = null;
            int bestW = 0;
            foreach (var s in doc.Objs("thumbs"))
            {
                if (!(s.Is("photoSize") || s.Is("photoSizeProgressive"))) continue;
                int w = s.Int("w");
                if (w > bestW && w <= 400) { bestW = w; best = s.Str("type"); }
            }
            return best;
        }

        static void MapWebPage(TlObject page, MessageItemViewModel vm)
        {
            if (page == null || !page.Is("webPage")) return;
            vm.LinkSite = page.Str("site_name");
            vm.LinkTitle = page.Str("title");
            vm.LinkDescription = page.Str("description");
            vm.LinkUrl = page.Str("url");
        }

        public static string SizeText(long bytes)
        {
            if (bytes <= 0) return "";
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024) + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.0") + " MB";
        }

        // One-line preview for the chat list.
        public static string Preview(TlObject m)
        {
            if (m == null || m.Is("messageEmpty")) return "";
            if (m.Is("messageService")) return ServiceText(m.Obj("action"));
            string text = m.Str("message");
            string label = MediaLabel(m.Obj("media"));
            if (label != null) text = string.IsNullOrEmpty(text) ? label : label + " " + text;
            return text.Replace("\r", "").Replace("\n", " ").Trim();
        }

        public static string Initials(string title)
        {
            if (string.IsNullOrEmpty(title) || title.Trim().Length == 0) return "TG";
            string[] words = title.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 2) return (First(words[0]) + First(words[1])).ToUpper();
            string t = title.Trim();
            return (t.Length >= 2 ? t.Substring(0, 2) : t).ToUpper();
        }

        private static string First(string w)
        {
            // keep surrogate pairs (emoji) whole
            if (w.Length >= 2 && char.IsHighSurrogate(w[0])) return w.Substring(0, 2);
            return w.Substring(0, 1);
        }

        public static int ExtractDc(string message, int fallback)
        {
            int idx = message.LastIndexOf('_');
            int dc;
            if (idx >= 0 && idx < message.Length - 1 && int.TryParse(message.Substring(idx + 1).Trim(), out dc)) return dc;
            return fallback;
        }
    }
}
