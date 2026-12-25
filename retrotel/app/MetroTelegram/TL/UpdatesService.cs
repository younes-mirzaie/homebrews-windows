using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using MetroTelegram.ViewModels;

namespace MetroTelegram.TL
{
    public class IncomingMessageEventArgs : EventArgs
    {
        public long MsgId { get; set; }
        public long PeerId { get; set; }
        public int PeerType { get; set; }
        public long FromId { get; set; }
        public string Text { get; set; }
        public DateTime Date { get; set; }
        public bool IsOut { get; set; }
        public int ReplyToMsgId { get; set; }
        public string MediaDescription { get; set; }
        public long PhotoId { get; set; }
        public long PhotoAccessHash { get; set; }
        public byte[] PhotoFileReference { get; set; }
        public string PhotoThumbSize { get; set; }
        public string PhotoFullThumbSize { get; set; }
        // the whole message as the chat page shows it (formatting, files, link preview); null for short updates
        public MessageItemViewModel Message { get; set; }
    }

    public class InboxReadEventArgs : EventArgs
    {
        public long PeerId { get; set; }
        public int StillUnread { get; set; }
    }

    public class EncryptedUpdateEventArgs : EventArgs
    {
        public TlObject Update;
        public Dictionary<long, PeerInfo> Peers;
    }

    public class MessageEditedEventArgs : EventArgs
    {
        public long PeerId { get; set; }
        public MessageItemViewModel Message { get; set; }
    }

    public class MessagesDeletedEventArgs : EventArgs
    {
        public long ChannelId { get; set; }   // 0: a private chat or basic group (ids are account-wide there)
        public List<int> Ids { get; set; }
    }

    public class ReactionsChangedEventArgs : EventArgs
    {
        public long PeerId { get; set; }
        public int MessageId { get; set; }
        public TlObject Reactions { get; set; }
    }

    public class PollChangedEventArgs : EventArgs
    {
        public long PollId { get; set; }
        public TlObject Poll { get; set; }      // null when only the results changed
        public TlObject Results { get; set; }
    }

    public class OutboxReadEventArgs : EventArgs
    {
        public long PeerId { get; set; }
        public int MaxId { get; set; }
    }

    public class UserTypingEventArgs : EventArgs
    {
        public long PeerId { get; set; }
        public long UserId { get; set; }
    }

    public class UpdatesService : IDisposable
    {
        private readonly TelegramRpcEngine _rpcEngine;
        private Timer _heartbeatTimer;
        private bool _isDisposed = false;

        /// <summary>Secret chat updates, for SecretChats (raised on a background thread).</summary>
        public static event EventHandler<EncryptedUpdateEventArgs> EncryptedUpdate;
        /// <summary>Chats were pinned, archived, read, marked or moved between folders elsewhere: the list should reload.</summary>
        public static event EventHandler DialogsChanged;
        /// <summary>Messages in a chat were read (here or on another device): how many are still unread.</summary>
        public static event EventHandler<InboxReadEventArgs> InboxRead;
        public event EventHandler<IncomingMessageEventArgs> MessageReceived;
        public event EventHandler<OutboxReadEventArgs> OutboxRead;
        public event EventHandler<UserTypingEventArgs> UserTyping;
        // QR sign-in: the code was scanned; call AuthService.ExportLoginTokenAsync again
        public event EventHandler LoginTokenUpdated;
        public event EventHandler<MessageEditedEventArgs> MessageEdited;
        public event EventHandler<MessagesDeletedEventArgs> MessagesDeleted;
        public event EventHandler<ReactionsChangedEventArgs> ReactionsChanged;
        public event EventHandler<PollChangedEventArgs> PollChanged;

        public UpdatesService(TelegramRpcEngine rpcEngine)
        {
            _rpcEngine = rpcEngine;
            _rpcEngine.UpdateReceived += OnUpdateReceived;
            _heartbeatTimer = new Timer(async (s) => await SendKeepAliveAsync(), null, 20000, 45000);
        }

        public async Task SendKeepAliveAsync()
        {
            if (_isDisposed) return;
            try { await _rpcEngine.CallAsync(Tl.New("updates.getState"), 10000); }
            catch { }
        }

        public async Task ReadHistoryAsync(long peerId, long accessHash, int peerType, int maxId)
        {
            try
            {
                TlObject call = TgApi.IsChannelPeer(peerType, accessHash)
                    ? Tl.New("channels.readHistory", "channel", TgApi.InputChannel(peerId, accessHash), "max_id", maxId)
                    : Tl.New("messages.readHistory", "peer", TgApi.InputPeer(peerId, accessHash, peerType), "max_id", maxId);
                await _rpcEngine.CallAsync(call, 8000);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[UpdatesService] readHistory: " + ex.Message);
            }
        }

        private void OnUpdateReceived(object sender, byte[] updateData)
        {
            try
            {
                Handle(Tl.DeserializeObject(updateData));
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[UpdatesService] couldn't read an update: " + ex.Message);
            }
        }

        // Public so tests (and getDifference later) can feed decoded updates in.
        public void Handle(TlObject u)
        {
            if (u == null) return;
            MetroTelegram.Services.CrashLog.Mark("updates " + u.Name);   // the kind only, never content
            switch (u.Name)
            {
                case "updateShortMessage":
                {
                    bool isOut = u.Flag("out");
                    long userId = u.Long("user_id");
                    Dispatch(new IncomingMessageEventArgs
                    {
                        MsgId = u.Int("id"), PeerId = userId, PeerType = TgApi.PeerUser,
                        FromId = isOut ? 0 : userId, Text = u.Str("message"),
                        Date = TgApi.FromUnix(u.Int("date")), IsOut = isOut, ReplyToMsgId = ReplyTo(u)
                    });
                    break;
                }
                case "updateShortChatMessage":
                    Dispatch(new IncomingMessageEventArgs
                    {
                        MsgId = u.Int("id"), PeerId = u.Long("chat_id"), PeerType = TgApi.PeerChat,
                        FromId = u.Long("from_id"), Text = u.Str("message"),
                        Date = TgApi.FromUnix(u.Int("date")), IsOut = u.Flag("out"), ReplyToMsgId = ReplyTo(u)
                    });
                    break;
                case "updateShort":
                    HandleUpdate(u.Obj("update"), null);
                    break;
                case "updates":
                case "updatesCombined":
                {
                    var peers = TgApi.IndexPeers(u);
                    foreach (var one in u.Objs("updates")) HandleUpdate(one, peers);
                    break;
                }
            }
        }

        private void HandleUpdate(TlObject up, Dictionary<long, PeerInfo> peers)
        {
            if (up == null) return;
            MetroTelegram.Services.CrashLog.Mark("update " + up.Name);
            switch (up.Name)
            {
                case "updateEncryption":
                case "updateNewEncryptedMessage":
                case "updateEncryptedChatTyping":
                case "updateEncryptedMessagesRead":
                {
                    var h = EncryptedUpdate;
                    if (h != null) h(this, new EncryptedUpdateEventArgs { Update = up, Peers = peers });
                    break;
                }
                case "updateNewMessage":
                case "updateNewChannelMessage":
                {
                    var m = up.Obj("message");
                    var vm = TgApi.MapMessage(m, peers);
                    if (vm == null) return;
                    int peerType;
                    long peerId = TgApi.PeerId(m.Obj("peer_id"), out peerType);
                    var media = m.Obj("media");
                    Dispatch(new IncomingMessageEventArgs
                    {
                        MsgId = vm.Id, PeerId = peerId, PeerType = peerType, FromId = vm.FromId,
                        Text = vm.Text, Date = vm.Date, IsOut = vm.IsOutgoing, ReplyToMsgId = vm.ReplyToMsgId,
                        MediaDescription = TgApi.MediaLabel(media),
                        PhotoId = vm.PhotoId, PhotoAccessHash = vm.PhotoAccessHash,
                        PhotoFileReference = vm.PhotoFileReference,
                        PhotoThumbSize = vm.PhotoThumbSize, PhotoFullThumbSize = vm.PhotoFullThumbSize,
                        Message = vm
                    });
                    break;
                }
                case "updateEditMessage":
                case "updateEditChannelMessage":
                {
                    var m = up.Obj("message");
                    var vm = TgApi.MapMessage(m, peers);
                    if (vm == null) return;
                    Raise(MessageEdited, new MessageEditedEventArgs { PeerId = TgApi.PeerId(m.Obj("peer_id")), Message = vm });
                    break;
                }
                case "updateMessageReactions":
                    Raise(ReactionsChanged, new ReactionsChangedEventArgs
                    {
                        PeerId = TgApi.PeerId(up.Obj("peer")), MessageId = up.Int("msg_id"), Reactions = up.Obj("reactions")
                    });
                    break;
                case "updateMessagePoll":
                    Raise(PollChanged, new PollChangedEventArgs { PollId = up.Long("poll_id"), Poll = up.Obj("poll"), Results = up.Obj("results") });
                    break;
                case "updateDeleteMessages":
                case "updateDeleteChannelMessages":
                {
                    var ids = new List<int>();
                    foreach (var o in up.Vec("messages")) ids.Add(Convert.ToInt32(o));
                    Raise(MessagesDeleted, new MessagesDeletedEventArgs { ChannelId = up.Long("channel_id"), Ids = ids });
                    break;
                }
                case "updateReadHistoryOutbox":
                    Raise(OutboxRead, new OutboxReadEventArgs { PeerId = TgApi.PeerId(up.Obj("peer")), MaxId = up.Int("max_id") });
                    break;
                case "updateReadChannelOutbox":
                    Raise(OutboxRead, new OutboxReadEventArgs { PeerId = up.Long("channel_id"), MaxId = up.Int("max_id") });
                    break;
                case "updateUserTyping":
                    Raise(UserTyping, new UserTypingEventArgs { PeerId = up.Long("user_id"), UserId = up.Long("user_id") });
                    break;
                case "updateChatUserTyping":
                    Raise(UserTyping, new UserTypingEventArgs { PeerId = up.Long("chat_id"), UserId = TgApi.PeerId(up.Obj("from_id")) });
                    break;
                case "updateDialogPinned":
                case "updatePinnedDialogs":
                case "updateFolderPeers":
                case "updateDialogUnreadMark":
                case "updateDialogFilter":
                case "updateDialogFilters":
                case "updateDialogFilterOrder":
                    DialogsChanged?.Invoke(this, EventArgs.Empty);
                    break;
                case "updateReadHistoryInbox":
                    InboxRead?.Invoke(this, new InboxReadEventArgs { PeerId = TgApi.PeerId(up.Obj("peer")), StillUnread = up.Int("still_unread_count") });
                    break;
                case "updateReadChannelInbox":
                    InboxRead?.Invoke(this, new InboxReadEventArgs { PeerId = up.Long("channel_id"), StillUnread = up.Int("still_unread_count") });
                    break;
                case "updateLoginToken":
                    if (LoginTokenUpdated != null) LoginTokenUpdated(this, EventArgs.Empty);
                    break;
                case "updateChannelUserTyping":
                    Raise(UserTyping, new UserTypingEventArgs { PeerId = up.Long("channel_id"), UserId = TgApi.PeerId(up.Obj("from_id")) });
                    break;
            }
        }

        private static int ReplyTo(TlObject u)
        {
            var r = u.Obj("reply_to");
            return r != null ? r.Int("reply_to_msg_id") : 0;
        }

        private void Dispatch(IncomingMessageEventArgs args)
        {
            Raise(MessageReceived, args);
        }

        private void Raise<T>(EventHandler<T> handler, T args) where T : EventArgs
        {
            if (handler != null) handler(this, args);
        }

        public void Dispose()
        {
            _isDisposed = true;
            _rpcEngine.UpdateReceived -= OnUpdateReceived;
            if (_heartbeatTimer != null) _heartbeatTimer.Dispose();
            _heartbeatTimer = null;
        }
    }
}
