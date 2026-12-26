// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
//
// Decodes lossless JPEG (ITU T.81 process 14, SOF3), which compressed DNG files use for sensor data.
using System;
using System.IO;

namespace RawPhotos.Core
{
    public static class LosslessJpeg
    {
        sealed class Huffman
        {
            // 16-bit lookup: code length in the high byte, symbol in the low byte
            public readonly ushort[] Lookup = new ushort[65536];
        }

        /// <summary>Decodes into rows of width*components samples. One with more samples than most is refused.</summary>
        public static ushort[] Decode(byte[] d, long most, out int samplesPerRow, out int rows)
        {
            var tables = new Huffman[4];
            int precision = 0, comps = 0, width = 0, restart = 0;
            rows = 0;
            samplesPerRow = 0;
            int p = 2;
            if (d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8) throw new InvalidDataException("no JPEG data");
            while (true)
            {
                if (p + 4 > d.Length) throw new EndOfStreamException();
                if (d[p] != 0xFF) throw new InvalidDataException("bad JPEG marker");
                int marker = d[p + 1];
                if (marker == 0xFF) { p++; continue; }
                int len = d[p + 2] << 8 | d[p + 3], q = p + 4, end = p + 2 + len;
                if (len < 2 || end > d.Length) throw new EndOfStreamException();
                switch (marker)
                {
                    case 0xC3:
                        if (len < 8) throw new InvalidDataException("bad JPEG frame");
                        precision = d[q];
                        rows = d[q + 1] << 8 | d[q + 2];
                        width = d[q + 3] << 8 | d[q + 4];
                        comps = d[q + 5];
                        if (len < 8 + 3 * comps) throw new InvalidDataException("bad JPEG frame");
                        for (int c = 0; c < comps; c++)
                            if (d[q + 7 + c * 3] != 0x11) throw new NotSupportedException("subsampled lossless JPEG");
                        break;
                    case 0xC4:
                        while (q + 17 <= end) q = ReadTable(d, q, end, tables);
                        break;
                    case 0xDD:
                        restart = d[q] << 8 | d[q + 1];
                        break;
                    case 0xDA:
                        if (width == 0 || rows == 0 || comps < 1 || comps > 4 || precision < 2 || precision > 16)
                            throw new InvalidDataException("bad JPEG frame");
                        if (d[q] != comps || len < 6 + 2 * comps) throw new NotSupportedException("split JPEG scans");
                        var use = new Huffman[comps];
                        for (int c = 0; c < comps; c++)
                        {
                            use[c] = tables[d[q + 2 + c * 2] >> 4 & 3];
                            if (use[c] == null) throw new InvalidDataException("missing JPEG table");
                        }
                        int predictor = d[q + 1 + comps * 2], shift = d[q + 3 + comps * 2] & 15;
                        samplesPerRow = width * comps;
                        if ((long)samplesPerRow * rows > most) throw new InvalidDataException("bad tile size");
                        return Scan(d, end, use, width, rows, comps, precision, predictor, shift, restart);
                    default:
                        if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC8 && marker != 0xCC)
                            throw new NotSupportedException("not a lossless JPEG");
                        break;
                }
                p = end;
            }
        }

        static int ReadTable(byte[] d, int q, int end, Huffman[] tables)
        {
            int id = d[q] & 3, counts = q + 1, symbols = q + 17, code = 0, s = 0;
            var h = new Huffman();
            for (int bits = 1; bits <= 16; bits++)
            {
                for (int n = d[counts + bits - 1]; n > 0; n--, s++, code++)
                {
                    if (symbols + s >= end || code >= 1 << bits) throw new InvalidDataException("bad JPEG table");
                    int from = code << (16 - bits), to = from + (1 << (16 - bits));
                    ushort entry = (ushort)(bits << 8 | d[symbols + s]);
                    for (int i = from; i < to; i++) h.Lookup[i] = entry;
                }
                code <<= 1;
            }
            tables[id] = h;
            return symbols + s;
        }

        static ushort[] Scan(byte[] d, int p, Huffman[] tables, int width, int rows, int comps,
                             int precision, int predictor, int shift, int restart)
        {
            int stride = width * comps;
            var o = new ushort[stride * rows];
            int start = 1 << (precision - shift - 1);
            uint acc = 0;      // bits, left aligned
            int have = 0;
            int left = restart;
            bool fresh = true; // the first row of the scan or of a restart interval
            for (int y = 0; y < rows; y++)
            {
                int row = y * stride, up = row - stride;
                for (int x = 0; x < width; x++)
                {
                    if (restart > 0 && left-- == 0)
                    {
                        // skip to just after the RSTn marker
                        have = 0; acc = 0;
                        while (p + 1 < d.Length && !(d[p] == 0xFF && d[p + 1] >= 0xD0 && d[p + 1] <= 0xD7)) p++;
                        p += 2;
                        left = restart - 1;
                        fresh = true;
                        if (x != 0) throw new NotSupportedException("restart inside a row");
                    }
                    for (int c = 0; c < comps; c++)
                    {
                        while (have <= 24)
                        {
                            uint b = 0;
                            if (p < d.Length)
                            {
                                b = d[p];
                                if (b != 0xFF) p++;
                                else if (p + 1 < d.Length && d[p + 1] == 0) p += 2;
                                else b = 0;   // a marker: feed zeros
                            }
                            acc |= b << (24 - have);
                            have += 8;
                        }
                        ushort e = tables[c].Lookup[acc >> 16];
                        int used = e >> 8, bits = e & 255, diff = 0;
                        if (used == 0) throw new InvalidDataException("bad JPEG code");
                        acc <<= used; have -= used;
                        if (bits == 16) diff = 32768;
                        else if (bits > 16) throw new InvalidDataException("bad JPEG code");
                        else if (bits > 0)
                        {
                            while (have < bits)
                            {
                                uint b = 0;
                                if (p < d.Length)
                                {
                                    b = d[p];
                                    if (b != 0xFF) p++;
                                    else if (p + 1 < d.Length && d[p + 1] == 0) p += 2;
                                    else b = 0;
                                }
                                acc |= b << (24 - have);
                                have += 8;
                            }
                            diff = (int)(acc >> (32 - bits));
                            acc <<= bits; have -= bits;
                            if (diff < 1 << (bits - 1)) diff -= (1 << bits) - 1;
                        }
                        int i = row + x * comps + c, pred;
                        if (fresh) pred = x == 0 ? start : o[i - comps];
                        else if (x == 0) pred = o[up + c];
                        else
                        {
                            int a = o[i - comps], b2 = o[i - stride], c2 = o[i - stride - comps];
                            switch (predictor)
                            {
                                case 1: pred = a; break;
                                case 2: pred = b2; break;
                                case 3: pred = c2; break;
                                case 4: pred = a + b2 - c2; break;
                                case 5: pred = a + ((b2 - c2) >> 1); break;
                                case 6: pred = b2 + ((a - c2) >> 1); break;
                                case 7: pred = (a + b2) >> 1; break;
                                default: throw new InvalidDataException("bad JPEG predictor");
                            }
                        }
                        o[i] = (ushort)(pred + diff);
                    }
                }
                fresh = false;
            }
            if (shift > 0) for (int i = 0; i < o.Length; i++) o[i] <<= shift;
            return o;
        }
    }
}
