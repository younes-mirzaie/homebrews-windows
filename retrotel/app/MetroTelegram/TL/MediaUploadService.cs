using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

namespace MetroTelegram.TL
{
    public class MediaUploadService
    {
        private readonly TelegramRpcEngine _rpcEngine;
        private const int ChunkSize = 32768;

        public MediaUploadService(TelegramRpcEngine rpcEngine)
        {
            _rpcEngine = rpcEngine;
        }

        public async Task<long> UploadPhotoBytesAsync(byte[] fileBytes, Action<int, int> progressCallback = null)
        {
            if (fileBytes == null || fileBytes.Length == 0)
                throw new ArgumentException("The file is empty.");

            long fileId = TgApi.RandomId();
            int totalParts = (fileBytes.Length + ChunkSize - 1) / ChunkSize;

            for (int part = 0; part < totalParts; part++)
            {
                int offset = part * ChunkSize;
                int count = Math.Min(ChunkSize, fileBytes.Length - offset);
                byte[] partBytes = new byte[count];
                Buffer.BlockCopy(fileBytes, offset, partBytes, 0, count);

                await _rpcEngine.CallAsync(Tl.New("upload.saveFilePart",
                    "file_id", fileId, "file_part", part, "bytes", partBytes), 15000);
                if (progressCallback != null) progressCallback(part + 1, totalParts);
            }
            return fileId;
        }

        /// <summary>Uploads any file; files over 10 MB use Telegram's big-file parts (512 KB).</summary>
        public async Task<TlObject> UploadFileAsync(byte[] fileBytes, string name, Action<int, int> progressCallback = null)
        {
            if (fileBytes == null || fileBytes.Length == 0) throw new ArgumentException("The file is empty.");
            bool big = fileBytes.Length > 10 * 1024 * 1024;
            int chunk = big ? 512 * 1024 : 128 * 1024;
            long fileId = TgApi.RandomId();
            int total = (fileBytes.Length + chunk - 1) / chunk;
            for (int part = 0; part < total; part++)
            {
                int offset = part * chunk;
                int count = Math.Min(chunk, fileBytes.Length - offset);
                byte[] partBytes = new byte[count];
                Buffer.BlockCopy(fileBytes, offset, partBytes, 0, count);
                TlObject call = big
                    ? Tl.New("upload.saveBigFilePart", "file_id", fileId, "file_part", part, "file_total_parts", total, "bytes", partBytes)
                    : Tl.New("upload.saveFilePart", "file_id", fileId, "file_part", part, "bytes", partBytes);
                await _rpcEngine.CallAsync(call, 30000);
                if (progressCallback != null) progressCallback(part + 1, total);
            }
            return big
                ? Tl.New("inputFileBig", "id", fileId, "parts", total, "name", name)
                : Tl.New("inputFile", "id", fileId, "parts", total, "name", name, "md5_checksum", "");
        }

        public async Task SendFileAsync(long peerId, long accessHash, int peerType, TlObject file, string name, string mime, string caption = "")
        {
            var media = Tl.New("inputMediaUploadedDocument",
                "force_file", true,
                "file", file,
                "mime_type", string.IsNullOrEmpty(mime) ? "application/octet-stream" : mime,
                "attributes", new List<object> { Tl.New("documentAttributeFilename", "file_name", name) });
            await _rpcEngine.CallAsync(TgApi.InTopic(peerId, Tl.New("messages.sendMedia",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "media", media, "message", caption ?? "", "random_id", TgApi.RandomId())), 60000);
        }

        /// <summary>Sends 2 to 10 photos as one album; the caption goes on the first.</summary>
        public async Task SendAlbumAsync(long peerId, long accessHash, int peerType, IList<byte[]> jpegs, string caption = "")
        {
            var peer = TgApi.InputPeer(peerId, accessHash, peerType);
            var items = new List<object>();
            for (int i = 0; i < jpegs.Count; i++)
            {
                var file = await UploadFileAsync(jpegs[i], "photo" + i + ".jpg");
                var media = await _rpcEngine.CallObjAsync(Tl.New("messages.uploadMedia",
                    "peer", peer, "media", Tl.New("inputMediaUploadedPhoto", "file", file)), 60000);
                var photo = media != null ? media.Obj("photo") : null;
                if (photo == null || !photo.Is("photo")) throw new InvalidOperationException("Telegram didn't accept one of the photos.");
                items.Add(Tl.New("inputSingleMedia",
                    "media", Tl.New("inputMediaPhoto", "id", Tl.New("inputPhoto",
                        "id", photo.Long("id"), "access_hash", photo.Long("access_hash"), "file_reference", photo.Bytes("file_reference"))),
                    "random_id", TgApi.RandomId(),
                    "message", i == 0 ? (caption ?? "") : ""));
            }
            await _rpcEngine.CallAsync(TgApi.InTopic(peerId, Tl.New("messages.sendMultiMedia", "peer", peer, "multi_media", items)), 60000);
        }

        /// <summary>Sends an MP4 as a video (round = a round video message, square and up to a minute).</summary>
        public async Task SendVideoAsync(long peerId, long accessHash, int peerType, TlObject file, TlObject thumb,
            int width, int height, double seconds, bool round, string name, string caption = "")
        {
            var video = Tl.New("documentAttributeVideo", "supports_streaming", true, "duration", seconds, "w", width, "h", height);
            if (round) video["round_message"] = true;
            var attributes = new List<object> { video };
            if (!round) attributes.Add(Tl.New("documentAttributeFilename", "file_name", name ?? "video.mp4"));
            var media = Tl.New("inputMediaUploadedDocument", "file", file, "mime_type", "video/mp4", "attributes", attributes);
            if (thumb != null) media["thumb"] = thumb;
            await _rpcEngine.CallAsync(TgApi.InTopic(peerId, Tl.New("messages.sendMedia",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "media", media, "message", round ? "" : (caption ?? ""), "random_id", TgApi.RandomId())), 120000);
        }

        /// <summary>Sends an OGG Opus recording as a voice message.</summary>
        public async Task SendVoiceAsync(long peerId, long accessHash, int peerType, byte[] ogg, int seconds)
        {
            var file = await UploadFileAsync(ogg, "voice.ogg");
            var media = Tl.New("inputMediaUploadedDocument",
                "file", file,
                "mime_type", "audio/ogg",
                "attributes", new List<object> { Tl.New("documentAttributeAudio", "voice", true, "duration", seconds) });
            await _rpcEngine.CallAsync(TgApi.InTopic(peerId, Tl.New("messages.sendMedia",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "media", media, "message", "", "random_id", TgApi.RandomId())), 60000);
        }

        public async Task SendPhotoMessageAsync(long peerId, long accessHash, int peerType, long fileId, int totalParts, byte[] photoBytes, string caption = "", int ttlSeconds = 0)
        {
            var file = Tl.New("inputFile", "id", fileId, "parts", totalParts,
                "name", "photo.jpg", "md5_checksum", ComputeMd5Hex(photoBytes));
            var uploaded = Tl.New("inputMediaUploadedPhoto", "file", file);
            if (ttlSeconds > 0) uploaded["ttl_seconds"] = ttlSeconds;
            var call = TgApi.InTopic(peerId, Tl.New("messages.sendMedia",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "media", uploaded,
                "message", caption ?? "",
                "random_id", TgApi.RandomId()));
            await _rpcEngine.CallAsync(call, 25000);
        }

        private static string ComputeMd5Hex(byte[] data)
        {
            if (data == null || data.Length == 0) return "";
            var digest = new Org.BouncyCastle.Crypto.Digests.MD5Digest();
            digest.BlockUpdate(data, 0, data.Length);
            byte[] hash = new byte[16];
            digest.DoFinal(hash, 0);
            var sb = new StringBuilder();
            for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
            return sb.ToString();
        }
    }
}
