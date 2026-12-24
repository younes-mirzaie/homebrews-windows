using System;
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

        public async Task SendPhotoMessageAsync(long peerId, long accessHash, int peerType, long fileId, int totalParts, byte[] photoBytes, string caption = "")
        {
            var file = Tl.New("inputFile", "id", fileId, "parts", totalParts,
                "name", "photo.jpg", "md5_checksum", ComputeMd5Hex(photoBytes));
            var call = Tl.New("messages.sendMedia",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType),
                "media", Tl.New("inputMediaUploadedPhoto", "file", file),
                "message", caption ?? "",
                "random_id", TgApi.RandomId());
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
