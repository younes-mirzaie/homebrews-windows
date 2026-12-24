// Video stickers: VP9 frames in a WebM file, with a second VP9 stream for transparency carried
// next to each frame. WebM reads the frames out; VideoStickerDecoder turns them into pixels with
// libvpx (native/vpx/vpxwrap.dll).
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace RetroTel
{
    public sealed class WebMFrame
    {
        public long TimeMs;
        public byte[] Data;
        public byte[] Alpha;   // null when the frame has no transparency layer
    }

    public sealed class WebM
    {
        public int Width, Height;
        public bool HasAlpha;
        public readonly List<WebMFrame> Frames = new List<WebMFrame>();

        long _scale = 1000000;   // nanoseconds per timestamp tick
        long _clusterTime;
        int _videoTrack = -1;

        public static WebM Read(byte[] data)
        {
            var w = new WebM();
            w.Walk(data, 0, data.Length, 0);
            return w.Frames.Count > 0 ? w : null;
        }

        static bool IsMaster(uint id)
        {
            switch (id)
            {
                case 0x18538067:   // Segment
                case 0x1549A966:   // Info
                case 0x1654AE6B:   // Tracks
                case 0xAE:         // TrackEntry
                case 0xE0:         // Video
                case 0x1F43B675:   // Cluster
                case 0xA0:         // BlockGroup
                case 0x75A1:       // BlockAdditions
                case 0xA6:         // BlockMore
                    return true;
            }
            return false;
        }

        int _trackNumber;
        string _codec;
        byte[] _block, _additional;
        long _addId = 1;

        void Walk(byte[] d, int pos, int end, int depth)
        {
            while (pos < end)
            {
                int idLen, sizeLen;
                uint id = ReadId(d, pos, out idLen);
                if (idLen == 0) return;
                long size = ReadSize(d, pos + idLen, out sizeLen);
                if (sizeLen == 0) return;
                int start = pos + idLen + sizeLen;
                int stop = size < 0 || start + size > end ? end : (int)(start + size);

                if (id == 0xAE) { _trackNumber = 0; _codec = null; }
                if (id == 0xA0) { _block = null; _additional = null; }

                if (IsMaster(id) && depth < 8) Walk(d, start, stop, id == 0x1F43B675 ? depth : depth + 1);
                else Leaf(id, d, start, stop - start);

                if (id == 0xAE && _codec != null && _codec.StartsWith("V_VP9") && _videoTrack < 0) _videoTrack = _trackNumber;
                if (id == 0xA0 && _block != null) AddBlock(_block, _additional);
                if (id == 0xA6) _addId = 1;
                // an unknown-size cluster ends where the next cluster begins: the walk goes on flat
                pos = stop;
            }
        }

        void Leaf(uint id, byte[] d, int at, int len)
        {
            switch (id)
            {
                case 0x2AD7B1: _scale = (long)UInt(d, at, len); break;     // TimecodeScale
                case 0xD7: _trackNumber = (int)UInt(d, at, len); break;    // TrackNumber
                case 0x86: _codec = System.Text.Encoding.UTF8.GetString(d, at, len); break;   // CodecID
                case 0xB0: Width = (int)UInt(d, at, len); break;           // PixelWidth
                case 0xBA: Height = (int)UInt(d, at, len); break;          // PixelHeight
                case 0x53C0: HasAlpha = UInt(d, at, len) == 1; break;      // AlphaMode
                case 0xE7: _clusterTime = (long)UInt(d, at, len); break;   // Cluster Timecode
                case 0xA3: AddBlock(Slice(d, at, len), null); break;       // SimpleBlock
                case 0xA1: _block = Slice(d, at, len); break;              // Block
                case 0xEE: _addId = (long)UInt(d, at, len); break;         // BlockAddID
                case 0xA5: if (_addId == 1) _additional = Slice(d, at, len); break;   // BlockAdditional
            }
        }

        void AddBlock(byte[] b, byte[] alpha)
        {
            int n;
            long track = ReadSize(b, 0, out n);
            if (n == 0 || b.Length < n + 3) return;
            if (_videoTrack >= 0 && track != _videoTrack) return;
            short rel = (short)((b[n] << 8) | b[n + 1]);
            int flags = b[n + 2];
            if ((flags & 0x06) != 0) return;   // laced blocks don't occur in video stickers
            int head = n + 3;
            var frame = new byte[b.Length - head];
            Buffer.BlockCopy(b, head, frame, 0, frame.Length);
            Frames.Add(new WebMFrame { TimeMs = (_clusterTime + rel) * _scale / 1000000, Data = frame, Alpha = alpha });
        }

        static byte[] Slice(byte[] d, int at, int len)
        {
            var r = new byte[len];
            Buffer.BlockCopy(d, at, r, 0, len);
            return r;
        }

        static ulong UInt(byte[] d, int at, int len)
        {
            ulong v = 0;
            for (int i = 0; i < len && i < 8; i++) v = (v << 8) | d[at + i];
            return v;
        }

        static uint ReadId(byte[] d, int pos, out int len)
        {
            len = 0;
            if (pos >= d.Length) return 0;
            byte b = d[pos];
            int n = b >= 0x80 ? 1 : b >= 0x40 ? 2 : b >= 0x20 ? 3 : b >= 0x10 ? 4 : 0;
            if (n == 0 || pos + n > d.Length) return 0;
            uint id = 0;
            for (int i = 0; i < n; i++) id = (id << 8) | d[pos + i];
            len = n;
            return id;
        }

        /// <summary>An EBML size (or block track number). -1 for "unknown size".</summary>
        static long ReadSize(byte[] d, int pos, out int len)
        {
            len = 0;
            if (pos >= d.Length) return 0;
            byte b = d[pos];
            int n = 1;
            byte mask = 0x80;
            while (n <= 8 && (b & mask) == 0) { n++; mask >>= 1; }
            if (n > 8 || pos + n > d.Length) return 0;
            long v = b & (mask - 1);
            bool allOnes = v == mask - 1;
            for (int i = 1; i < n; i++)
            {
                v = (v << 8) | d[pos + i];
                if (d[pos + i] != 0xFF) allOnes = false;
            }
            len = n;
            return allOnes ? -1 : v;
        }
    }

    /// <summary>Decodes a video sticker frame by frame into premultiplied BGRA pixels.</summary>
    public sealed class VideoStickerDecoder : IDisposable
    {
        const string Dll = "vpxwrap";
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr vw_open();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int vw_decode(IntPtr h, byte[] data, int len, out int w, out int hgt);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int vw_to_bgra(IntPtr h, byte[] output, int w, int hgt);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int vw_apply_alpha(IntPtr h, byte[] output, int w, int hgt);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void vw_close(IntPtr h);

        static bool? _available;

        /// <summary>False when the decoder isn't in this build (video stickers then stay still).</summary>
        public static bool Available
        {
            get
            {
                if (_available == null)
                {
                    try { var h = vw_open(); if (h != IntPtr.Zero) vw_close(h); _available = h != IntPtr.Zero; }
                    catch { _available = false; }
                }
                return _available.Value;
            }
        }

        readonly WebM _video;
        IntPtr _color, _alpha;
        int _next;
        public int Width { get { return _video.Width; } }
        public int Height { get { return _video.Height; } }
        public int FrameCount { get { return _video.Frames.Count; } }
        public readonly byte[] Pixels;

        public VideoStickerDecoder(WebM video)
        {
            _video = video;
            if (video.Width <= 0 || video.Height <= 0 || video.Width > 1024 || video.Height > 1024) throw new InvalidDataException("unexpected size");
            Pixels = new byte[video.Width * video.Height * 4];
            Open();
        }

        /// <summary>The time in milliseconds frame i shows for.</summary>
        public int Duration(int i)
        {
            var f = _video.Frames;
            if (i + 1 < f.Count) return (int)Math.Max(10, f[i + 1].TimeMs - f[i].TimeMs);
            return i > 0 ? (int)Math.Max(10, f[i].TimeMs - f[i - 1].TimeMs) : 33;
        }

        void Open()
        {
            Close();
            _color = vw_open();
            _alpha = vw_open();
            if (_color == IntPtr.Zero) throw new InvalidOperationException("no VP9 decoder");
            _next = 0;
        }

        /// <summary>Back to the first frame.</summary>
        public void Restart() { Open(); }

        /// <summary>Decodes the next frame into Pixels. False at the end.</summary>
        public bool Next()
        {
            if (_next >= _video.Frames.Count) return false;
            var f = _video.Frames[_next++];
            int w, h;
            if (vw_decode(_color, f.Data, f.Data.Length, out w, out h) != 1 || w != Width || h != Height) return true;
            vw_to_bgra(_color, Pixels, w, h);
            if (f.Alpha != null && _alpha != IntPtr.Zero && vw_decode(_alpha, f.Alpha, f.Alpha.Length, out w, out h) == 1 && w == Width && h == Height)
                vw_apply_alpha(_alpha, Pixels, w, h);
            return true;
        }

        void Close()
        {
            if (_color != IntPtr.Zero) { vw_close(_color); _color = IntPtr.Zero; }
            if (_alpha != IntPtr.Zero) { vw_close(_alpha); _alpha = IntPtr.Zero; }
        }

        public void Dispose() { Close(); }
    }
}
