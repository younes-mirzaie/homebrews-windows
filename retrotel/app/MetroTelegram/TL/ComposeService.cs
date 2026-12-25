using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace MetroTelegram.TL
{
    /// <summary>Sending polls, quizzes, checklists and contacts, and ticking checklist items.</summary>
    public class ComposeService
    {
        readonly TelegramRpcEngine _rpc;
        public ComposeService(TelegramRpcEngine rpc) { _rpc = rpc; }

        static TlObject Text(string s) { return Tl.New("textWithEntities", "text", s ?? "", "entities", new List<object>()); }

        async Task SendMediaAsync(long peerId, long accessHash, int peerType, TlObject media)
        {
            await _rpc.CallAsync(TgApi.InTopic(peerId, Tl.New("messages.sendMedia",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "media", media,
                "message", "", "random_id", TgApi.RandomId())));
        }

        /// <summary>A poll; for a quiz, correctIndex is the right answer (0-based).</summary>
        public Task SendPollAsync(long peerId, long accessHash, int peerType, string question, IList<string> answers,
            bool anonymous, bool multiple, bool quiz, int correctIndex)
        {
            var list = new List<object>();
            foreach (var a in answers) list.Add(Tl.New("inputPollAnswer", "text", Text(a)));
            var poll = Tl.New("poll", "id", 0L, "question", Text(question), "answers", list, "hash", 0L);
            if (!anonymous) poll["public_voters"] = true;
            if (multiple && !quiz) poll["multiple_choice"] = true;
            if (quiz) poll["quiz"] = true;
            var media = Tl.New("inputMediaPoll", "poll", poll);
            if (quiz) media["correct_answers"] = new List<object> { correctIndex };
            return SendMediaAsync(peerId, accessHash, peerType, media);
        }

        public Task SendTodoAsync(long peerId, long accessHash, int peerType, string title, IList<string> items, bool othersCanAdd, bool othersCanComplete)
        {
            var list = new List<object>();
            for (int i = 0; i < items.Count; i++) list.Add(Tl.New("todoItem", "id", i + 1, "title", Text(items[i])));
            var todo = Tl.New("todoList", "title", Text(title), "list", list);
            if (othersCanAdd) todo["others_can_append"] = true;
            if (othersCanComplete) todo["others_can_complete"] = true;
            return SendMediaAsync(peerId, accessHash, peerType, Tl.New("inputMediaTodo", "todo", todo));
        }

        public async Task SetTodoDoneAsync(long peerId, long accessHash, int peerType, int msgId, int itemId, bool done)
        {
            var on = new List<object>();
            var off = new List<object>();
            (done ? on : off).Add(itemId);
            await _rpc.CallAsync(Tl.New("messages.toggleTodoCompleted",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "msg_id", msgId, "completed", on, "incompleted", off));
        }

        public Task SendContactAsync(long peerId, long accessHash, int peerType, string phone, string firstName, string lastName)
        {
            return SendMediaAsync(peerId, accessHash, peerType, Tl.New("inputMediaContact",
                "phone_number", phone ?? "", "first_name", firstName ?? "", "last_name", lastName ?? "", "vcard", ""));
        }
    }
}
