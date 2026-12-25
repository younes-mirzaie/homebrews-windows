using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MetroTelegram.ViewModels;

namespace MetroTelegram.TL
{
    public class StickerSetItem
    {
        public long Id { get; set; }
        public long AccessHash { get; set; }
        public string Title { get; set; }
        public int Count { get; set; }
    }

    /// <summary>The stickers and GIFs this account can send: recent, favorites, installed sets, saved GIFs.</summary>
    public class StickersService
    {
        readonly TelegramRpcEngine _rpc;
        public StickersService(TelegramRpcEngine rpc) { _rpc = rpc; }

        static List<MessageItemViewModel> Docs(TlObject r, string key)
        {
            var list = new List<MessageItemViewModel>();
            if (r == null) return list;
            foreach (var d in r.Objs(key))
            {
                if (!d.Is("document")) continue;
                var vm = new MessageItemViewModel();
                TgApi.MapDocument(d, vm);
                list.Add(vm);
            }
            return list;
        }

        public async Task<List<MessageItemViewModel>> GetRecentAsync()
        {
            return Docs(await _rpc.CallObjAsync(Tl.New("messages.getRecentStickers", "hash", 0L), 15000), "stickers");
        }

        public async Task<List<MessageItemViewModel>> GetFavoritesAsync()
        {
            return Docs(await _rpc.CallObjAsync(Tl.New("messages.getFavedStickers", "hash", 0L), 15000), "stickers");
        }

        public async Task<List<MessageItemViewModel>> GetSavedGifsAsync()
        {
            return Docs(await _rpc.CallObjAsync(Tl.New("messages.getSavedGifs", "hash", 0L), 15000), "gifs");
        }

        public async Task<List<StickerSetItem>> GetInstalledSetsAsync()
        {
            var r = await _rpc.CallObjAsync(Tl.New("messages.getAllStickers", "hash", 0L), 15000);
            var list = new List<StickerSetItem>();
            if (r == null) return list;
            foreach (var s in r.Objs("sets"))
            {
                if (s.Flag("archived")) continue;
                list.Add(new StickerSetItem { Id = s.Long("id"), AccessHash = s.Long("access_hash"), Title = s.Str("title"), Count = s.Int("count") });
            }
            return list;
        }

        public async Task<List<MessageItemViewModel>> GetSetAsync(long id, long accessHash)
        {
            var r = await _rpc.CallObjAsync(Tl.New("messages.getStickerSet",
                "stickerset", Tl.New("inputStickerSetID", "id", id, "access_hash", accessHash), "hash", 0), 15000);
            return Docs(r, "documents");
        }

        /// <summary>Sends a sticker or GIF this account already has (no upload).</summary>
        public async Task SendDocumentAsync(long peerId, long accessHash, int peerType, MessageItemViewModel doc, int replyToMsgId)
        {
            var call = Tl.New("messages.sendMedia",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "media", Tl.New("inputMediaDocument", "id", Tl.New("inputDocument",
                    "id", doc.DocumentId, "access_hash", doc.DocumentAccessHash, "file_reference", doc.DocumentFileReference ?? new byte[0])),
                "message", "", "random_id", TgApi.RandomId());
            TgApi.SetReplyTo(call, peerId, replyToMsgId);
            await _rpc.CallAsync(call);
        }
    }
}
