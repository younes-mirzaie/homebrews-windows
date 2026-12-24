using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MetroTelegram.ViewModels;

namespace MetroTelegram.TL
{
    public class FullProfileResult
    {
        public long Id { get; set; }
        public long AccessHash { get; set; }
        public int PeerType { get; set; }
        public string Title { get; set; }
        public string Username { get; set; }
        public string Phone { get; set; }
        public string About { get; set; }
        public string Status { get; set; }
        public string Initials { get; set; }
        public int ParticipantsCount { get; set; }
        public List<ContactItemViewModel> Members { get; set; }

        public FullProfileResult()
        {
            Members = new List<ContactItemViewModel>();
        }
    }

    public class ProfileService
    {
        private readonly TelegramRpcEngine _rpcEngine;

        public ProfileService(TelegramRpcEngine rpcEngine)
        {
            _rpcEngine = rpcEngine;
        }

        public async Task<FullProfileResult> GetFullProfileAsync(long peerId, long accessHash, int peerType, string currentTitle)
        {
            TlObject call;
            if (peerType == TgApi.PeerUser)
                call = Tl.New("users.getFullUser", "id", TgApi.InputUser(peerId, accessHash));
            else if (TgApi.IsChannelPeer(peerType, accessHash))
                call = Tl.New("channels.getFullChannel", "channel", TgApi.InputChannel(peerId, accessHash));
            else
                call = Tl.New("messages.getFullChat", "chat_id", Math.Abs(peerId));

            var result = await _rpcEngine.CallObjAsync(call);
            return MapFullProfile(result, peerId, accessHash, peerType, currentTitle);
        }

        public static FullProfileResult MapFullProfile(TlObject result, long peerId, long accessHash, int peerType, string title)
        {
            var p = new FullProfileResult
            {
                Id = peerId,
                AccessHash = accessHash,
                PeerType = peerType,
                Title = title,
                Initials = TgApi.Initials(title),
                Status = peerType == TgApi.PeerChannel ? "channel" : (peerType == TgApi.PeerChat ? "group" : "last seen recently")
            };
            if (result == null) return p;

            var full = result.Obj("full_user") ?? result.Obj("full_chat");
            if (full != null) p.About = full.Str("about");

            long rawId = Math.Abs(peerId);
            if (peerType == TgApi.PeerUser)
            {
                foreach (var u in result.Objs("users"))
                {
                    if (u.Long("id") != rawId) continue;
                    var info = TgApi.UserInfo(u);
                    if (info != null) { p.Title = info.Title; p.Initials = info.Initials; }
                    p.Username = u.Str("username");
                    p.Phone = u.Has("phone") ? "+" + u.Str("phone") : "";
                    p.Status = u.Flag("bot") ? "bot" : ContactsService.StatusText(u.Obj("status"), "last seen recently");
                }
                return p;
            }

            bool broadcast = false;
            foreach (var c in result.Objs("chats"))
            {
                if (c.Long("id") != rawId) continue;
                broadcast = c.Is("channel") && c.Flag("broadcast");
                p.Username = c.Str("username");
                if (c.Has("participants_count")) p.ParticipantsCount = c.Int("participants_count");
            }
            if (full != null && full.Has("participants_count")) p.ParticipantsCount = full.Int("participants_count");

            p.Members = ContactsService.MapUsers(result, "member", rawId);
            if (p.ParticipantsCount == 0) p.ParticipantsCount = p.Members.Count;
            string noun = broadcast ? "subscribers" : "members";
            p.Status = string.Format("{0} {1}", Math.Max(p.ParticipantsCount, 1), noun);
            return p;
        }

        public async Task<List<ContactItemViewModel>> GetChannelParticipantsAsync(long peerId, long accessHash, int offset = 0, int limit = 200)
        {
            var call = Tl.New("channels.getParticipants",
                "channel", TgApi.InputChannel(peerId, accessHash),
                "filter", Tl.New("channelParticipantsRecent"),
                "offset", offset, "limit", limit, "hash", 0L);
            var result = await _rpcEngine.CallObjAsync(call);
            return ContactsService.MapUsers(result, "member", 0);
        }
    }
}
