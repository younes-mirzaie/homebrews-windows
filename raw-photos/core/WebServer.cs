// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
//
// The web side: the page (web/index.html), pairing with the code the phone shows, the list,
// thumbnails and the raws, for browsers and for the sync app (../sync). Plain http, meant for the
// home network. Nothing here changes or deletes a photo: a linked computer can only prove that it has
// an exact copy, which Clearing acts on when the person turned that on.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace RawPhotos.Core
{
    public sealed class PhotoInfo
    {
        public string Id;           // stable for the same file, changes when the file does
        public string Name;         // unique in the list
        public long Size;
        public DateTimeOffset Date;

        public static string MakeId(string path, long size, DateTimeOffset date)
        {
            using (var sha = SHA256.Create())
            {
                var h = sha.ComputeHash(Encoding.UTF8.GetBytes(path + "|" + size + "|" + date.UtcTicks));
                return BitConverter.ToString(h, 0, 10).Replace("-", "").ToLowerInvariant();
            }
        }

        /// <summary>Photos with the same name in different folders: the oldest keeps it, the others
        /// get a short mark that stays the same from one sync to the next.</summary>
        public static void MakeNamesUnique(IList<PhotoInfo> newestFirst)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = newestFirst.Count - 1; i >= 0; i--)
            {
                var p = newestFirst[i];
                if (used.Add(p.Name)) continue;
                p.Name = Path.GetFileNameWithoutExtension(p.Name) + "_" + p.Id.Substring(0, 6) + Path.GetExtension(p.Name);
                used.Add(p.Name);
            }
        }
    }

    public interface IPhotoLibrary
    {
        /// <summary>What is on the phone now, newest first.</summary>
        IList<PhotoInfo> List();
        /// <summary>A photo from the last list, or null.</summary>
        PhotoInfo Find(string id);
        /// <summary>A seekable stream, or null when the photo is gone.</summary>
        Stream Open(string id);
        /// <summary>A small upright JPEG, or null.</summary>
        byte[] Thumbnail(string id);
    }

    /// <summary>A computer or browser that may read the photos.</summary>
    public sealed class LinkedDevice
    {
        /// <summary>SHA-256 of its cookie, which also names it here.</summary>
        public string Id { get; internal set; }
        /// <summary>Empty until a device linked by an older version comes back.</summary>
        public string Name { get; internal set; }
        /// <summary>The day it was last here, UTC.</summary>
        public DateTime Seen { get; internal set; }

        internal LinkedDevice Copy() { return (LinkedDevice)MemberwiseClone(); }
    }

    /// <summary>Browsers and computers that are linked. The app stores State.</summary>
    public sealed class Pairing
    {
        const int MaxDevices = 20, MaxName = 40, TriesPerMinute = 5, TriesPerCode = 50;
        readonly object _lock = new object();
        readonly List<LinkedDevice> _devices = new List<LinkedDevice>();
        DateTime _minute;
        int _tries, _triesOnCode;

        public string Code { get; private set; }
        /// <summary>Raised, on any thread, when State must be stored or the code changed.</summary>
        public event Action Changed;

        public Pairing(string state)
        {
            var parts = (state ?? "").Split('\n');
            if (parts[0].Length == 6) Code = parts[0]; else NewCode();
            for (int i = 1; i < parts.Length; i++)
            {
                var d = parts[i].Split('\t');   // versions before 0.4 stored the id alone
                if (d[0].Length == 0) continue;
                DateTime seen;
                if (d.Length < 3 || !DateTime.TryParseExact(d[2], Day, CultureInfo.InvariantCulture, DateTimeStyles.None, out seen)) seen = default(DateTime);
                _devices.Add(new LinkedDevice { Id = d[0], Name = d.Length > 1 ? d[1] : "", Seen = seen });
            }
        }

        const string Day = "yyyy-MM-dd";

        public string State
        {
            get
            {
                lock (_lock)
                    return Code + "\n" + string.Join("\n", _devices.Select(d => d.Id + "\t" + d.Name + "\t" + d.Seen.ToString(Day, CultureInfo.InvariantCulture)));
            }
        }

        /// <summary>A copy, the latest linked first.</summary>
        public List<LinkedDevice> Devices
        {
            get { lock (_lock) { var l = _devices.Select(d => d.Copy()).ToList(); l.Reverse(); return l; } }
        }

        static string Clean(string name)
        {
            var b = new StringBuilder();
            foreach (char c in name ?? "") if (!char.IsControl(c) && b.Length < MaxName) b.Append(c);
            return b.ToString().Trim();
        }

        void Add(string token, string name)
        {
            string id = Hash(token);
            _devices.RemoveAll(d => d.Id == id);
            _devices.Add(new LinkedDevice { Id = id, Name = Clean(name), Seen = DateTime.UtcNow.Date });
            if (_devices.Count > MaxDevices) _devices.RemoveAt(0);
        }

        const string LinkPrefix = "rawphotos:link?key=";

        /// <summary>Links the computer whose QR code this is the text of. The code carries a new key
        /// that only that computer has; it then finds the phone by asking for proof of it.</summary>
        public bool Link(string scanned)
        {
            if (scanned == null || !scanned.StartsWith(LinkPrefix, StringComparison.Ordinal)) return false;
            string key = scanned.Substring(LinkPrefix.Length), name = "";
            int n = key.IndexOf("&name=", StringComparison.Ordinal);
            if (n >= 0) { name = Uri.UnescapeDataString(key.Substring(n + 6)); key = key.Substring(0, n); }
            if (key.Length != 48) return false;
            foreach (char c in key) if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) return false;
            lock (_lock) Add(key, name);
            Changed?.Invoke();
            return true;
        }

        public void Unlink(string id)
        {
            lock (_lock)
            {
                if (_devices.RemoveAll(d => d.Id == id) == 0) return;
                NewCode();   // it may have been told the old one
            }
            Changed?.Invoke();
        }

        void NewCode()
        {
            Code = (BitConverter.ToUInt32(Random(4), 0) % 1000000).ToString("D6", CultureInfo.InvariantCulture);
            _triesOnCode = 0;
        }

        static byte[] Random(int n)
        {
            var b = new byte[n];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return b;
        }

        static string Hex(byte[] b, int n) { return BitConverter.ToString(b, 0, n).Replace("-", "").ToLowerInvariant(); }

        /// <summary>Lets the sync app tell its own phone from any other before it sends its token:
        /// only a phone that knows the token can answer. Who is a short mark of the token's hash;
        /// empty when no such computer is paired here.</summary>
        internal string Prove(string who, string nonce)
        {
            if (who.Length != 16 || nonce.Length < 16 || nonce.Length > 64) return "";
            string[] all;
            lock (_lock) all = _devices.Select(d => d.Id).ToArray();
            foreach (var t in all)
            {
                var key = Convert.FromBase64String(t);
                using (var sha = SHA256.Create()) if (Hex(sha.ComputeHash(key), 8) != who) continue;
                using (var mac = new HMACSHA256(key)) return Hex(mac.ComputeHash(Encoding.UTF8.GetBytes(nonce)), 32);
            }
            return "";
        }

        static string Hash(string token)
        {
            using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(token)));
        }

        /// <summary>The cookie for a right code; null for a wrong one. Throws when tried too often.</summary>
        internal string Try(string code, string name)
        {
            string token = null;
            lock (_lock)
            {
                if (DateTime.UtcNow - _minute > TimeSpan.FromMinutes(1)) { _minute = DateTime.UtcNow; _tries = 0; }
                if (_tries >= TriesPerMinute) throw new InvalidOperationException("too many tries");
                if (code != Code)
                {
                    _tries++;
                    if (++_triesOnCode < TriesPerCode) return null;
                    NewCode();
                }
                else
                {
                    token = BitConverter.ToString(Random(24)).Replace("-", "").ToLowerInvariant();
                    Add(token, name);
                }
            }
            Changed?.Invoke();
            return token;
        }

        internal bool Knows(string token, string name)
        {
            if (string.IsNullOrEmpty(token)) return false;
            string id = Hash(token);
            name = Clean(name);
            lock (_lock)
            {
                var d = _devices.Find(x => x.Id == id);
                if (d == null) return false;
                if (d.Seen == DateTime.UtcNow.Date && (name.Length == 0 || d.Name == name)) return true;
                d.Seen = DateTime.UtcNow.Date;
                if (name.Length > 0) d.Name = name;
            }
            Changed?.Invoke();
            return true;
        }
    }

    public sealed class WebServer
    {
        const int MaxHead = 16384;
        readonly IPhotoLibrary _library;
        readonly Pairing _pairing;
        readonly byte[] _page;

        /// <summary>True when no new raw may start, because Windows is about to pause the app. Null: always free.</summary>
        public Func<bool> Closing { get; set; }

        /// <summary>What linked computers call this phone.</summary>
        public string Name { get; set; } = "";

        /// <summary>Told about proven copies. While it is off, computers aren't asked for proof.</summary>
        public Clearing Clearing { get; set; } = new Clearing(null);

        /// <summary>Raised, on a worker thread, when a raw starts (+1) and ends (-1) downloading.</summary>
        public event Action<int> Downloading;

        public WebServer(IPhotoLibrary library, Pairing pairing, byte[] page)
        {
            _library = library; _pairing = pairing; _page = page;
        }

        /// <summary>Serves one connection until it ends. Blocks; the caller closes the socket.</summary>
        public void Serve(Stream input, Stream output)
        {
            input = new BufferedInput(input);
            while (Answer(input, output)) { }
        }

        bool Answer(Stream input, Stream output)
        {
            var r = Request.Read(input);
            if (r == null) return false;
            var a = new Reply(output, r);
            if (r.Method == "POST" && r.Path == "/api/pair")
            {
                string token;
                try { token = _pairing.Try(r.Body.Trim(), r.Device); }
                catch (InvalidOperationException) { return a.Text(429, "Too many tries. Wait a minute and try again."); }
                if (token == null) return a.Text(403, "That code isn't right. Check the code on the phone.");
                a.Extra = "Set-Cookie: raws=" + token + "; Max-Age=31536000; Path=/; HttpOnly; SameSite=Strict\r\n";
                return a.Text(200, "ok");
            }
            if (r.Method == "POST" && r.Path.StartsWith("/api/copied/"))
            {
                if (!_pairing.Knows(r.Cookie("raws"), r.Device)) return a.Text(401, "Enter the code from the phone first.");
                return Copied(r, a);
            }
            if (r.Method != "GET" && r.Method != "HEAD") return a.Text(405, "Not allowed");
            if (r.Path == "/")
            {
                a.Extra = "Content-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'\r\n";
                return a.Bytes(200, "text/html; charset=utf-8", _page);
            }
            if (r.Path == "/api/hello")
            {
                string proof = _pairing.Prove(r.Query("who"), r.Query("nonce"));   // only a linked computer learns the name
                return a.Bytes(200, "application/json", Encoding.UTF8.GetBytes("{\"app\":\"Raw Photos\",\"proof\":" + Quote(proof) +
                    (proof.Length > 0 ? ",\"name\":" + Quote(Name) : "") + "}"));
            }
            if (r.Path == "/favicon.ico") return a.Text(404, "");
            if (!_pairing.Knows(r.Cookie("raws"), r.Device)) return a.Text(401, "Enter the code from the phone first.");
            if (r.Path == "/api/list") return a.Bytes(200, "application/json", Encoding.UTF8.GetBytes(ListJson()));
            if (r.Path.StartsWith("/thumb/"))
            {
                var jpeg = _library.Thumbnail(r.Path.Substring(7));
                if (jpeg == null) return a.Text(404, "");
                a.Cache = "private, max-age=31536000, immutable";   // the id changes when the file does
                return a.Bytes(200, "image/jpeg", jpeg);
            }
            if (r.Path.StartsWith("/raw/"))
            {
                if (Closing?.Invoke() == true) { a.Text(503, "The phone is pausing. Try again in a moment."); return false; }
                return Raw(r, a);
            }
            return a.Text(404, "Not found");
        }

        /// <summary>The computer sends its copy's SHA-256; only the same as the original's counts.</summary>
        bool Copied(Request r, Reply a)
        {
            if (Closing?.Invoke() == true) { a.Text(503, "The phone is pausing. Try again in a moment."); return false; }
            string id = r.Path.Substring(12), hash;
            var file = _library.Find(id) == null ? null : _library.Open(id);
            if (file == null) return a.Text(404, "This photo isn't on the phone any more.");
            Downloading?.Invoke(1);
            try
            {
                using (file)
                using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
            }
            finally { Downloading?.Invoke(-1); }
            if (r.Body.Trim() != hash) return a.Text(409, "The copy differs from the photo on the phone.");
            Clearing.Copied(id);
            return a.Text(200, "ok");
        }

        bool Raw(Request r, Reply a)
        {
            string id = r.Path.Substring(5), name = _library.Find(id)?.Name;
            var file = name == null ? null : _library.Open(id);
            if (file == null) return a.Text(404, "This photo isn't on the phone any more.");
            Downloading?.Invoke(1);
            try
            {
                using (file)
                {
                    var ascii = new StringBuilder();
                    foreach (char c in name) ascii.Append(c >= 32 && c < 127 && c != '"' && c != '\\' ? c : '_');
                    a.Extra = "Content-Disposition: attachment; filename=\"" + ascii + "\"; filename*=UTF-8''" + Uri.EscapeDataString(name) + "\r\n";
                    return a.File(file);
                }
            }
            finally { Downloading?.Invoke(-1); }
        }

        string ListJson()
        {
            var j = new StringBuilder("[");
            foreach (var p in _library.List())
            {
                if (j.Length > 1) j.Append(',');
                j.Append("{\"id\":").Append(Quote(p.Id)).Append(",\"name\":").Append(Quote(p.Name))
                 .Append(",\"size\":").Append(p.Size.ToString(CultureInfo.InvariantCulture))
                 .Append(",\"date\":").Append(p.Date.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));
                if (Clearing.Days > 0) j.Append(",\"copied\":").Append(Clearing.Has(p.Id) ? "true" : "false");
                j.Append('}');
            }
            return j.Append(']').ToString();
        }

        static string Quote(string s)
        {
            var o = new StringBuilder("\"");
            foreach (char c in s)
                if (c == '"' || c == '\\') o.Append('\\').Append(c);
                else if (c < 32 || c == 0x2028 || c == 0x2029 || c == '<') o.Append("\\u").Append(((int)c).ToString("x4"));
                else o.Append(c);
            return o.Append('"').ToString();
        }

        // ---- http ----

        sealed class Request
        {
            public string Method, Path, Body = "";
            string _query = "";
            readonly Dictionary<string, string> _headers = new Dictionary<string, string>();

            public string Header(string name) { string v; return _headers.TryGetValue(name, out v) ? v : ""; }

            /// <summary>A value from the address, for plain letters and digits only.</summary>
            public string Query(string name)
            {
                foreach (var part in _query.Split('&')) if (part.StartsWith(name + "=")) return part.Substring(name.Length + 1);
                return "";
            }

            /// <summary>What to call the computer: the name Rawzy sends, or the browser and system.</summary>
            public string Device
            {
                get
                {
                    string own = Header("x-device"), agent = Header("user-agent");
                    if (own.Length > 0) return Uri.UnescapeDataString(own);
                    if (agent.StartsWith("Go-http-client")) return "Rawzy";   // before 0.4
                    string browser = First(agent, "Edg/", "Edge", "OPR/", "Opera", "Firefox/", "Firefox", "Chrome/", "Chrome", "Safari/", "Safari") ?? "Browser";
                    string system = First(agent, "Windows", "Windows", "iPhone", "iPhone", "iPad", "iPad", "Macintosh", "Mac", "Android", "Android", "Linux", "Linux");
                    return system == null ? browser : browser + " on " + system;
                }
            }

            static string First(string text, params string[] marksAndNames)
            {
                for (int i = 0; i < marksAndNames.Length; i += 2) if (text.Contains(marksAndNames[i])) return marksAndNames[i + 1];
                return null;
            }

            public string Cookie(string name)
            {
                foreach (var part in Header("cookie").Split(';'))
                {
                    var c = part.Trim();
                    if (c.StartsWith(name + "=")) return c.Substring(name.Length + 1);
                }
                return "";
            }

            /// <summary>The next request, or null when the browser is done or talks nonsense.</summary>
            public static Request Read(Stream s)
            {
                var head = new StringBuilder();
                var b = new byte[1];
                while (true)
                {
                    if (s.Read(b, 0, 1) != 1) return null;
                    head.Append((char)b[0]);
                    int l = head.Length;
                    if (l >= 4 && b[0] == '\n' && head[l - 2] == '\r' && head[l - 3] == '\n' && head[l - 4] == '\r') break;
                    if (l > MaxHead) return null;
                }
                var lines = head.ToString().Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0) return null;
                var top = lines[0].Split(' ');
                if (top.Length != 3) return null;
                var r = new Request { Method = top[0] };
                int q = top[1].IndexOf('?');
                r.Path = q < 0 ? top[1] : top[1].Substring(0, q);
                if (q >= 0) r._query = top[1].Substring(q + 1);
                for (int i = 1; i < lines.Length; i++)
                {
                    int c = lines[i].IndexOf(':');
                    if (c > 0) r._headers[lines[i].Substring(0, c).Trim().ToLowerInvariant()] = lines[i].Substring(c + 1).Trim();
                }
                if (r.Header("transfer-encoding").Length > 0) return null;
                int length = 0;
                if (r.Header("content-length").Length > 0 &&
                    (!int.TryParse(r.Header("content-length"), NumberStyles.None, CultureInfo.InvariantCulture, out length) || length > MaxHead))
                    return null;
                if (length > 0)
                {
                    var body = new byte[length];
                    for (int got = 0; got < length;)
                    {
                        int n = s.Read(body, got, length - got);
                        if (n <= 0) return null;
                        got += n;
                    }
                    r.Body = Encoding.UTF8.GetString(body, 0, length);
                }
                return r;
            }
        }

        sealed class Reply
        {
            readonly Stream _s;
            readonly Request _r;
            public string Extra = "", Cache = "no-store";

            public Reply(Stream s, Request r) { _s = s; _r = r; }

            void Head(int status, string type, long length)
            {
                string reason = status == 200 ? "OK" : status == 206 ? "Partial Content" : "Error";
                var b = Encoding.UTF8.GetBytes("HTTP/1.1 " + status + " " + reason + "\r\nContent-Type: " + type +
                    "\r\nContent-Length: " + length.ToString(CultureInfo.InvariantCulture) + "\r\nCache-Control: " + Cache +
                    "\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n" + Extra + "\r\n");
                _s.Write(b, 0, b.Length);
            }

            public bool Text(int status, string text) { return Bytes(status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text)); }

            public bool Bytes(int status, string type, byte[] body)
            {
                Head(status, type, body.Length);
                if (_r.Method != "HEAD" && body.Length > 0) _s.Write(body, 0, body.Length);
                _s.Flush();
                return true;
            }

            public bool File(Stream f)
            {
                long size = f.Length, from = 0, to = size - 1;
                int status = 200;
                var range = _r.Header("range");
                if (range.StartsWith("bytes=") && range.IndexOf(',') < 0)
                {
                    var ends = range.Substring(6).Split('-');
                    long a, b;
                    if (ends.Length == 2 && long.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out a) && a < size)
                    {
                        from = a;
                        if (long.TryParse(ends[1], NumberStyles.None, CultureInfo.InvariantCulture, out b) && b >= a && b < size) to = b;
                        status = 206;
                        Extra += "Content-Range: bytes " + from + "-" + to + "/" + size + "\r\n";
                    }
                }
                Extra += "Accept-Ranges: bytes\r\n";
                Head(status, "application/octet-stream", to - from + 1);
                if (_r.Method != "HEAD")
                {
                    f.Position = from;
                    var buf = new byte[131072];
                    for (long left = to - from + 1; left > 0;)
                    {
                        int n = f.Read(buf, 0, (int)Math.Min(buf.Length, left));
                        if (n <= 0) return false;   // cut short: closing tells the browser
                        _s.Write(buf, 0, n);
                        left -= n;
                    }
                }
                _s.Flush();
                return true;
            }
        }

        /// <summary>Requests are read byte by byte; this keeps that off the socket.</summary>
        sealed class BufferedInput : Stream
        {
            readonly Stream _i;
            readonly byte[] _buf = new byte[4096];
            int _at, _end;
            public BufferedInput(Stream i) { _i = i; }

            public override int Read(byte[] b, int o, int n)
            {
                if (_at == _end) { _at = 0; _end = Math.Max(0, _i.Read(_buf, 0, _buf.Length)); }
                n = Math.Min(n, _end - _at);
                Array.Copy(_buf, _at, b, o, n);
                _at += n;
                return n;
            }

            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override void Write(byte[] b, int o, int n) { throw new NotSupportedException(); }
            public override long Seek(long o, SeekOrigin w) { throw new NotSupportedException(); }
            public override void SetLength(long v) { throw new NotSupportedException(); }
        }
    }
}
