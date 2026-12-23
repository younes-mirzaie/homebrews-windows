// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
//
//   dotnet run -- develop <in.dng> <long side> <out.ppm>    prints the time taken
//   DNG=<in.dng> dotnet run -- checks                       turning, names, damaged files
//   dotnet run -- preview <in.dng> <long side> <out.jpg>
//   dotnet run -- serve <folder> <port>                     the web side over a folder; code 123456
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
        if (a.Length == 3 && a[0] == "serve")
        {
            var server = new WebServer(new Folder(a[1]), new Pairing("123456"), File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "../../../../web/index.html")));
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

        public byte[] Thumbnail(string id)
        {
            using (var f = Open(id))
                try { return f == null ? null : new RawFile(f).Preview(320)?.Data; }
                catch (Exception) { return null; }
        }
    }
}
