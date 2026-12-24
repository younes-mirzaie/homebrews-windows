using System;
using System.Collections.Generic;
using System.Diagnostics;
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

        public async Task<List<ChatItemViewModel>> GetDialogsAsync(int limit = 30)
        {
            var call = Tl.New("messages.getDialogs",
                "offset_date", 0, "offset_id", 0, "offset_peer", Tl.New("inputPeerEmpty"),
                "limit", limit, "hash", 0L);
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

                string title;
                if (info != null && !string.IsNullOrEmpty(info.Title)) title = info.Title;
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
                    LastMessage = top != null ? TgApi.Preview(top) : "",
                    Date = top != null ? TgApi.FromUnix(top.Int("date")) : DateTime.Now,
                    UnreadCount = unread,
                    AvatarInitials = info != null && !string.IsNullOrEmpty(info.Initials) ? info.Initials : TgApi.Initials(title),
                    IsChannel = info != null ? info.IsChannel : peerType == TgApi.PeerChannel
                });
            }

            Debug.WriteLine(string.Format("[DialogsService] {0} chats", list.Count));
            return list;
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
