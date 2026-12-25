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
        public bool IsContact { get; set; }
        public bool IsBot { get; set; }
        public string Username { get; set; }
        public bool CanManage { get; set; }   // creator or admin of a group or channel
        public bool IsCreator { get; set; }
        public bool IsForum { get; set; }
    }

    /// <summary>Someone (a person or channel) with active stories.</summary>
    public class StoryPeer
    {
        public long Id { get; set; }
        public long AccessHash { get; set; }
        public int PeerType { get; set; }
        public string Title { get; set; }
        public string Initials { get; set; }
        public long PhotoId { get; set; }
        public int Count { get; set; }
        public bool Unseen { get; set; }
        public Windows.UI.Xaml.Media.Brush AvatarBrush => MetroTelegram.ViewModels.PeerColors.Avatar(Id);
        public string Subtitle => Count + (Count == 1 ? " story" : " stories") + (Unseen ? ", new" : "");
    }

    /// <summary>A topic of a forum group.</summary>
    public class ForumTopic
    {
        public int Id { get; set; }
        public string Title { get; set; }
        public string Preview { get; set; }
        public DateTime Date { get; set; }
        public int UnreadCount { get; set; }
        public bool Closed { get; set; }
        public bool Pinned { get; set; }
        public string Initials => string.IsNullOrEmpty(Title) ? "#" : Title.Substring(0, char.IsSurrogate(Title[0]) && Title.Length > 1 ? 2 : 1).ToUpperInvariant();
        public string DateText => Date.Date == DateTime.Today ? Date.ToString("t") : Date.ToString("d");
        public string UnreadText => UnreadCount > 0 ? UnreadCount.ToString() : "";
        public Windows.UI.Xaml.Visibility UnreadVisibility => UnreadCount > 0 ? Windows.UI.Xaml.Visibility.Visible : Windows.UI.Xaml.Visibility.Collapsed;
        public string Subtitle => (Closed ? "Closed. " : "") + (Preview ?? "");
    }

    /// <summary>One of the user's Telegram chat folders, matched against the loaded chat list.</summary>
    public class ChatFolder
    {
        public int Id { get; set; }
        public string Title { get; set; }
        public bool Contacts, NonContacts, Groups, Channels, Bots, ExcludeMuted, ExcludeRead, ExcludeArchived;
        public readonly HashSet<long> Include = new HashSet<long>();
        public readonly HashSet<long> Exclude = new HashSet<long>();
        public readonly List<long> Pinned = new List<long>();

        public bool Matches(ChatItemViewModel c)
        {
            long id = Math.Abs(c.Id);
            if (Exclude.Contains(id)) return false;
            if (Include.Contains(id) || Pinned.Contains(id)) return true;
            if (ExcludeMuted && c.IsMuted) return false;
            if (ExcludeRead && c.UnreadCount == 0) return false;
            if (ExcludeArchived && c.IsArchived) return false;
            if (c.PeerType == TgApi.PeerUser)
            {
                if (c.IsBot) return Bots;
                return c.IsContact ? Contacts : NonContacts;
            }
            return c.IsChannel ? Channels : Groups;
        }

        /// <summary>The chats in this folder: its pinned chats first, then the rest in list order.</summary>
        public List<ChatItemViewModel> Filter(IEnumerable<ChatItemViewModel> all)
        {
            var matched = all.Where(Matches).ToList();
            return matched.OrderBy(c => { int i = Pinned.IndexOf(Math.Abs(c.Id)); return i < 0 ? int.MaxValue : i; }).ToList();
        }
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
            call["folder_id"] = folderId;   // 0: the main list, without archived chats
            var result = await _rpcEngine.CallObjAsync(call);
            LocalCache.SaveAnswer("dialogs_" + folderId, result);
            return MapDialogs(result);
        }

        /// <summary>The chat list as it was last time, from the phone (empty if none).</summary>
        public static List<ChatItemViewModel> GetCachedDialogs(int folderId = 0)
        {
            try { return MapDialogs(LocalCache.LoadAnswer("dialogs_" + folderId)); }
            catch { return new List<ChatItemViewModel>(); }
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
                    AvatarInitials = isSelf ? "" : (info != null && !string.IsNullOrEmpty(info.Initials) ? info.Initials : TgApi.Initials(title)),
                    IsChannel = info != null ? info.IsChannel : peerType == TgApi.PeerChannel,
                    IsContact = info != null && info.IsContact,
                    IsBot = info != null && info.IsBot,
                    CanManage = info != null && info.CanManage,
                    IsCreator = info != null && info.IsCreator,
                    IsForum = info != null && info.IsForum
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
                AvatarInitials = isSelf ? "" : TgApi.Initials(title),
                IsChannel = info != null && info.IsChannel,
                IsSelf = isSelf
            };
        }

        // ---------------- stories ----------------

        /// <summary>People and channels with active stories, unseen first.</summary>
        public async Task<List<StoryPeer>> GetStoryPeersAsync()
        {
            var result = await _rpcEngine.CallObjAsync(Tl.New("stories.getAllStories"));
            return MapStoryPeers(result);
        }

        public static List<StoryPeer> MapStoryPeers(TlObject result)
        {
            var list = new List<StoryPeer>();
            if (result == null || !result.Is("stories.allStories")) return list;
            var peers = TgApi.IndexPeers(result);
            foreach (var ps in result.Objs("peer_stories"))
            {
                int type;
                long id = TgApi.PeerId(ps.Obj("peer"), out type);
                var info = TgApi.Find(peers, id);
                var items = ps.Objs("stories").ToList();
                if (items.Count == 0 || info == null) continue;
                int maxId = items.Max(s => s.Int("id"));
                list.Add(new StoryPeer
                {
                    Id = id, AccessHash = info.AccessHash, PeerType = type, Title = info.Title, Initials = info.Initials,
                    PhotoId = info.PhotoId, Count = items.Count, Unseen = maxId > ps.Int("max_read_id")
                });
            }
            return list.OrderByDescending(p => p.Unseen).ToList();
        }

        /// <summary>One peer's active stories, oldest first, as message view models (photo or video, caption as text).</summary>
        public async Task<List<MessageItemViewModel>> GetStoriesAsync(StoryPeer peer)
        {
            var result = await _rpcEngine.CallObjAsync(Tl.New("stories.getPeerStories",
                "peer", TgApi.InputPeer(peer.Id, peer.AccessHash, peer.PeerType)));
            return MapStories(result);
        }

        public static List<MessageItemViewModel> MapStories(TlObject result)
        {
            var list = new List<MessageItemViewModel>();
            var ps = result != null ? result.Obj("stories") : null;
            if (ps == null) return list;
            foreach (var s in ps.Objs("stories"))
            {
                if (!s.Is("storyItem")) continue;
                // a story is shaped like a message, so the message mapping reads its photo or video
                var fake = Tl.New("message", "id", s.Int("id"), "peer_id", ps.Obj("peer"), "date", s.Int("date"),
                    "message", s.Has("caption") ? s.Str("caption") : "", "media", s.Obj("media"));
                if (s.Has("entities")) fake["entities"] = s["entities"];
                var vm = TgApi.MapMessage(fake, null);
                if (vm != null) list.Add(vm);
            }
            return list.OrderBy(m => m.Id).ToList();
        }

        public async Task ReadStoriesAsync(StoryPeer peer, int maxId)
        {
            await _rpcEngine.CallAsync(Tl.New("stories.readStories",
                "peer", TgApi.InputPeer(peer.Id, peer.AccessHash, peer.PeerType), "max_id", maxId));
        }

        /// <summary>The topics of a forum group, pinned first.</summary>
        public async Task<List<ForumTopic>> GetTopicsAsync(long peerId, long accessHash, int peerType)
        {
            var result = await _rpcEngine.CallObjAsync(Tl.New("messages.getForumTopics",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "offset_date", 0, "offset_id", 0, "offset_topic", 0, "limit", 100));
            return MapTopics(result);
        }

        public static List<ForumTopic> MapTopics(TlObject result)
        {
            var list = new List<ForumTopic>();
            if (result == null) return list;
            var tops = new Dictionary<int, TlObject>();
            foreach (var m in result.Objs("messages")) tops[m.Int("id")] = m;
            foreach (var t in result.Objs("topics"))
            {
                if (!t.Is("forumTopic") || t.Flag("hidden") && t.Int("id") != 1) continue;
                TlObject top;
                tops.TryGetValue(t.Int("top_message"), out top);
                list.Add(new ForumTopic
                {
                    Id = t.Int("id"),
                    Title = t.Str("title"),
                    UnreadCount = t.Int("unread_count"),
                    Closed = t.Flag("closed"),
                    Pinned = t.Flag("pinned"),
                    Preview = top != null ? TgApi.Preview(top) : "",
                    Date = TgApi.FromUnix(top != null ? top.Int("date") : t.Int("date"))
                });
            }
            return list.OrderByDescending(t => t.Pinned).ThenByDescending(t => t.Date).ToList();
        }

        /// <summary>The user's chat folders (not the built-in "All chats").</summary>
        public async Task<List<ChatFolder>> GetFoldersAsync()
        {
            var result = await _rpcEngine.CallObjAsync(Tl.New("messages.getDialogFilters"));
            return MapFolders(result);
        }

        public static List<ChatFolder> MapFolders(TlObject result)
        {
            var list = new List<ChatFolder>();
            if (result == null) return list;
            foreach (var f in result.Objs("filters"))
            {
                if (!f.Is("dialogFilter") && !f.Is("dialogFilterChatlist")) continue;
                var t = f.Obj("title");
                var folder = new ChatFolder
                {
                    Id = f.Int("id"),
                    Title = t != null ? t.Str("text") : "Folder",
                    Contacts = f.Flag("contacts"), NonContacts = f.Flag("non_contacts"), Groups = f.Flag("groups"),
                    Channels = f.Flag("broadcasts"), Bots = f.Flag("bots"),
                    ExcludeMuted = f.Flag("exclude_muted"), ExcludeRead = f.Flag("exclude_read"), ExcludeArchived = f.Flag("exclude_archived")
                };
                foreach (var p in f.Objs("include_peers")) folder.Include.Add(InputPeerId(p));
                foreach (var p in f.Objs("exclude_peers")) folder.Exclude.Add(InputPeerId(p));
                foreach (var p in f.Objs("pinned_peers")) folder.Pinned.Add(InputPeerId(p));
                list.Add(folder);
            }
            return list;
        }

        static long InputPeerId(TlObject p)
        {
            if (p.Is("inputPeerSelf")) return TgApi.SelfId;
            if (p.Has("user_id")) return p.Long("user_id");
            if (p.Has("chat_id")) return p.Long("chat_id");
            return p.Long("channel_id");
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
