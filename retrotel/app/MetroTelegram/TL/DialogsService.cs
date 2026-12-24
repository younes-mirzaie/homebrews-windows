using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using MetroTelegram.ViewModels;

namespace MetroTelegram.TL
{
    public class PeerInfo
    {
        public long Id { get; set; }
        public long AccessHash { get; set; }
        public long PhotoId { get; set; }
        public string Title { get; set; }
        public string Initials { get; set; }
        public bool IsChannel { get; set; }
        public bool IsGroup { get; set; }
    }

    public class DialogsService
    {
        private readonly TelegramRpcEngine _rpcEngine;

        public DialogsService(TelegramRpcEngine rpcEngine)
        {
            _rpcEngine = rpcEngine;
        }

        /// <summary>The chat list; folderId 1 is the archive.</summary>
        public async Task<List<ChatItemViewModel>> GetDialogsAsync(int limit = 30, int folderId = 0)
        {
            var call = Tl.New("messages.getDialogs",
                "offset_date", 0, "offset_id", 0, "offset_peer", Tl.New("inputPeerEmpty"),
                "limit", limit, "hash", 0L);
            if (folderId != 0) call["folder_id"] = folderId;
            var result = await _rpcEngine.CallObjAsync(call);
            return MapDialogs(result);
        }

        public static List<ChatItemViewModel> MapDialogs(TlObject result)
        {
            var list = new List<ChatItemViewModel>();
            if (result == null || result.Is("messages.dialogsNotModified")) return list;

            var peers = TgApi.IndexPeers(result);

            // top messages keyed by (peer, id): ids are only unique per channel
            var messages = new Dictionary<string, TlObject>();
            foreach (var m in result.Objs("messages"))
                messages[TgApi.PeerId(m.Obj("peer_id")) + ":" + m.Int("id")] = m;

            foreach (var d in result.Objs("dialogs"))
            {
                if (!d.Is("dialog")) continue; // archive folders are skipped for now

                int peerType;
                long peerId = TgApi.PeerId(d.Obj("peer"), out peerType);
                if (peerId == 0) continue;

                PeerInfo info = TgApi.Find(peers, peerId);
                TlObject top;
                messages.TryGetValue(peerId + ":" + d.Int("top_message"), out top);

                bool isSelf = peerType == TgApi.PeerUser && TgApi.SelfId != 0 && peerId == TgApi.SelfId;
                string title;
                if (isSelf) title = "Saved Messages";
                else if (info != null && !string.IsNullOrEmpty(info.Title)) title = info.Title;
                else if (peerType == TgApi.PeerChannel) title = "Channel";
                else if (peerType == TgApi.PeerChat) title = "Group";
                else title = "User " + peerId;

                int unread = d.Int("unread_count");
                if (unread < 0 || unread > 99999) unread = 0;

                list.Add(new ChatItemViewModel
                {
                    Id = peerId,
                    AccessHash = info != null ? info.AccessHash : 0,
                    PhotoId = info != null ? info.PhotoId : 0,
                    PeerType = peerType,
                    IsPinned = d.Flag("pinned"),
                    IsMuted = IsMuted(d.Obj("notify_settings")),
                    Title = title,
                    LastMessage = DraftText(d) != null ? "Draft: " + DraftText(d) : (top != null ? TgApi.Preview(top) : ""),
                    Draft = DraftText(d),
                    IsArchived = d.Int("folder_id") == 1,
                    IsSelf = isSelf,
                    Date = top != null ? TgApi.FromUnix(top.Int("date")) : DateTime.Now,
                    UnreadCount = unread,
                    AvatarInitials = isSelf ? "SM" : (info != null && !string.IsNullOrEmpty(info.Initials) ? info.Initials : TgApi.Initials(title)),
                    IsChannel = info != null ? info.IsChannel : peerType == TgApi.PeerChannel
                });
            }

            Debug.WriteLine(string.Format("[DialogsService] {0} chats", list.Count));
            return list;
        }

        /// <summary>Chats and people whose name matches, then messages that contain the text.</summary>
        public async Task<List<ChatItemViewModel>> SearchAsync(string query, int limit = 20)
        {
            var list = new List<ChatItemViewModel>();
            if (string.IsNullOrWhiteSpace(query)) return list;
            query = query.Trim();

            var found = await _rpcEngine.CallObjAsync(Tl.New("contacts.search", "q", query, "limit", limit));
            var seen = new HashSet<long>();
            if (found != null)
            {
                var peers = TgApi.IndexPeers(found);
                foreach (var p in found.Objs("my_results").Concat(found.Objs("results")))
                {
                    int t;
                    long id = TgApi.PeerId(p, out t);
                    if (id == 0 || !seen.Add(id)) continue;
                    list.Add(Row(id, t, TgApi.Find(peers, id), null));
                }
            }

            var msgs = await _rpcEngine.CallObjAsync(Tl.New("messages.searchGlobal",
                "q", query, "filter", Tl.New("inputMessagesFilterEmpty"),
                "min_date", 0, "max_date", 0, "offset_rate", 0, "offset_peer", Tl.New("inputPeerEmpty"),
                "offset_id", 0, "limit", limit));
            if (msgs != null)
            {
                var peers = TgApi.IndexPeers(msgs);
                foreach (var m in msgs.Objs("messages"))
                {
                    if (!m.Is("message")) continue;
                    int t;
                    long id = TgApi.PeerId(m.Obj("peer_id"), out t);
                    if (id == 0) continue;
                    list.Add(Row(id, t, TgApi.Find(peers, id), m));
                }
            }
            return list;
        }

        static ChatItemViewModel Row(long peerId, int peerType, PeerInfo info, TlObject message)
        {
            bool isSelf = peerType == TgApi.PeerUser && peerId == TgApi.SelfId && peerId != 0;
            string title = isSelf ? "Saved Messages" : (info != null && !string.IsNullOrEmpty(info.Title) ? info.Title : "Chat");
            return new ChatItemViewModel
            {
                Id = peerId,
                AccessHash = info != null ? info.AccessHash : 0,
                PhotoId = info != null ? info.PhotoId : 0,
                PeerType = peerType,
                Title = title,
                LastMessage = message != null ? TgApi.Preview(message) : (info != null && info.IsChannel ? "Channel" : info != null && info.IsGroup ? "Group" : ""),
                Date = message != null ? TgApi.FromUnix(message.Int("date")) : new DateTime(2000, 1, 1),
                AvatarInitials = isSelf ? "SM" : TgApi.Initials(title),
                IsChannel = info != null && info.IsChannel,
                IsSelf = isSelf
            };
        }

        static string DraftText(TlObject dialog)
        {
            var draft = dialog.Obj("draft");
            if (draft == null || !draft.Is("draftMessage")) return null;
            string t = draft.Str("message");
            return string.IsNullOrEmpty(t) ? null : t;
        }

        public async Task SetPinnedAsync(ChatItemViewModel chat, bool pinned)
        {
            var call = Tl.New("messages.toggleDialogPin",
                "peer", Tl.New("inputDialogPeer", "peer", TgApi.InputPeer(chat.Id, chat.AccessHash, chat.PeerType)));
            if (pinned) call["pinned"] = true;
            await _rpcEngine.CallAsync(call);
            chat.IsPinned = pinned;
        }

        /// <summary>Mute for good (Telegram's "forever" is int.MaxValue) or unmute.</summary>
        public async Task SetMutedAsync(ChatItemViewModel chat, bool muted)
        {
            await _rpcEngine.CallAsync(Tl.New("account.updateNotifySettings",
                "peer", Tl.New("inputNotifyPeer", "peer", TgApi.InputPeer(chat.Id, chat.AccessHash, chat.PeerType)),
                "settings", Tl.New("inputPeerNotifySettings", "mute_until", muted ? int.MaxValue : 0)));
            chat.IsMuted = muted;
        }

        public async Task SetArchivedAsync(ChatItemViewModel chat, bool archived)
        {
            await _rpcEngine.CallAsync(Tl.New("folders.editPeerFolders", "folder_peers", new List<object>
            {
                Tl.New("inputFolderPeer", "peer", TgApi.InputPeer(chat.Id, chat.AccessHash, chat.PeerType), "folder_id", archived ? 1 : 0)
            }));
            chat.IsArchived = archived;
        }

        // muted until a time in the future (Telegram uses int.MaxValue for "forever")
        static bool IsMuted(TlObject settings)
        {
            if (settings == null || !settings.Has("mute_until")) return false;
            long until = settings.Int("mute_until");
            long now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            return until > now;
        }
    }
}
