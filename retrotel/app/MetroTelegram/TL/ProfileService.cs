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
        public long PhotoId { get; set; }
        public bool IsBot { get; set; }
        public bool IsContact { get; set; }
        public string FirstName { get; set; }
        public string LastName { get; set; }
        public string Birthday { get; set; }
        public int BirthdayDay { get; set; }
        public int BirthdayMonth { get; set; }
        public int BirthdayYear { get; set; }
        /// <summary>Your private note about this contact.</summary>
        public string Note { get; set; }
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
            var bday = full != null && full.Has("birthday") ? full.Obj("birthday") : null;
            if (bday != null)
            {
                p.BirthdayDay = bday.Int("day"); p.BirthdayMonth = bday.Int("month"); p.BirthdayYear = bday.Has("year") ? bday.Int("year") : 0;
                p.Birthday = ContactsService.BirthdayText(p.BirthdayDay, p.BirthdayMonth, p.BirthdayYear);
            }
            var note = full != null && full.Has("note") ? full.Obj("note") : null;
            if (note != null) p.Note = note.Str("text");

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
                    p.IsBot = u.Flag("bot");
                    p.IsContact = u.Flag("contact");
                    p.FirstName = u.Str("first_name");
                    p.LastName = u.Str("last_name");
                    var photo = u.Obj("photo");
                    if (photo != null) p.PhotoId = photo.Long("photo_id");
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
                var photo = c.Obj("photo");
                if (photo != null) p.PhotoId = photo.Long("photo_id");
            }
            if (full != null && full.Has("participants_count")) p.ParticipantsCount = full.Int("participants_count");

            p.Members = ContactsService.MapUsers(result, "member", rawId);
            if (p.ParticipantsCount == 0) p.ParticipantsCount = p.Members.Count;
            string noun = broadcast ? "subscribers" : "members";
            p.Status = string.Format("{0} {1}", Math.Max(p.ParticipantsCount, 1), noun);
            return p;
        }

        // ---------------- group and channel admin basics ----------------

        /// <summary>"online", "last seen ..." or "bot" for a person; null if Telegram doesn't say.</summary>
        public async Task<string> GetLastSeenAsync(long userId, long accessHash)
        {
            var result = await _rpcEngine.CallAsync(Tl.New("users.getUsers", "id", new List<object> { TgApi.InputUser(userId, accessHash) }), 10000);
            var list = result as List<object>;
            var user = list != null && list.Count > 0 ? list[0] as TlObject : null;
            if (user == null || !user.Is("user")) return null;
            if (user.Flag("bot")) return "bot";
            if (user.Flag("support") || user.Long("id") == 777000) return "service notifications";
            return ContactsService.StatusText(user.Obj("status"), "last seen a long time ago");
        }

        public async Task RenameAsync(long peerId, long accessHash, int peerType, string title)
        {
            if (TgApi.IsChannelPeer(peerType, accessHash))
                await _rpcEngine.CallAsync(Tl.New("channels.editTitle", "channel", TgApi.InputChannel(peerId, accessHash), "title", title));
            else
                await _rpcEngine.CallAsync(Tl.New("messages.editChatTitle", "chat_id", Math.Abs(peerId), "title", title));
        }

        public async Task SetAboutAsync(long peerId, long accessHash, int peerType, string about)
        {
            await _rpcEngine.CallAsync(Tl.New("messages.editChatAbout",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "about", about ?? ""));
        }

        public async Task<string> GetInviteLinkAsync(long peerId, long accessHash, int peerType)
        {
            var invite = await _rpcEngine.CallObjAsync(Tl.New("messages.exportChatInvite",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType)));
            return invite != null ? invite.Str("link") : null;
        }

        public async Task AddMemberAsync(long peerId, long accessHash, int peerType, long userId, long userHash)
        {
            var user = TgApi.InputUser(userId, userHash);
            if (TgApi.IsChannelPeer(peerType, accessHash))
                await _rpcEngine.CallAsync(Tl.New("channels.inviteToChannel",
                    "channel", TgApi.InputChannel(peerId, accessHash), "users", new List<object> { user }));
            else
                await _rpcEngine.CallAsync(Tl.New("messages.addChatUser", "chat_id", Math.Abs(peerId), "user_id", user, "fwd_limit", 50));
        }

        /// <summary>Removes a member (in channels and supergroups, a ban that keeps them out).</summary>
        public async Task RemoveMemberAsync(long peerId, long accessHash, int peerType, long userId, long userHash)
        {
            if (TgApi.IsChannelPeer(peerType, accessHash))
                await _rpcEngine.CallAsync(Tl.New("channels.editBanned",
                    "channel", TgApi.InputChannel(peerId, accessHash),
                    "participant", Tl.New("inputPeerUser", "user_id", userId, "access_hash", userHash),
                    "banned_rights", Tl.New("chatBannedRights", "view_messages", true, "until_date", 0)));
            else
                await _rpcEngine.CallAsync(Tl.New("messages.deleteChatUser",
                    "chat_id", Math.Abs(peerId), "user_id", TgApi.InputUser(userId, userHash)));
        }

        public async Task LeaveAsync(long peerId, long accessHash, int peerType)
        {
            if (TgApi.IsChannelPeer(peerType, accessHash))
                await _rpcEngine.CallAsync(Tl.New("channels.leaveChannel", "channel", TgApi.InputChannel(peerId, accessHash)));
            else
                await _rpcEngine.CallAsync(Tl.New("messages.deleteChatUser",
                    "chat_id", Math.Abs(peerId), "user_id", Tl.New("inputUserSelf")));
        }

        /// <summary>Members of any group or channel: basic groups from the full chat, others from the participant list.</summary>
        public async Task<List<ContactItemViewModel>> GetMembersAsync(long peerId, long accessHash, int peerType)
        {
            if (TgApi.IsChannelPeer(peerType, accessHash)) return await GetChannelParticipantsAsync(peerId, accessHash);
            var full = await GetFullProfileAsync(peerId, accessHash, peerType, "");
            return full.Members;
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
