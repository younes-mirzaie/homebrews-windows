// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
//
// Gives Rawzy Companion on linked computers the list and the raws, always encrypted (Secure.cs).
// Nothing here changes or deletes a photo: a computer can only prove that it has an exact copy,
// which Clearing acts on when the person turned that on.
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

        /// <summary>What a screen reader calls it in a list.</summary>
        public override string ToString() { return Name; }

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
    }

    /// <summary>A computer that may read the photos.</summary>
    public sealed class LinkedDevice
    {
        /// <summary>SHA-256 of its key.</summary>
        public string Id { get; internal set; }
        public string Name { get; internal set; }
        /// <summary>From its QR code.</summary>
        internal byte[] Key;
        /// <summary>The day it was last here, UTC.</summary>
        public DateTime Seen { get; internal set; }

        internal LinkedDevice Copy() { return (LinkedDevice)MemberwiseClone(); }
    }

    /// <summary>The linked computers. The app stores State.</summary>
    public sealed class Pairing
    {
        const int MaxDevices = 20, MaxName = 40;
        readonly object _lock = new object();
        readonly List<LinkedDevice> _devices = new List<LinkedDevice>();

        /// <summary>Raised, on any thread, when State must be stored.</summary>
        public event Action Changed;

        public Pairing(string state)
        {
            // up to 0.7 a code for browsers came first, and browsers were listed without a key: both are dropped
            foreach (var line in (state ?? "").Split('\n'))
            {
                var d = line.Split('\t');
                DateTime seen;
                if (d.Length != 4 || d[3].Length == 0 || !DateTime.TryParseExact(d[2], Day, CultureInfo.InvariantCulture, DateTimeStyles.None, out seen)) continue;
                _devices.Add(new LinkedDevice { Id = d[0], Name = d[1], Seen = seen, Key = Convert.FromBase64String(d[3]) });
            }
        }

        const string Day = "yyyy-MM-dd";

        public string State
        {
            get
            {
                lock (_lock)
                    return string.Join("\n", _devices.Select(d => d.Id + "\t" + d.Name + "\t" + d.Seen.ToString(Day, CultureInfo.InvariantCulture) +
                        "\t" + Convert.ToBase64String(d.Key)));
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

        void Add(string id, string name, byte[] key)
        {
            _devices.RemoveAll(d => d.Id == id);
            _devices.Add(new LinkedDevice { Id = id, Name = Clean(name), Seen = DateTime.UtcNow.Date, Key = key });
            if (_devices.Count > MaxDevices) _devices.RemoveAt(0);
        }

        const string LinkPrefix = "rawzy:link?key=";

        /// <summary>Links the computer whose QR code this is the text of. The code carries a new key
        /// that only that computer has, and that encrypts everything between the two.</summary>
        public bool Link(string scanned)
        {
            if (scanned == null || !scanned.StartsWith(LinkPrefix, StringComparison.Ordinal)) return false;
            string key = scanned.Substring(LinkPrefix.Length), name = "";
            int n = key.IndexOf("&name=", StringComparison.Ordinal);
            if (n >= 0) { name = Uri.UnescapeDataString(key.Substring(n + 6)); key = key.Substring(0, n); }
            if (key.Length != 64) return false;
            foreach (char c in key) if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) return false;
            var secret = new byte[32];
            for (int i = 0; i < secret.Length; i++) secret[i] = Convert.ToByte(key.Substring(2 * i, 2), 16);
            lock (_lock) Add(Hash(key), name, secret);
            Changed?.Invoke();
            return true;
        }

        public void Unlink(string id)
        {
            lock (_lock) if (_devices.RemoveAll(d => d.Id == id) == 0) return;
            Changed?.Invoke();
        }

        static string Hash(string key)
        {
            using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(key)));
        }

        internal List<LinkedDevice> Computers { get { lock (_lock) return _devices.ToList(); } }

        /// <summary>Whether a computer is still linked. Notes that it was here, and its name now.</summary>
        internal bool Knows(LinkedDevice computer, string name)
        {
            name = Clean(name);
            lock (_lock)
            {
                var d = _devices.Find(c => c.Id == computer.Id);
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

        /// <summary>True when no new raw may start, because Windows is about to pause the app. Null: always free.</summary>
        public Func<bool> Closing { get; set; }

        /// <summary>What linked computers call this phone.</summary>
        public string Name { get; set; } = "";

        /// <summary>Told about proven copies. While it is off, computers aren't asked for proof.</summary>
        public Clearing Clearing { get; set; } = new Clearing(null);

        /// <summary>Raised, on a worker thread, when a raw starts (+1) and ends (-1) downloading.</summary>
        public event Action<int> Downloading;

        public WebServer(IPhotoLibrary library, Pairing pairing)
        {
            _library = library; _pairing = pairing;
        }

        /// <summary>Serves one connection until it ends. Blocks; the caller closes the socket. Calls linked
        /// for each request from a linked computer.</summary>
        public void Serve(Stream input, Stream output, Action linked = null)
        {
            using (var s = SecureStream.Open(input, output, _pairing.Computers))
                while (s != null && Answer(s, linked)) { }
        }

        bool Answer(SecureStream s, Action linked)
        {
            var r = Request.Read(s);
            if (r == null || !_pairing.Knows(s.Computer, r.Device)) return false;
            linked?.Invoke();
            var a = new Reply(s, r);
            if (r.Method == "POST" && r.Path.StartsWith("/api/copied/")) return Copied(r, a);
            if (r.Method != "GET") return a.Text(405, "Not allowed");
            if (r.Path == "/api/hello") return a.Bytes(200, "application/json", Encoding.UTF8.GetBytes("{\"name\":" + Quote(Name) + "}"));
            if (r.Path == "/api/list") return a.Bytes(200, "application/json", Encoding.UTF8.GetBytes(ListJson()));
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
            string id = r.Path.Substring(5);
            var file = _library.Find(id) == null ? null : _library.Open(id);
            if (file == null) return a.Text(404, "This photo isn't on the phone any more.");
            Downloading?.Invoke(1);
            try
            {
                using (file) return a.File(file, "\"" + id + "-" + file.Length + "\"");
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
            readonly Dictionary<string, string> _headers = new Dictionary<string, string>();

            public string Header(string name) { string v; return _headers.TryGetValue(name, out v) ? v : ""; }

            /// <summary>The computer's name.</summary>
            public string Device { get { return Uri.UnescapeDataString(Header("x-device")); } }

            /// <summary>The next request, or null when the computer is done or talks nonsense.</summary>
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
            string _extra = "";

            public Reply(Stream s, Request r) { _s = s; _r = r; }

            void Head(int status, string type, long length)
            {
                string reason = status == 200 ? "OK" : status == 206 ? "Partial Content" : "Error";
                var b = Encoding.UTF8.GetBytes("HTTP/1.1 " + status + " " + reason + "\r\nContent-Type: " + type +
                    "\r\nContent-Length: " + length.ToString(CultureInfo.InvariantCulture) + "\r\n" + _extra + "\r\n");
                _s.Write(b, 0, b.Length);
            }

            public bool Text(int status, string text) { return Bytes(status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text)); }

            public bool Bytes(int status, string type, byte[] body)
            {
                Head(status, type, body.Length);
                if (body.Length > 0) _s.Write(body, 0, body.Length);
                _s.Flush();
                return true;
            }

            /// <summary>With the tag of an earlier part, a computer goes on where that ended.</summary>
            public bool File(Stream f, string tag)
            {
                long size = f.Length, from = 0, to = size - 1;
                int status = 200;
                string range = _r.Header("range"), sameAs = _r.Header("if-range");
                _extra = "ETag: " + tag + "\r\n";
                if ((sameAs.Length == 0 || sameAs == tag) && range.StartsWith("bytes=") && range.IndexOf(',') < 0)
                {
                    var ends = range.Substring(6).Split('-');
                    long a, b;
                    if (ends.Length == 2 && long.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out a) && a < size)
                    {
                        from = a;
                        if (long.TryParse(ends[1], NumberStyles.None, CultureInfo.InvariantCulture, out b) && b >= a && b < size) to = b;
                        status = 206;
                        _extra += "Content-Range: bytes " + from + "-" + to + "/" + size + "\r\n";
                    }
                }
                Head(status, "application/octet-stream", to - from + 1);
                f.Position = from;
                var buf = new byte[131072];
                for (long left = to - from + 1; left > 0;)
                {
                    int n = f.Read(buf, 0, (int)Math.Min(buf.Length, left));
                    if (n <= 0) return false;   // cut short: closing tells the computer
                    _s.Write(buf, 0, n);
                    left -= n;
                }
                _s.Flush();
                return true;
            }
        }
    }
}
