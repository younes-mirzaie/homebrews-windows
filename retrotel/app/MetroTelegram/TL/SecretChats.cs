// Secret chats: end-to-end encrypted one-to-one chats (https://core.telegram.org/api/end-to-end).
// The two phones agree on a key with Diffie-Hellman; Telegram only passes on encrypted blobs and
// keeps nothing, so the messages live on this phone alone (sealed like the login key).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MetroTelegram.Crypto;
using Org.BouncyCastle.Math;

namespace MetroTelegram.TL
{
    public sealed class SecretChat
    {
        public int Id;
        public long AccessHash;
        public long PeerId;           // the other person's user id
        public string Title;
        public bool IsCreator;        // we started it
        public int State;             // 0 waiting for the other phone, 1 ready, 2 ended
        public byte[] Key;            // 256 bytes once ready
        public long Fingerprint;
        public byte[] MyExponent;     // our DH secret, only while waiting
        public int PeerLayer = 46;
        public int InCount, OutCount; // messages received and sent (for seq numbers)
        public int Ttl;               // self-destruct timer for new messages, seconds (0: off)
        public int Date;
        public readonly List<SecretMessage> Messages = new List<SecretMessage>();

        public SecretMessage Last { get { return Messages.Count > 0 ? Messages[Messages.Count - 1] : null; } }
        public int Unread { get { return Messages.Count(m => !m.Out && !m.Read && !m.IsService); } }
    }

    public sealed class SecretMessage
    {
        public long RandomId;
        public bool Out, Read, IsService;
        public string Text;
        public int Date;
        public int Ttl;
        public int ExpireAt;          // unix time when it disappears (0: not counting yet)
    }

    public class SecretChatEventArgs : EventArgs
    {
        public SecretChat Chat;
        public SecretMessage Message;   // null when only the chat changed
    }

    public static class SecretChats
    {
        public const int MyLayer = 144;
        const string TelegramPrime =
            "C71CAEB9C6B1C9048E6C522F70F13F73980D40238E3E21C14934D037563D930F48198A0AA7C14058229493D22530F4DBFA336F6E0AC925139543AED44CCE7C3720FD51F69458705AC68CD4FE6B6B13ABDC9746512969328454F18FAF8C595F642477FE96BB2A941D5BCD1D4AC8CC49880708FA9B378E3C4F3A9060BEE67CF9A4A4A695811051907E162753B56B0F6B410DBA74D8A84B2A14B3144E0EF1284754FD17ED950D5965B4B9DD46582DB1178D169C6BC465B0D6FF9CA3928FEF5B9AE4E418FC15E83EBEA0F87FA9FF5EED70050DED2849F47BF959D956850CE929851F0D8115F635B105EE2E4E15D04B2454BF6F4FADF034B10403119CD8E3B92FCC5B";

        /// <summary>Where the chats are kept: the front end supplies file reading and writing.</summary>
        public static Func<string, byte[]> ReadFile;
        public static Action<string, byte[]> WriteFile;

        /// <summary>A chat or one of its messages changed (raised on a background thread).</summary>
        public static event EventHandler<SecretChatEventArgs> Changed;
        /// <summary>The other person is typing in this secret chat.</summary>
        public static event EventHandler<SecretChatEventArgs> Typing;

        static readonly object _lock = new object();
        static List<SecretChat> _chats;
        static int _slot = -1;
        static int _pts, _date, _qts;
        static bool _attached;
        static byte[] _dhPrime;
        static int _dhG, _dhVersion;

        // ---------------- the list, kept on the phone ----------------

        public static List<SecretChat> All
        {
            get { lock (_lock) { EnsureLoaded(); return _chats.ToList(); } }
        }

        public static SecretChat Find(int id)
        {
            lock (_lock) { EnsureLoaded(); return _chats.FirstOrDefault(c => c.Id == id); }
        }

        static string FileName { get { return "secretchats_" + TgSession.Storage.Slot + ".bin"; } }

        static void EnsureLoaded()
        {
            int slot = TgSession.Storage != null ? TgSession.Storage.Slot : 0;
            if (_chats != null && slot == _slot) return;
            _slot = slot;
            _chats = new List<SecretChat>();
            _pts = _date = _qts = 0;
            byte[] data = null;
            try { data = ReadFile != null ? ReadFile(FileName) : null; } catch { }
            if (data == null) return;
            try
            {
                data = SecureStore.Unseal(data);
                if (data == null) return;
                using (var r = new BinaryReader(new MemoryStream(data)))
                {
                    if (r.ReadInt32() != 1) return;
                    _pts = r.ReadInt32(); _date = r.ReadInt32(); _qts = r.ReadInt32();
                    int n = r.ReadInt32();
                    for (int i = 0; i < n; i++)
                    {
                        var c = new SecretChat
                        {
                            Id = r.ReadInt32(), AccessHash = r.ReadInt64(), PeerId = r.ReadInt64(), Title = r.ReadString(),
                            IsCreator = r.ReadBoolean(), State = r.ReadInt32(), Key = Bytes(r), Fingerprint = r.ReadInt64(),
                            MyExponent = Bytes(r), PeerLayer = r.ReadInt32(), InCount = r.ReadInt32(), OutCount = r.ReadInt32(),
                            Ttl = r.ReadInt32(), Date = r.ReadInt32()
                        };
                        int m = r.ReadInt32();
                        for (int j = 0; j < m; j++)
                            c.Messages.Add(new SecretMessage
                            {
                                RandomId = r.ReadInt64(), Out = r.ReadBoolean(), Read = r.ReadBoolean(), IsService = r.ReadBoolean(),
                                Text = r.ReadString(), Date = r.ReadInt32(), Ttl = r.ReadInt32(), ExpireAt = r.ReadInt32()
                            });
                        _chats.Add(c);
                    }
                }
            }
            catch (Exception ex) { Debug.WriteLine("[SecretChats] couldn't read: " + ex.Message); }
        }

        static byte[] Bytes(BinaryReader r) { int n = r.ReadInt32(); return n < 0 ? null : r.ReadBytes(n); }
        static void Bytes(BinaryWriter w, byte[] b) { if (b == null) w.Write(-1); else { w.Write(b.Length); w.Write(b); } }

        static void Save()
        {
            if (WriteFile == null || _chats == null) return;
            using (var ms = new MemoryStream())
            {
                using (var w = new BinaryWriter(ms))
                {
                    w.Write(1);
                    w.Write(_pts); w.Write(_date); w.Write(_qts);
                    w.Write(_chats.Count);
                    foreach (var c in _chats)
                    {
                        w.Write(c.Id); w.Write(c.AccessHash); w.Write(c.PeerId); w.Write(c.Title ?? "");
                        w.Write(c.IsCreator); w.Write(c.State); Bytes(w, c.Key); w.Write(c.Fingerprint);
                        Bytes(w, c.MyExponent); w.Write(c.PeerLayer); w.Write(c.InCount); w.Write(c.OutCount);
                        w.Write(c.Ttl); w.Write(c.Date);
                        w.Write(c.Messages.Count);
                        foreach (var m in c.Messages)
                        {
                            w.Write(m.RandomId); w.Write(m.Out); w.Write(m.Read); w.Write(m.IsService);
                            w.Write(m.Text ?? ""); w.Write(m.Date); w.Write(m.Ttl); w.Write(m.ExpireAt);
                        }
                    }
                }
                try { WriteFile(FileName, SecureStore.Seal(ms.ToArray())); }
                catch (Exception ex) { Debug.WriteLine("[SecretChats] couldn't save: " + ex.Message); }
            }
        }

        static void Raise(SecretChat c, SecretMessage m)
        {
            var h = Changed;
            if (h != null) h(null, new SecretChatEventArgs { Chat = c, Message = m });
        }

        /// <summary>Starts listening for secret chat updates (once).</summary>
        public static void Attach()
        {
            if (_attached) return;
            _attached = true;
            UpdatesService.EncryptedUpdate += (s, e) =>
            {
                try { var t = HandleAsync(e.Update, e.Peers); }
                catch (Exception ex) { Debug.WriteLine("[SecretChats] update: " + ex.Message); }
            };
        }

        // ---------------- key exchange ----------------

        static async Task<BigInteger> DhPrimeAsync()
        {
            var cfg = await TgSession.RpcEngine.CallObjAsync(Tl.New("messages.getDhConfig", "version", _dhVersion, "random_length", 0));
            if (cfg.Is("messages.dhConfig"))
            {
                byte[] p = cfg.Bytes("p");
                int g = cfg.Int("g");
                CheckPrime(p, g);
                _dhPrime = p; _dhG = g; _dhVersion = cfg.Int("version");
            }
            if (_dhPrime == null) throw new InvalidDataException("Telegram sent no key exchange settings.");
            return new BigInteger(1, _dhPrime);
        }

        static void CheckPrime(byte[] p, int g)
        {
            var prime = new BigInteger(1, p);
            if (g < 2 || g > 7) throw new InvalidDataException("Unsafe key exchange settings.");
            if (prime.BitLength != 2048) throw new InvalidDataException("Unsafe key exchange settings.");
            if (prime.Equals(new BigInteger(TelegramPrime, 16))) return;
            // not the usual prime: check it really is a safe prime
            if (!prime.IsProbablePrime(30) || !prime.Subtract(BigInteger.One).ShiftRight(1).IsProbablePrime(30))
                throw new InvalidDataException("Unsafe key exchange settings.");
        }

        static void CheckPublic(BigInteger ga, BigInteger p)
        {
            var low = BigInteger.One.ShiftLeft(2048 - 64);
            if (ga.CompareTo(BigInteger.One) <= 0 || ga.CompareTo(p.Subtract(BigInteger.One)) >= 0
                || ga.CompareTo(low) <= 0 || ga.CompareTo(p.Subtract(low)) >= 0)
                throw new InvalidDataException("The other phone sent an unsafe key.");
        }

        static byte[] RandomBytes(int n)
        {
            var b = new byte[n];
            using (var rng = Rng.Create()) rng.GetBytes(b);
            return b;
        }

        static byte[] Pad256(BigInteger v)
        {
            byte[] b = v.ToByteArrayUnsigned();
            if (b.Length == 256) return b;
            var r = new byte[256];
            Buffer.BlockCopy(b, 0, r, 256 - b.Length, b.Length);
            return r;
        }

        public static long KeyFingerprint(byte[] key)
        {
            using (var sha1 = Hashes.Sha1())
                return BitConverter.ToInt64(sha1.ComputeHash(key), 12);
        }

        /// <summary>Asks this person for a secret chat. It opens once their phone answers.</summary>
        public static async Task<SecretChat> StartAsync(long userId, long accessHash, string title)
        {
            Attach();
            await TgSession.EnsureConnectedAsync();
            var p = await DhPrimeAsync();
            byte[] a = RandomBytes(256);
            var ga = BigInteger.ValueOf(_dhG).ModPow(new BigInteger(1, a), p);
            CheckPublic(ga, p);
            int randomId = BitConverter.ToInt32(RandomBytes(4), 0);
            var chat = await TgSession.RpcEngine.CallObjAsync(Tl.New("messages.requestEncryption",
                "user_id", TgApi.InputUser(userId, accessHash), "random_id", randomId, "g_a", Pad256(ga)));
            var c = new SecretChat
            {
                Id = chat.Int("id"), AccessHash = chat.Long("access_hash"), PeerId = userId, Title = title,
                IsCreator = true, State = 0, MyExponent = a, Date = chat.Int("date")
            };
            lock (_lock) { EnsureLoaded(); _chats.RemoveAll(x => x.Id == c.Id); _chats.Add(c); Save(); }
            Raise(c, null);
            return c;
        }

        static async Task AcceptAsync(TlObject req, Dictionary<long, PeerInfo> peers)
        {
            var p = await DhPrimeAsync();
            var ga = new BigInteger(1, req.Bytes("g_a"));
            CheckPublic(ga, p);
            byte[] b = RandomBytes(256);
            var bb = new BigInteger(1, b);
            var gb = BigInteger.ValueOf(_dhG).ModPow(bb, p);
            byte[] key = Pad256(ga.ModPow(bb, p));
            long fp = KeyFingerprint(key);
            long adminId = req.Long("admin_id");
            PeerInfo who;
            string title = peers != null && peers.TryGetValue(adminId, out who) ? who.Title : TgSession.GetUserName(adminId);
            await TgSession.RpcEngine.CallObjAsync(Tl.New("messages.acceptEncryption",
                "peer", Tl.New("inputEncryptedChat", "chat_id", req.Int("id"), "access_hash", req.Long("access_hash")),
                "g_b", Pad256(gb), "key_fingerprint", fp));
            var c = new SecretChat
            {
                Id = req.Int("id"), AccessHash = req.Long("access_hash"), PeerId = adminId, Title = title,
                IsCreator = false, State = 1, Key = key, Fingerprint = fp, Date = req.Int("date")
            };
            lock (_lock) { EnsureLoaded(); _chats.RemoveAll(x => x.Id == c.Id); _chats.Add(c); Save(); }
            Raise(c, null);
            await SendServiceAsync(c, Tl.New("decryptedMessageActionNotifyLayer", "layer", MyLayer));
        }

        // ---------------- updates ----------------

        static async Task HandleAsync(TlObject u, Dictionary<long, PeerInfo> peers)
        {
            switch (u.Name)
            {
                case "updateEncryption":
                    await OnChatAsync(u.Obj("chat"), peers);
                    break;
                case "updateNewEncryptedMessage":
                    OnMessage(u.Obj("message"));
                    lock (_lock) { if (u.Int("qts") > _qts) { _qts = u.Int("qts"); Save(); } }
                    try { await TgSession.RpcEngine.CallAsync(Tl.New("messages.receivedQueue", "max_qts", u.Int("qts")), 10000); } catch { }
                    break;
                case "updateEncryptedChatTyping":
                {
                    var c = Find(u.Int("chat_id"));
                    var h = Typing;
                    if (c != null && h != null) h(null, new SecretChatEventArgs { Chat = c });
                    break;
                }
                case "updateEncryptedMessagesRead":
                {
                    var c = Find(u.Int("chat_id"));
                    if (c == null) break;
                    int maxDate = u.Int("max_date"), now = Now();
                    lock (_lock)
                    {
                        foreach (var m in c.Messages)
                            if (m.Out && m.Date <= maxDate && !m.Read)
                            {
                                m.Read = true;
                                if (m.Ttl > 0 && m.ExpireAt == 0) m.ExpireAt = now + m.Ttl;
                            }
                        Save();
                    }
                    Raise(c, null);
                    break;
                }
            }
        }

        static async Task OnChatAsync(TlObject chat, Dictionary<long, PeerInfo> peers)
        {
            if (chat == null) return;
            if (chat.Is("encryptedChatRequested")) { await AcceptAsync(chat, peers); return; }
            var c = Find(chat.Int("id"));
            if (c == null) return;
            if (chat.Is("encryptedChat") && c.State == 0 && c.MyExponent != null)
            {
                var p = await DhPrimeAsync();
                var gb = new BigInteger(1, chat.Bytes("g_a_or_b"));
                CheckPublic(gb, p);
                byte[] key = Pad256(gb.ModPow(new BigInteger(1, c.MyExponent), p));
                long fp = KeyFingerprint(key);
                lock (_lock)
                {
                    if (fp != chat.Long("key_fingerprint")) { c.State = 2; }
                    else { c.Key = key; c.Fingerprint = fp; c.State = 1; }
                    c.MyExponent = null;
                    Save();
                }
                Raise(c, null);
                if (c.State == 1) await SendServiceAsync(c, Tl.New("decryptedMessageActionNotifyLayer", "layer", MyLayer));
                else await DiscardAsync(c, false);
            }
            else if (chat.Is("encryptedChatDiscarded"))
            {
                lock (_lock)
                {
                    c.State = 2;
                    c.MyExponent = null;
                    if (chat.Flag("history_deleted")) c.Messages.Clear();
                    Save();
                }
                Raise(c, null);
            }
        }

        static void OnMessage(TlObject em)
        {
            if (em == null) return;
            var c = Find(em.Int("chat_id"));
            if (c == null || c.Key == null) return;
            TlObject layer;
            try { layer = Decrypt(c, em.Bytes("bytes")); }
            catch (Exception ex) { Debug.WriteLine("[SecretChats] couldn't decrypt: " + ex.Message); return; }
            if (layer == null) return;
            TlObject dm = layer.Is("decryptedMessageLayer") ? layer.Obj("message") : layer;
            lock (_lock)
            {
                if (layer.Is("decryptedMessageLayer"))
                {
                    int peerLayer = layer.Int("layer");
                    if (peerLayer > c.PeerLayer) c.PeerLayer = peerLayer;
                    int theirSeq = layer.Int("out_seq_no");
                    int count = theirSeq / 2 + 1;
                    if (count > c.InCount) c.InCount = count;
                }
                else c.InCount++;
            }
            int date = em.Int("date");
            if (dm.Is("decryptedMessage")) Add(c, new SecretMessage
            {
                RandomId = dm.Long("random_id"), Text = MessageText(dm), Date = date, Ttl = dm.Int("ttl")
            });
            else if (dm.Is("decryptedMessageService")) OnService(c, dm.Obj("action"), date);
        }

        static string MessageText(TlObject dm)
        {
            string text = dm.Str("message") ?? "";
            var media = dm.Obj("media");
            if (media == null || media.Is("decryptedMessageMediaEmpty")) return text;
            string label;
            switch (media.Name)
            {
                case "decryptedMessageMediaPhoto": label = "[Photo]"; text = media.Str("caption") ?? text; break;
                case "decryptedMessageMediaVideo": label = "[Video]"; text = media.Str("caption") ?? text; break;
                case "decryptedMessageMediaDocument": label = "[File]"; break;
                case "decryptedMessageMediaExternalDocument": label = "[Sticker]"; break;
                case "decryptedMessageMediaAudio": label = "[Voice message]"; break;
                case "decryptedMessageMediaGeoPoint": label = "[Location]"; break;
                case "decryptedMessageMediaVenue": label = "[Location] " + media.Str("title"); break;
                case "decryptedMessageMediaContact": label = "[Contact] " + (media.Str("first_name") + " " + media.Str("last_name")).Trim(); break;
                case "decryptedMessageMediaWebPage": label = media.Str("url"); break;
                default: label = "[Message]"; break;
            }
            if (label.StartsWith("[") && label.EndsWith("]") && media.Name != "decryptedMessageMediaWebPage")
                label += " (RetroTel can't show this in secret chats yet)";
            return string.IsNullOrEmpty(text) || text == label ? label : label + " " + text;
        }

        static void OnService(SecretChat c, TlObject action, int date)
        {
            if (action == null) return;
            switch (action.Name)
            {
                case "decryptedMessageActionNotifyLayer":
                    lock (_lock) { c.PeerLayer = Math.Max(c.PeerLayer, action.Int("layer")); Save(); }
                    break;
                case "decryptedMessageActionSetMessageTTL":
                    lock (_lock) c.Ttl = action.Int("ttl_seconds");
                    Add(c, new SecretMessage { RandomId = TgApi.RandomId(), IsService = true, Read = true, Date = date, Text = TtlText(c.Ttl, false) });
                    break;
                case "decryptedMessageActionDeleteMessages":
                {
                    var ids = new HashSet<long>(action.Vec("random_ids").Select(o => Convert.ToInt64(o)));
                    lock (_lock) { c.Messages.RemoveAll(m => ids.Contains(m.RandomId)); Save(); }
                    Raise(c, null);
                    break;
                }
                case "decryptedMessageActionFlushHistory":
                    lock (_lock) { c.Messages.Clear(); Save(); }
                    Raise(c, null);
                    break;
                case "decryptedMessageActionScreenshotMessages":
                    Add(c, new SecretMessage { RandomId = TgApi.RandomId(), IsService = true, Read = true, Date = date, Text = c.Title + " took a screenshot" });
                    break;
                case "decryptedMessageActionReadMessages":
                {
                    var ids = new HashSet<long>(action.Vec("random_ids").Select(o => Convert.ToInt64(o)));
                    int now = Now();
                    lock (_lock)
                    {
                        foreach (var m in c.Messages)
                            if (ids.Contains(m.RandomId) && m.Out) { m.Read = true; if (m.Ttl > 0 && m.ExpireAt == 0) m.ExpireAt = now + m.Ttl; }
                        Save();
                    }
                    Raise(c, null);
                    break;
                }
                case "decryptedMessageActionTyping":
                {
                    var h = Typing;
                    if (h != null) h(null, new SecretChatEventArgs { Chat = c });
                    break;
                }
            }
        }

        public static string TtlText(int ttl, bool mine)
        {
            string who = mine ? "You" : "They";
            if (ttl <= 0) return who + " turned off the self-destruct timer";
            return who + " set messages to disappear " + TimerText(ttl) + " after they're read";
        }

        public static string TimerText(int ttl)
        {
            if (ttl < 60) return ttl + (ttl == 1 ? " second" : " seconds");
            if (ttl < 3600) return (ttl / 60) + (ttl / 60 == 1 ? " minute" : " minutes");
            if (ttl < 86400) return (ttl / 3600) + (ttl / 3600 == 1 ? " hour" : " hours");
            return (ttl / 86400) + (ttl / 86400 == 1 ? " day" : " days");
        }

        static void Add(SecretChat c, SecretMessage m)
        {
            lock (_lock)
            {
                if (c.Messages.Any(x => x.RandomId == m.RandomId)) return;
                c.Messages.Add(m);
                Save();
            }
            Raise(c, m);
        }

        static int Now() { return (int)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds; }

        // ---------------- encryption (MTProto 2.0 with the chat key) ----------------

        internal static byte[] Encrypt(SecretChat c, byte[] plain)
        {
            int total = 4 + plain.Length;
            int pad = 16 - total % 16;
            if (pad < 12) pad += 16;
            var data = new byte[total + pad];
            BitConverter.GetBytes(plain.Length).CopyTo(data, 0);
            Buffer.BlockCopy(plain, 0, data, 4, plain.Length);
            Buffer.BlockCopy(RandomBytes(pad), 0, data, total, pad);
            // the chat creator's messages use the first part of the key, the other side's the second
            bool fromCreator = c.IsCreator;
            byte[] msgKey = MtprotoKdf.ComputeMsgKey(c.Key, data, fromCreator);
            byte[] aesKey, aesIv;
            MtprotoKdf.ComputeKeys(c.Key, msgKey, fromCreator, out aesKey, out aesIv);
            byte[] enc = AesIge.Encrypt(data, aesKey, aesIv);
            var result = new byte[8 + 16 + enc.Length];
            BitConverter.GetBytes(c.Fingerprint).CopyTo(result, 0);
            Buffer.BlockCopy(msgKey, 0, result, 8, 16);
            Buffer.BlockCopy(enc, 0, result, 24, enc.Length);
            return result;
        }

        internal static TlObject Decrypt(SecretChat c, byte[] blob)
        {
            if (blob == null || blob.Length < 24 + 16 || (blob.Length - 24) % 16 != 0) throw new InvalidDataException("bad size");
            if (BitConverter.ToInt64(blob, 0) != c.Fingerprint) throw new InvalidDataException("other key");
            var msgKey = new byte[16];
            Buffer.BlockCopy(blob, 8, msgKey, 0, 16);
            var enc = new byte[blob.Length - 24];
            Buffer.BlockCopy(blob, 24, enc, 0, enc.Length);
            bool fromCreator = !c.IsCreator;
            byte[] aesKey, aesIv;
            MtprotoKdf.ComputeKeys(c.Key, msgKey, fromCreator, out aesKey, out aesIv);
            byte[] data = AesIge.Decrypt(enc, aesKey, aesIv);
            byte[] check = MtprotoKdf.ComputeMsgKey(c.Key, data, fromCreator);
            for (int i = 0; i < 16; i++) if (check[i] != msgKey[i]) throw new InvalidDataException("message key mismatch");
            int len = BitConverter.ToInt32(data, 0);
            if (len < 0 || len > data.Length - 4 || data.Length - 4 - len < 12 || data.Length - 4 - len > 1024) throw new InvalidDataException("bad length");
            var body = new byte[len];
            Buffer.BlockCopy(data, 4, body, 0, len);
            return Tl.DeserializeObject(body);
        }

        // ---------------- sending ----------------

        static TlObject Wrap(SecretChat c, TlObject message)
        {
            int outSeq, inSeq;
            lock (_lock)
            {
                outSeq = 2 * c.OutCount + (c.IsCreator ? 1 : 0);
                inSeq = 2 * c.InCount + (c.IsCreator ? 0 : 1);
                c.OutCount++;
            }
            return Tl.New("decryptedMessageLayer", "random_bytes", RandomBytes(16), "layer", MyLayer,
                "in_seq_no", inSeq, "out_seq_no", outSeq, "message", message);
        }

        static async Task SendRawAsync(SecretChat c, long randomId, TlObject message, bool service)
        {
            var wrapped = Wrap(c, message);
            byte[] blob = Encrypt(c, Tl.Serialize(wrapped));
            var peer = Tl.New("inputEncryptedChat", "chat_id", c.Id, "access_hash", c.AccessHash);
            await TgSession.RpcEngine.CallAsync(Tl.New(service ? "messages.sendEncryptedService" : "messages.sendEncrypted",
                "peer", peer, "random_id", randomId, "data", blob), 20000);
            lock (_lock) Save();
        }

        static Task SendServiceAsync(SecretChat c, TlObject action)
        {
            long id = TgApi.RandomId();
            return SendRawAsync(c, id, Tl.New("decryptedMessageService", "random_id", id, "action", action), true);
        }

        public static async Task SendTextAsync(SecretChat c, string text)
        {
            if (c.State != 1) throw new InvalidOperationException("This secret chat isn't open.");
            await TgSession.EnsureConnectedAsync();
            long id = TgApi.RandomId();
            var m = new SecretMessage { RandomId = id, Out = true, Text = text, Date = Now(), Ttl = c.Ttl };
            await SendRawAsync(c, id, Tl.New("decryptedMessage", "random_id", id, "ttl", c.Ttl, "message", text), false);
            Add(c, m);
        }

        public static async Task SetTimerAsync(SecretChat c, int ttl)
        {
            await TgSession.EnsureConnectedAsync();
            await SendServiceAsync(c, Tl.New("decryptedMessageActionSetMessageTTL", "ttl_seconds", ttl));
            lock (_lock) c.Ttl = ttl;
            Add(c, new SecretMessage { RandomId = TgApi.RandomId(), IsService = true, Read = true, Date = Now(), Text = TtlText(ttl, true) });
        }

        public static async Task SendTypingAsync(SecretChat c)
        {
            try
            {
                await TgSession.RpcEngine.CallAsync(Tl.New("messages.setEncryptedTyping",
                    "peer", Tl.New("inputEncryptedChat", "chat_id", c.Id, "access_hash", c.AccessHash), "typing", true), 5000);
            }
            catch { }
        }

        /// <summary>Marks what's on screen as read; their timers start now.</summary>
        public static async Task MarkReadAsync(SecretChat c)
        {
            int maxDate = 0, now = Now();
            bool any = false;
            lock (_lock)
            {
                foreach (var m in c.Messages)
                    if (!m.Out && !m.Read)
                    {
                        m.Read = true; any = true;
                        if (m.Ttl > 0 && m.ExpireAt == 0) m.ExpireAt = now + m.Ttl;
                        if (m.Date > maxDate) maxDate = m.Date;
                    }
                if (any) Save();
            }
            if (!any || c.State != 1) return;
            try
            {
                await TgSession.EnsureConnectedAsync();
                await TgSession.RpcEngine.CallAsync(Tl.New("messages.readEncryptedHistory",
                    "peer", Tl.New("inputEncryptedChat", "chat_id", c.Id, "access_hash", c.AccessHash), "max_date", maxDate), 10000);
            }
            catch { }
        }

        /// <summary>Drops messages whose timer ran out. True if any went.</summary>
        public static bool RemoveExpired(SecretChat c)
        {
            int now = Now();
            lock (_lock)
            {
                int n = c.Messages.RemoveAll(m => m.ExpireAt > 0 && m.ExpireAt <= now);
                if (n > 0) Save();
                return n > 0;
            }
        }

        public static async Task DeleteMessageAsync(SecretChat c, SecretMessage m)
        {
            if (c.State == 1)
            {
                await TgSession.EnsureConnectedAsync();
                await SendServiceAsync(c, Tl.New("decryptedMessageActionDeleteMessages", "random_ids", new List<object> { m.RandomId }));
            }
            lock (_lock) { c.Messages.Remove(m); Save(); }
            Raise(c, null);
        }

        /// <summary>Ends the chat on both phones and forgets it here.</summary>
        public static async Task DiscardAsync(SecretChat c, bool forget = true)
        {
            try
            {
                await TgSession.EnsureConnectedAsync();
                await TgSession.RpcEngine.CallAsync(Tl.New("messages.discardEncryption", "chat_id", c.Id, "delete_history", true), 10000);
            }
            catch { }
            lock (_lock)
            {
                c.State = 2;
                if (forget) _chats.Remove(c);
                Save();
            }
            Raise(c, null);
        }

        // ---------------- messages that came while RetroTel was closed ----------------

        /// <summary>Fetches secret chat news Telegram queued while the app was closed.</summary>
        public static async Task CatchUpAsync()
        {
            Attach();
            await TgSession.EnsureConnectedAsync();
            int pts, date, qts;
            lock (_lock) { EnsureLoaded(); pts = _pts; date = _date; qts = _qts; }
            if (pts == 0)
            {
                var st = await TgSession.RpcEngine.CallObjAsync(Tl.New("updates.getState"));
                lock (_lock) { _pts = st.Int("pts"); _date = st.Int("date"); _qts = st.Int("qts"); Save(); }
                return;
            }
            for (int round = 0; round < 10; round++)
            {
                var d = await TgSession.RpcEngine.CallObjAsync(Tl.New("updates.getDifference", "pts", pts, "date", date, "qts", qts), 30000);
                if (d.Is("updates.differenceEmpty")) { lock (_lock) { _date = d.Int("date"); Save(); } return; }
                if (d.Is("updates.differenceTooLong"))
                {
                    var st = await TgSession.RpcEngine.CallObjAsync(Tl.New("updates.getState"));
                    lock (_lock) { _pts = st.Int("pts"); _date = st.Int("date"); _qts = st.Int("qts"); Save(); }
                    return;
                }
                var peers = TgApi.IndexPeers(d);
                foreach (var u in d.Objs("other_updates"))
                    if (u.Is("updateEncryption")) await OnChatAsync(u.Obj("chat"), peers);
                foreach (var m in d.Objs("new_encrypted_messages")) OnMessage(m);
                var state = d.Obj(d.Is("updates.differenceSlice") ? "intermediate_state" : "state");
                if (state == null) return;
                pts = state.Int("pts"); date = state.Int("date"); qts = state.Int("qts");
                lock (_lock) { _pts = pts; _date = date; _qts = qts; Save(); }
                if (qts > 0) { try { await TgSession.RpcEngine.CallAsync(Tl.New("messages.receivedQueue", "max_qts", qts), 10000); } catch { } }
                if (!d.Is("updates.differenceSlice")) return;
            }
        }
    }
}
