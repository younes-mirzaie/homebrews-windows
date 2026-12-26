// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
//
//   dotnet run -- develop <in.dng> <long side> <out.ppm>    prints the time taken
//   DNG=<in.dng> dotnet run -- checks                       turning, names, damaged files
//   dotnet run -- preview <in.dng> <long side> <out.jpg>
//   dotnet run -- serve <folder> <port>                     what linked computers get, over a folder (needs Windows);
//                                                           a line of input is taken as a scanned QR code,
//                                                           a number as the days copied photos stay
//   dotnet run -- qr <in.ppm>                               the text of the QR code in a picture
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RawPhotos.Core;

static class Program
{
    static int Main(string[] a)
    {
        if (a.Length == 4 && a[0] == "develop")
            using (var f = File.OpenRead(a[1]))
            {
                var t = Stopwatch.StartNew();
                var raw = new RawFile(f);
                var p = raw.Develop(int.Parse(a[2])).Upright(raw.Orientation);
                Console.WriteLine(p.Width + "x" + p.Height + " orientation " + raw.Orientation + " " + t.ElapsedMilliseconds + " ms");
                using (var o = File.Create(a[3]))
                {
                    var h = System.Text.Encoding.ASCII.GetBytes("P6\n" + p.Width + " " + p.Height + "\n255\n");
                    o.Write(h, 0, h.Length);
                    var rgb = new byte[p.Width * p.Height * 3];
                    for (int i = 0, k = 0; i < p.Bgra.Length; i += 4) { rgb[k++] = p.Bgra[i + 2]; rgb[k++] = p.Bgra[i + 1]; rgb[k++] = p.Bgra[i]; }
                    o.Write(rgb, 0, rgb.Length);
                }
                return 0;
            }
        if (a.Length == 1 && a[0] == "checks") return Checks();
        if (a.Length == 4 && a[0] == "preview")
            using (var f = File.OpenRead(a[1]))
            {
                var raw = new RawFile(f);
                var p = raw.Preview(int.Parse(a[2]));
                Console.WriteLine(p == null ? "none" : p.Width + "x" + p.Height + " can develop: " + raw.CanDevelop);
                if (p != null) File.WriteAllBytes(a[3], p.Data);
                return 0;
            }
        if (a.Length == 2 && a[0] == "qr")
        {
            var ppm = File.ReadAllBytes(a[1]);   // P6, width and height, 255, each on a line
            int at = 0;
            var head = new List<string>();
            while (head.Count < 3) { int end = Array.IndexOf(ppm, (byte)'\n', at); head.Add(System.Text.Encoding.ASCII.GetString(ppm, at, end - at)); at = end + 1; }
            int w = int.Parse(head[1].Split(' ')[0]), h = int.Parse(head[1].Split(' ')[1]);
            var bgra = new byte[w * h * 4];
            for (int i = 0; i < w * h; i++) for (int c = 0; c < 3; c++) bgra[i * 4 + 2 - c] = ppm[at + i * 3 + c];
            var clock = Stopwatch.StartNew();
            string text = QrReader.Read(bgra, w, h);
            Console.WriteLine(text ?? "none");
            Console.Error.WriteLine(clock.ElapsedMilliseconds + " ms");
            return text == null ? 1 : 0;
        }
        if (a.Length == 3 && a[0] == "serve")
        {
            var pairing = new Pairing(null);
            pairing.Changed += () => Console.WriteLine("linked: " + string.Join(", ", pairing.Devices.Select(d => d.Name)));
            var server = new WebServer(new Folder(a[1]), pairing);
            server.Name = "Stand-in " + a[2];
            server.Clearing.Changed += () => Console.WriteLine("clearing: " + server.Clearing.State.Replace('\n', ' ').Replace('\t', ' '));
            new Thread(() =>
            {
                string line;
                int days;
                while ((line = Console.ReadLine()) != null)
                    if (int.TryParse(line, out days)) server.Clearing.SetDays(days); else Console.WriteLine("scanned: " + pairing.Link(line));
            }) { IsBackground = true }.Start();
            var l = new TcpListener(IPAddress.Loopback, int.Parse(a[2]));
            l.Start();
            Console.WriteLine("ready");
            while (true)
            {
                var c = l.AcceptTcpClient();
                new Thread(() => { using (c) try { var s = c.GetStream(); server.Serve(s, s); } catch (IOException) { } }).Start();
            }
        }
        Console.WriteLine("see Program.cs");
        return 2;
    }

    static int Checks()
    {
        // a 3x2 picture numbered 1 to 6, turned every way EXIF knows
        var p = new Picture { Width = 3, Height = 2, Bgra = Enumerable.Range(1, 6).SelectMany(i => new byte[] { (byte)i, 0, 0, 255 }).ToArray() };
        string[] want = { "123456", "321654", "654321", "456123", "142536", "415263", "635241", "362514" };
        for (int o = 1; o <= 8; o++)
        {
            var t = p.Upright(o);
            string got = string.Concat(Enumerable.Range(0, 6).Select(i => t.Bgra[i * 4]));
            if (got != want[o - 1] || t.Width != (o < 5 ? 3 : 2)) { Console.WriteLine("orientation " + o + ": " + got); return 1; }
        }
        var l = new List<PhotoInfo> { new PhotoInfo { Id = "bbbbbbbb", Name = "a.dng" }, new PhotoInfo { Id = "aaaaaaaa", Name = "A.dng" } };
        PhotoInfo.MakeNamesUnique(l);
        if (l[1].Name != "A.dng" || l[0].Name != "a_bbbbbb.dng") { Console.WriteLine("names: " + l[0].Name); return 1; }
        // linked computers: the code and a browser from up to 0.7, a stored one, damaged lines, a scanned one, unlinked
        var old = new Pairing("123456\nQUJD\tFirefox\t2026-01-02\t\nREVG\tPC\t2026-01-02\tAAAA\nold\nx\ty\tz\tAAAA");
        string key = string.Concat(Enumerable.Repeat("0a", 32));
        if (old.Devices.Count != 1 || !old.Link("rawzy:link?key=" + key + "&name=My%20Mac%09") || old.Link("rawzy:link?key=abc") || old.Link("https://example.com")
            || old.Link("rawphotos:link?key=" + key.Substring(16)) || !old.Link("rawzy:link?key=" + key + "&name=My%20Mac")) { Console.WriteLine("link"); return 1; }
        var again = new Pairing(old.State);
        if (again.State != old.State || again.Devices.Count != 2 || again.Devices[0].Name != "My Mac" || again.Devices[0].Seen != DateTime.UtcNow.Date || again.Devices[1].Id != "REVG")
        { Console.WriteLine("stored devices: " + again.State); return 1; }
        again.Unlink(again.Devices[0].Id);
        if (again.Devices.Count != 1 || again.Devices[0].Id != "REVG") { Console.WriteLine("unlink"); return 1; }
        // clearing: off by default, waits, forgets when turned off, and drops damaged lines
        var clear = new Clearing(null);
        clear.Copied("a");
        if (clear.Days != 0 || clear.Has("a")) { Console.WriteLine("clearing isn't off"); return 1; }
        clear.SetDays(30);
        clear.Copied("a");
        clear = new Clearing(clear.State + "\nb\t2020-01-01 00:00\nc\t2020-01-01 0\nd");
        if (!clear.Has("a") || clear.Has("c") || clear.Has("d") || string.Join(",", clear.Due(30)) != "b" || clear.Due(1).Count != 1 || clear.Due(0).Count != 0)
        { Console.WriteLine("clearing: " + clear.State); return 1; }
        clear.SetDays(0);
        clear.SetDays(1);
        if (clear.Has("a") || clear.Has("b") || clear.Due(1).Count != 0) { Console.WriteLine("clearing remembers"); return 1; }
        // a clock that is behind starts no wait, and one that was right before remembers it
        clear = new Clearing("30\t2099-01-01 00:00");
        clear.Copied("a");
        if (clear.Has("a") || new Clearing(clear.State).State != clear.State) { Console.WriteLine("a wrong clock"); return 1; }
        // a preview stored as plain RGB: 4x2, little-endian, two strips of one row
        var rgb = Enumerable.Range(1, 24).Select(i => (byte)i).ToArray();
        var tiff = new List<byte> { 0x49, 0x49, 42, 0, 8, 0, 0, 0 };
        Action<int, int> number = (v, bytes) => { for (int i = 0; i < bytes; i++) tiff.Add((byte)(v >> 8 * i)); };
        number(7, 2);
        Action<int, int, int> tag = (t, n, v) => { number(t, 2); number(4, 2); number(n, 4); number(v, 4); };
        tag(256, 1, 4); tag(257, 1, 2); tag(258, 1, 8); tag(262, 1, 2); tag(277, 1, 3); tag(273, 2, 98); tag(279, 2, 106);
        number(0, 4);
        number(114, 4); number(126, 4); number(12, 4); number(12, 4);
        tiff.AddRange(rgb);
        var plain = new RawFile(new MemoryStream(tiff.ToArray())).PlainPreview(4);
        if (plain == null || plain.Bgra[2] != 1 || plain.Bgra[0] != 3 || plain.Bgra[28] != 24 || plain.Bgra[30] != 22) { Console.WriteLine("plain preview"); return 1; }
        // files that claim more than they hold must not fill the memory: many big tags, then a huge sensor
        tiff = new List<byte> { 0x49, 0x49, 42, 0, 8, 0, 0, 0 };
        number(300, 2);
        for (int i = 0; i < 300; i++) { number(1000 + i, 2); number(1, 2); number(1000000, 4); number(4096, 4); }
        tiff.AddRange(new byte[1100000]);
        long before = GC.GetTotalAllocatedBytes();
        new RawFile(new MemoryStream(tiff.ToArray()));
        long tags = GC.GetTotalAllocatedBytes() - before;
        tiff = new List<byte> { 0x49, 0x49, 42, 0, 8, 0, 0, 0 };
        number(11, 2);
        Action<int, int, int, int> entry = (t, kind, n, v) => { number(t, 2); number(kind, 2); number(n, 4); number(v, 4); };
        entry(256, 4, 1, 14000); entry(257, 4, 1, 14000); entry(258, 3, 1, 16); entry(259, 3, 1, 1); entry(262, 3, 1, 32803); entry(273, 4, 1, 8);
        entry(277, 3, 1, 1); entry(279, 4, 1, 100); entry(33421, 3, 2, 0x20002); entry(33422, 1, 4, 0x02010100); entry(50706, 1, 4, 1);
        tiff.AddRange(new byte[4096]);
        before = GC.GetTotalAllocatedBytes();
        var huge = new RawFile(new MemoryStream(tiff.ToArray()));
        bool refused = false;
        try { huge.Develop(200); } catch (InvalidDataException) { refused = true; }
        long sensor = GC.GetTotalAllocatedBytes() - before;
        if (!refused || tags > 60000000 || sensor > 1000000) { Console.WriteLine("memory: " + tags + ", " + sensor); return 1; }
        // damaged files must fail, not hang or crash
        var good = File.ReadAllBytes(Environment.GetEnvironmentVariable("DNG"));
        var random = new Random(1);
        for (int i = 0; i < 400; i++)
        {
            var b = (byte[])good.Clone();
            for (int k = 0; k < 20; k++) b[k % 2 == 0 ? b.Length - 1 - random.Next(1200) : random.Next(b.Length)] = (byte)random.Next(256);
            if (i % 4 == 0) Array.Resize(ref b, random.Next(b.Length));
            try { var r = new RawFile(new MemoryStream(b)); r.Preview(300); r.PlainPreview(300); if (r.CanDevelop) r.Develop(200); }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is NotSupportedException) { }
        }
        Console.WriteLine("checks pass");
        return 0;
    }

    sealed class Folder : IPhotoLibrary
    {
        readonly string _dir;
        public Folder(string dir) { _dir = dir; }

        public IList<PhotoInfo> List()
        {
            return new DirectoryInfo(_dir).GetFiles().Where(f => RawFile.Extensions.Contains(f.Extension.ToLowerInvariant()))
                .Select(f => new PhotoInfo { Id = Uri.EscapeDataString(f.Name), Name = f.Name, Size = f.Length, Date = f.LastWriteTimeUtc })
                .OrderByDescending(p => p.Date).ToList();
        }

        public PhotoInfo Find(string id) { return List().FirstOrDefault(p => p.Id == id); }

        string PathOf(string id) { return Path.Combine(_dir, Path.GetFileName(Uri.UnescapeDataString(id))); }
        public Stream Open(string id) { return File.Exists(PathOf(id)) ? File.OpenRead(PathOf(id)) : null; }
    }
}
