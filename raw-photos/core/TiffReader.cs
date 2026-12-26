// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
//
// Reads the TIFF directories that DNG and most other raw formats are built on.
using System;
using System.Collections.Generic;
using System.IO;

namespace RawPhotos.Core
{
    /// <summary>One TIFF directory: tag to values.</summary>
    public sealed class TiffDirectory
    {
        internal readonly Dictionary<int, double[]> Tags = new Dictionary<int, double[]>();

        public bool Has(int tag) { return Tags.ContainsKey(tag); }

        public double[] Get(int tag)
        {
            double[] v;
            return Tags.TryGetValue(tag, out v) ? v : null;
        }

        public double Number(int tag, double fallback)
        {
            var v = Get(tag);
            return v != null && v.Length > 0 ? v[0] : fallback;
        }

        public int Int(int tag, int fallback) { return (int)Number(tag, fallback); }
    }

    public sealed class TiffReader
    {
        // a damaged file must not make the app allocate gigabytes
        const int MaxValues = 1 << 20, MaxInFile = 1 << 22;
        const int MaxDirectories = 64;

        readonly Stream _s;
        readonly long _base;
        long _values;
        public bool LittleEndian { get; private set; }
        public List<TiffDirectory> Directories { get; private set; }

        public TiffReader(Stream s, long start = 0)
        {
            _s = s;
            _base = start;
            Directories = new List<TiffDirectory>();
            var h = Bytes(0, 8);
            if (h[0] == 'I' && h[1] == 'I') LittleEndian = true;
            else if (h[0] != 'M' || h[1] != 'M') throw new InvalidDataException("not a TIFF based raw file");
            var todo = new Queue<long>();
            var seen = new HashSet<long>();
            todo.Enqueue(U32(h, 4));
            while (todo.Count > 0 && Directories.Count < MaxDirectories)
            {
                long at = todo.Dequeue();
                if (at <= 0 || at >= _s.Length - _base || !seen.Add(at)) continue;
                try { Directories.Add(ReadDirectory(at, todo)); }
                catch (EndOfStreamException) { if (Directories.Count == 0) throw; }
            }
            if (Directories.Count == 0) throw new InvalidDataException("no pictures in the raw file");
        }

        TiffDirectory ReadDirectory(long at, Queue<long> todo)
        {
            var d = new TiffDirectory();
            int count = U16(Bytes(at, 2), 0);
            var raw = Bytes(at + 2, count * 12 + 4);
            for (int i = 0; i < count; i++)
            {
                int p = i * 12, tag = U16(raw, p), type = U16(raw, p + 2);
                long n = U32(raw, p + 4);
                int size = SizeOf(type);
                if (size == 0 || n == 0 || n > MaxValues || _values + n > MaxInFile) continue;
                byte[] data = raw;
                int o = p + 8;
                if (n * size > 4)
                {
                    long where = U32(raw, p + 8);
                    if (where + n * size > _s.Length - _base) continue;
                    data = Bytes(where, (int)(n * size));
                    o = 0;
                }
                _values += n;
                var v = new double[n];
                for (int k = 0; k < n; k++) v[k] = Value(data, o + k * size, type);
                d.Tags[tag] = v;
            }
            if (d.Has(330)) foreach (double sub in d.Get(330)) todo.Enqueue((long)sub);
            todo.Enqueue(U32(raw, count * 12));
            return d;
        }

        static int SizeOf(int type)
        {
            switch (type)
            {
                case 1: case 2: case 6: case 7: return 1;
                case 3: case 8: return 2;
                case 4: case 9: case 11: case 13: return 4;
                case 5: case 10: case 12: return 8;
                default: return 0;
            }
        }

        double Value(byte[] b, int o, int type)
        {
            switch (type)
            {
                case 1: case 2: case 7: return b[o];
                case 6: return (sbyte)b[o];
                case 3: return U16(b, o);
                case 8: return (short)U16(b, o);
                case 9: return (int)U32(b, o);
                case 5: { double den = U32(b, o + 4); return den == 0 ? 0 : U32(b, o) / den; }
                case 10: { double den = (int)U32(b, o + 4); return den == 0 ? 0 : (int)U32(b, o) / den; }
                case 11: return BitConverter.ToSingle(Native(b, o, 4), 0);
                case 12: return BitConverter.ToDouble(Native(b, o, 8), 0);
                default: return U32(b, o);
            }
        }

        byte[] Native(byte[] b, int o, int n)
        {
            var r = new byte[n];
            Array.Copy(b, o, r, 0, n);
            if (LittleEndian != BitConverter.IsLittleEndian) Array.Reverse(r);
            return r;
        }

        int U16(byte[] b, int o) { return LittleEndian ? b[o] | b[o + 1] << 8 : b[o] << 8 | b[o + 1]; }

        long U32(byte[] b, int o)
        {
            return LittleEndian
                ? (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24)
                : (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
        }

        /// <summary>Bytes at an offset from the start of the TIFF data.</summary>
        public byte[] Bytes(long offset, int count) { return ReadAt(_s, _base + offset, count); }

        public static byte[] ReadAt(Stream s, long offset, int count)
        {
            if (offset < 0 || count < 0 || offset + count > s.Length) throw new EndOfStreamException();
            s.Position = offset;
            var b = new byte[count];
            for (int got = 0; got < count;)
            {
                int n = s.Read(b, got, count - got);
                if (n <= 0) throw new EndOfStreamException();
                got += n;
            }
            return b;
        }
    }
}
