using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using MetroTelegram.Crypto;
using MetroTelegram.Transport;

namespace MetroTelegram.TL
{
    public class MediaService
    {
        private readonly TelegramRpcEngine _defaultRpcEngine;
        private static readonly Dictionary<string, byte[]> _rawImageCache = new Dictionary<string, byte[]>();
        private static readonly Dictionary<int, TelegramRpcEngine> _dcEngines = new Dictionary<int, TelegramRpcEngine>();
        private static readonly SemaphoreSlim _dcLock = new SemaphoreSlim(1, 1);

        public MediaService(TelegramRpcEngine rpcEngine)
        {
            _defaultRpcEngine = rpcEngine;
        }

        public Task<byte[]> LoadAvatarBytesAsync(long peerId, long accessHash, int peerType, long photoId)
        {
            if (photoId == 0 || peerId == 0) return Task.FromResult<byte[]>(null);
            var location = Tl.New("inputPeerPhotoFileLocation",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "photo_id", photoId);
            return LoadFileAsync(string.Format("avatar_{0}_{1}", peerId, photoId), location, 65536, 10000);
        }

        public Task<byte[]> LoadPhotoBytesAsync(long photoId, long accessHash, byte[] fileReference, string thumbSize = "m")
        {
            if (photoId == 0 || fileReference == null || fileReference.Length == 0) return Task.FromResult<byte[]>(null);
            var location = Tl.New("inputPhotoFileLocation",
                "id", photoId, "access_hash", accessHash, "file_reference", fileReference, "thumb_size", thumbSize ?? "m");
            return LoadFileAsync(string.Format("{0}_{1}", photoId, thumbSize), location, 131072, 15000);
        }

        /// <summary>A whole static sticker (a small WebP file), cached like photos.</summary>
        public Task<byte[]> LoadStickerAsync(long id, long accessHash, byte[] fileReference)
        {
            var location = Tl.New("inputDocumentFileLocation",
                "id", id, "access_hash", accessHash, "file_reference", fileReference ?? new byte[0], "thumb_size", "");
            return LoadFileAsync("sticker" + id, location, 131072, 15000);
        }

        /// <summary>A small preview picture of a document (video, GIF), cached like photos.</summary>
        public Task<byte[]> LoadDocumentThumbAsync(long id, long accessHash, byte[] fileReference, string thumbType)
        {
            if (id == 0 || string.IsNullOrEmpty(thumbType)) return Task.FromResult<byte[]>(null);
            var location = Tl.New("inputDocumentFileLocation",
                "id", id, "access_hash", accessHash, "file_reference", fileReference ?? new byte[0], "thumb_size", thumbType);
            return LoadFileAsync(string.Format("doc{0}_{1}", id, thumbType), location, 131072, 15000);
        }

        /// <summary>A whole document (file, voice, video), 512 KB at a time. Not cached: files can be big.</summary>
        public async Task<byte[]> LoadDocumentBytesAsync(long id, long accessHash, byte[] fileReference, long size, Action<long, long> progress = null)
        {
            var location = Tl.New("inputDocumentFileLocation",
                "id", id, "access_hash", accessHash, "file_reference", fileReference ?? new byte[0], "thumb_size", "");
            const int chunk = 512 * 1024;
            TelegramRpcEngine engine = _defaultRpcEngine;
            for (int hop = 0; hop < 3; hop++)
            {
                try
                {
                    var data = new System.IO.MemoryStream();
                    long offset = 0;
                    while (true)
                    {
                        var file = await engine.CallObjAsync(Tl.New("upload.getFile",
                            "location", location, "offset", offset, "limit", chunk), 30000);
                        if (file == null || !file.Is("upload.file")) break;
                        byte[] part = file.Bytes("bytes") ?? new byte[0];
                        data.Write(part, 0, part.Length);
                        offset += part.Length;
                        if (progress != null) progress(offset, size);
                        if (part.Length < chunk) break;
                    }
                    return data.ToArray();
                }
                catch (InvalidOperationException ex)
                {
                    if (!ex.Message.Contains("FILE_MIGRATE_")) throw;
                    engine = await GetOrCreateDcEngineAsync(TgApi.ExtractDc(ex.Message, 4));
                }
            }
            throw new InvalidOperationException("Telegram kept moving the file to another server. Try again.");
        }

        // Downloads a whole file in 128 KB chunks (photos are well under the 10 MB chunk cap),
        // following FILE_MIGRATE_X to the file's data center.
        private async Task<byte[]> LoadFileAsync(string cacheKey, TlObject location, int chunk, int timeoutMs)
        {
            lock (_rawImageCache)
            {
                byte[] cached;
                if (_rawImageCache.TryGetValue(cacheKey, out cached)) return cached;
            }

            TelegramRpcEngine engine = _defaultRpcEngine;
            for (int hop = 0; hop < 3; hop++)
            {
                try
                {
                    var data = new System.IO.MemoryStream();
                    long offset = 0;
                    while (true)
                    {
                        var file = await engine.CallObjAsync(Tl.New("upload.getFile",
                            "location", location, "offset", offset, "limit", chunk), timeoutMs);
                        if (file == null || !file.Is("upload.file")) break;
                        byte[] part = file.Bytes("bytes") ?? new byte[0];
                        data.Write(part, 0, part.Length);
                        if (part.Length < chunk || data.Length > 20 * 1024 * 1024) break;
                        offset += part.Length;
                    }
                    byte[] bytes = data.ToArray();
                    if (bytes.Length == 0) return null;
                    lock (_rawImageCache) _rawImageCache[cacheKey] = bytes;
                    return bytes;
                }
                catch (InvalidOperationException ex)
                {
                    if (ex.Message.Contains("FILE_MIGRATE_"))
                    {
                        engine = await GetOrCreateDcEngineAsync(TgApi.ExtractDc(ex.Message, 4));
                        continue;
                    }
                    Debug.WriteLine("[MediaService] " + cacheKey + ": " + ex.Message);
                    return null;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[MediaService] " + cacheKey + " network: " + ex.Message);
                    return null;
                }
            }
            return null;
        }

        /// <summary>Forgets the file-server connections, which are signed in as the previous account.</summary>
        public static void ForgetConnections()
        {
            lock (_dcEngines) { _dcEngines.Clear(); }
            lock (_rawImageCache) { _rawImageCache.Clear(); }
        }

        private async Task<TelegramRpcEngine> GetOrCreateDcEngineAsync(int dcId)
        {
            await _dcLock.WaitAsync();
            try
            {
                TelegramRpcEngine existing;
                if (_dcEngines.TryGetValue(dcId, out existing)) return existing;

                DataCenter dc = DataCenter.GetDc(dcId);
                var transport = new MtprotoTcpTransport();
                await transport.ConnectAsync(dc);

                var tempStorage = new AuthKeyStorage(isInMemoryOnly: true);
                tempStorage.CurrentDcId = dcId;
                await new AuthKeyHandshake(transport).ExecuteAsync(tempStorage);

                var engine = new TelegramRpcEngine(transport, tempStorage);
                await engine.CallAsync(Tl.New("help.getConfig"), 25000, wrapInitConnection: true);

                var exported = await _defaultRpcEngine.CallObjAsync(Tl.New("auth.exportAuthorization", "dc_id", dcId));
                if (exported != null && exported.Is("auth.exportedAuthorization"))
                {
                    await engine.CallAsync(Tl.New("auth.importAuthorization",
                        "id", exported.Long("id"), "bytes", exported.Bytes("bytes")));
                }

                _dcEngines[dcId] = engine;
                return engine;
            }
            finally
            {
                _dcLock.Release();
            }
        }
    }
}
