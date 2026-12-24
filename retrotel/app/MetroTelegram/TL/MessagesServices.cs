using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using MetroTelegram.ViewModels;

namespace MetroTelegram.TL
{
    public class MessagesService
    {
        private readonly TelegramRpcEngine _rpcEngine;

        public MessagesService(TelegramRpcEngine rpcEngine)
        {
            _rpcEngine = rpcEngine;
        }

        public async Task<List<MessageItemViewModel>> GetHistoryAsync(long peerId, long accessHash, int peerType, int limit = 30)
        {
            var call = Tl.New("messages.getHistory",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "offset_id", 0, "offset_date", 0, "add_offset", 0, "limit", limit,
                "max_id", 0, "min_id", 0, "hash", 0L);
            var result = await _rpcEngine.CallObjAsync(call);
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

        public async Task<long> SendMessageAsync(long peerId, long accessHash, int peerType, string text, int replyToMsgId = 0)
        {
            long randomId = TgApi.RandomId();
            var call = Tl.New("messages.sendMessage",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "message", text ?? "",
                "random_id", randomId);
            if (replyToMsgId > 0)
                call["reply_to"] = Tl.New("inputReplyToMessage", "reply_to_msg_id", replyToMsgId);
            await _rpcEngine.CallAsync(call);
            return randomId;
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
