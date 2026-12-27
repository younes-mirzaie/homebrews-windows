// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
//
// Pictures out of a raw file: the JPEG preview the camera stored in it, or the sensor data developed
// here (as-shot white balance, the camera's color matrix, a gentle automatic exposure).
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace RawPhotos.Core
{
    /// <summary>Opaque BGRA pixels.</summary>
    public sealed class Picture
    {
        public int Width, Height;
        public byte[] Bgra;

        /// <summary>The same picture turned the way an EXIF orientation says.</summary>
        public Picture Upright(int orientation)
        {
            if (orientation < 2 || orientation > 8) return this;
            bool turned = orientation >= 5;
            int w = turned ? Height : Width, h = turned ? Width : Height;
            var o = new byte[Bgra.Length];
            int right, down, start, W = Width, H = Height;   // steps through the source
            switch (orientation)
            {
                case 2: start = W - 1; right = -1; down = W; break;
                case 3: start = W * H - 1; right = -1; down = -W; break;
                case 4: start = W * (H - 1); right = 1; down = -W; break;
                case 5: start = 0; right = W; down = 1; break;
                case 6: start = W * (H - 1); right = -W; down = 1; break;
                case 7: start = W * H - 1; right = -W; down = -1; break;
                default: start = W - 1; right = W; down = -1; break;
            }
            for (int y = 0, k = 0; y < h; y++)
                for (int x = 0, s = (start + y * down) * 4; x < w; x++, k += 4, s += right * 4)
                {
                    o[k] = Bgra[s]; o[k + 1] = Bgra[s + 1]; o[k + 2] = Bgra[s + 2]; o[k + 3] = Bgra[s + 3];
                }
            return new Picture { Width = w, Height = h, Bgra = o };
        }
    }

    public sealed class JpegPreview
    {
        public int Width, Height;
        public byte[] Data;
    }

    public sealed class RawFile
    {
        public static readonly string[] Extensions =
            { ".dng", ".nef", ".nrw", ".cr2", ".arw", ".pef", ".srw", ".orf", ".rw2", ".raf" };

        readonly Stream _s;
        readonly TiffReader _tiff;          // null for RAF
        readonly long _rafJpeg, _rafLength;

        /// <summary>EXIF orientation, 1 to 8. Pictures come back unrotated.</summary>
        public int Orientation { get; private set; }

        public RawFile(Stream s)
        {
            _s = s;
            Orientation = 1;
            var head = TiffReader.ReadAt(s, 0, (int)Math.Min(100, s.Length));
            if (head.Length == 100 && head[0] == 'F' && head[1] == 'U' && head[2] == 'J' && head[3] == 'I')
            {
                _rafJpeg = Be32(head, 84);
                _rafLength = Be32(head, 88);
                return;
            }
            _tiff = new TiffReader(s);
            int o = _tiff.Directories[0].Int(274, 1);
            if (o >= 1 && o <= 8) Orientation = o;
        }

        static long Be32(byte[] b, int o) { return (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]); }

        // ---- previews ----

        /// <summary>The smallest stored JPEG whose long side is at least that many pixels, or the
        /// largest there is. Null when the file has none.</summary>
        public JpegPreview Preview(int longSide)
        {
            JpegPreview best = null;
            long bestAt = 0; int bestLength = 0;
            foreach (var c in JpegPlaces())
            {
                int w, h;
                if (c.Value <= 0 || c.Value > 64 << 20 || !JpegSize(c.Key, c.Value, out w, out h)) continue;
                int side = Math.Max(w, h), have = best == null ? 0 : Math.Max(best.Width, best.Height);
                bool better = have < longSide ? side > have : side >= longSide && side < have;
                if (!better) continue;
                best = new JpegPreview { Width = w, Height = h };
                bestAt = c.Key; bestLength = (int)c.Value;
            }
            if (best != null) best.Data = TiffReader.ReadAt(_s, bestAt, bestLength);
            return best;
        }

        IEnumerable<KeyValuePair<long, long>> JpegPlaces()
        {
            if (_tiff == null) { yield return new KeyValuePair<long, long>(_rafJpeg, _rafLength); yield break; }
            foreach (var d in _tiff.Directories)
            {
                if (d.Has(513) && d.Has(514))
                    yield return new KeyValuePair<long, long>((long)d.Number(513, 0), (long)d.Number(514, 0));
                int comp = d.Int(259, 1);
                var at = d.Get(273); var len = d.Get(279);
                if ((comp == 6 || comp == 7) && at != null && len != null && at.Length == 1 && len.Length == 1)
                    yield return new KeyValuePair<long, long>((long)at[0], (long)len[0]);
            }
        }

        /// <summary>Checks that an ordinary (8-bit, not lossless) JPEG starts there; reads its size.</summary>
        bool JpegSize(long at, long length, out int w, out int h)
        {
            w = h = 0;
            if (at < 0 || length < 20 || at + length > _s.Length) return false;
            var b = TiffReader.ReadAt(_s, at, 2);
            if (b[0] != 0xFF || b[1] != 0xD8) return false;
            long p = at + 2;
            for (int i = 0; i < 100 && p + 9 < at + length; i++)
            {
                b = TiffReader.ReadAt(_s, p, 9);
                if (b[0] != 0xFF) return false;
                if (b[1] == 0xFF) { p++; continue; }
                if (b[1] == 0xC0 || b[1] == 0xC1 || b[1] == 0xC2)
                {
                    h = b[5] << 8 | b[6];
                    w = b[7] << 8 | b[8];
                    return b[4] == 8 && w > 0 && h > 0;
                }
                if (b[1] == 0xDA || b[1] == 0xD9 || b[1] == 0xC3) return false;
                p += 2 + (b[2] << 8 | b[3]);
            }
            return false;
        }

        /// <summary>An uncompressed preview (Lumia phones store one instead of a JPEG) whose long
        /// side is at least that many pixels, or null.</summary>
        public Picture PlainPreview(int longSide)
        {
            if (_tiff == null) return null;
            foreach (var d in _tiff.Directories)
            {
                int w = d.Int(256, 0), h = d.Int(257, 0);
                var bits = d.Get(258); var at = d.Get(273); var len = d.Get(279);
                if (d.Int(262, 0) != 2 || d.Int(259, 1) != 1 || d.Int(277, 1) != 3 || d.Int(284, 1) != 1 || at == null || len == null
                    || at.Length != len.Length || bits == null || bits[0] != 8 || w < 1 || h < 1 || w > 8192 || h > 8192
                    || Math.Max(w, h) < longSide || (long)w * h * 3 > _s.Length) continue;
                var px = new byte[w * h * 4];
                int o = 0, color = 0;
                for (int i = 0; i < at.Length && o < px.Length; i++)
                    foreach (byte b in _tiff.Bytes((long)at[i], (int)Math.Min(len[i], w * h * 3)))
                    {
                        px[o + 2 - color] = b;
                        if (++color < 3) continue;
                        px[o + 3] = 255;
                        color = 0;
                        if ((o += 4) == px.Length) break;
                    }
                if (o == px.Length) return new Picture { Width = w, Height = h, Bgra = px };
            }
            return null;
        }

        // ---- developing the sensor data ----

        /// <summary>One lens shading map (DNG opcode GainMap): how much to brighten each part of the
        /// picture, usually more toward the corners. Phones store one per corner of the 2x2 pattern.</summary>
        sealed class GainMap
        {
            int _top, _left, _rowStep, _colStep, _rows, _cols;
            double _stepV, _stepH, _startV, _startH;
            float[] _gains;

            public static List<GainMap> Read(double[] tag)
            {
                var maps = new List<GainMap>();
                if (tag == null) return maps;
                var b = new byte[tag.Length];
                for (int i = 0; i < b.Length; i++) b[i] = (byte)tag[i];
                // always big-endian, whatever the file is
                for (int p = 4; p + 16 <= b.Length;)
                {
                    long id = Be32(b, p), length = Be32(b, p + 12);
                    int q = p + 16;
                    if (length > b.Length - q) break;
                    p = q + (int)length;
                    if (id != 9 || length < 76) continue;
                    long rows = Be32(b, q + 32), cols = Be32(b, q + 36), planes = Be32(b, q + 72);
                    if (Be32(b, q + 16) != 0 || planes != 1 || rows < 1 || cols < 1 || rows * cols > (length - 76) / 4) continue;
                    var m = new GainMap
                    {
                        _top = (int)Be32(b, q), _left = (int)Be32(b, q + 4),
                        _rowStep = Math.Max(1, (int)Be32(b, q + 24)), _colStep = Math.Max(1, (int)Be32(b, q + 28)),
                        _rows = (int)rows, _cols = (int)cols,
                        _stepV = Be64(b, q + 40), _stepH = Be64(b, q + 48), _startV = Be64(b, q + 56), _startH = Be64(b, q + 64),
                        _gains = new float[rows * cols]
                    };
                    bool good = m._stepV > 0 && m._stepH > 0 || rows * cols == 1;
                    for (int i = 0; i < m._gains.Length; i++)
                    {
                        m._gains[i] = BitConverter.ToSingle(BitConverter.GetBytes((int)Be32(b, q + 76 + i * 4)), 0);
                        good &= m._gains[i] > 0 && m._gains[i] < 100;
                    }
                    if (good) maps.Add(m);
                }
                return maps;
            }

            static double Be64(byte[] b, int o) { return BitConverter.Int64BitsToDouble(Be32(b, o) << 32 | Be32(b, o + 4)); }

            /// <summary>Whether it is for the sensor pixels at this corner of the 2x2 pattern.</summary>
            public bool Covers(int row, int col)
            {
                return ((row - _top) % _rowStep) == 0 && ((col - _left) % _colStep) == 0;
            }

            int[] _column;      // for each output pixel of a row: the map's column to its left,
            float[] _share;     // and how far it is to the next one

            /// <summary>Gets ready for rows whose pixels are at these shares of the picture's width.</summary>
            public void Prepare(double first, double step, int pixels)
            {
                _column = new int[pixels];
                _share = new float[pixels];
                for (int i = 0; i < pixels; i++)
                {
                    double x = _cols == 1 ? 0 : Math.Min(_cols - 1, Math.Max(0, (first + i * step - _startH) / _stepH));
                    _column[i] = Math.Min((int)x, Math.Max(0, _cols - 2));
                    _share[i] = (float)(x - _column[i]);
                }
            }

            /// <summary>Multiplies a row, at this share of the picture's height, by the gains there.</summary>
            public void Apply(double v, float[] to)
            {
                double y = _rows == 1 ? 0 : Math.Min(_rows - 1, Math.Max(0, (v - _startV) / _stepV));
                int r = Math.Min((int)y, Math.Max(0, _rows - 2)), at = r * _cols, down = _rows > 1 ? _cols : 0;
                float part = (float)(y - r);
                var row = new float[_cols + 1];
                for (int c = 0; c < _cols; c++) row[c] = _gains[at + c] * (1 - part) + _gains[at + down + c] * part;
                row[_cols] = row[_cols - 1];
                for (int i = 0; i < to.Length; i++)
                {
                    int c = _column[i];
                    to[i] *= row[c] + (row[c + 1] - row[c]) * _share[i];
                }
            }
        }

        TiffDirectory SensorDirectory()
        {
            if (_tiff == null) return null;
            TiffDirectory best = null;
            foreach (var d in _tiff.Directories)
                if (d.Int(262, 0) == 32803 && d.Int(277, 1) == 1 && (best == null || d.Number(256, 0) > best.Number(256, 0)))
                    best = d;
            return best;
        }

        /// <summary>True for a DNG with ordinary Bayer sensor data in a form read here.</summary>
        public bool CanDevelop
        {
            get
            {
                var d = SensorDirectory();
                // other formats keep colors in maker notes that aren't read here
                if (d == null || !_tiff.Directories[0].Has(50706)) return false;
                int comp = d.Int(259, 1), bits = d.Int(258, 0);
                var pattern = d.Get(33422); var dim = d.Get(33421);
                return (comp == 1 || comp == 7) && bits >= 8 && bits <= 16
                    && pattern != null && pattern.Length == 4 && dim != null && dim.Length == 2 && dim[0] == 2 && dim[1] == 2;
            }
        }

        /// <summary>Develops the sensor data at half size or smaller, so that the long side is at
        /// least that many pixels where the sensor has them.</summary>
        public Picture Develop(int longSide)
        {
            if (!CanDevelop) throw new NotSupportedException("no sensor data in a known form");
            var d = SensorDirectory();
            int width = d.Int(256, 0), height = d.Int(257, 0);
            if (width < 4 || height < 4 || (long)width * height > 200000000) throw new InvalidDataException("bad image size");
            var cfa = ReadSensor(d, width, height);

            // the part of the sensor that belongs to the picture
            int ax = 0, ay = 0, aw = width, ah = height;
            var area = d.Get(50829);
            if (area != null && area.Length == 4 && area[3] <= width && area[2] <= height && area[3] > area[1] && area[2] > area[0])
            {
                ay = (int)area[0]; ax = (int)area[1]; ah = (int)area[2] - ay; aw = (int)area[3] - ax;
            }
            int x0 = ax, y0 = ay, w = aw, h = ah;
            var origin = d.Get(50719); var size = d.Get(50720);
            if (origin != null && size != null && origin.Length == 2 && size.Length == 2
                && origin[0] >= 0 && origin[1] >= 0 && size[0] >= 4 && size[1] >= 4
                && origin[0] + size[0] <= aw && origin[1] + size[1] <= ah)
            {
                x0 += (int)origin[0]; y0 += (int)origin[1]; w = (int)size[0]; h = (int)size[1];
            }

            var pattern = d.Get(33422);          // relative to the active area
            double white = d.Number(50717, (1 << d.Int(258, 16)) - 1);
            var black = d.Get(50714);
            var blackDim = d.Get(50713);
            var channel = new int[4];            // color of each corner of a 2x2 cell of the crop
            var low = new float[4];
            for (int i = 0; i < 4; i++)
            {
                int cx = (x0 - ax + (i & 1)) & 1, cy = (y0 - ay + (i >> 1)) & 1;
                channel[i] = (int)pattern[cy * 2 + cx];
                if (channel[i] > 2) throw new NotSupportedException("unusual sensor colors");
                if (black == null) continue;
                bool four = black.Length == 4 && blackDim != null && blackDim.Length == 2 && blackDim[0] == 2 && blackDim[1] == 2;
                low[i] = (float)black[four ? cy * 2 + cx : 0];
            }

            // 1 output pixel = n x n cells of 2x2 sensor pixels
            int n = Math.Max(1, Math.Max(w, h) / 2 / Math.Max(1, longSide));
            int ow = w / (2 * n), oh = h / (2 * n);
            float[] gain, m;
            Colors(out gain, out m);

            var rgb = new float[ow * oh * 3];
            var count = new int[3];
            for (int i = 0; i < 4; i++) count[channel[i]] += n * n;
            if (count[0] == 0 || count[1] == 0 || count[2] == 0) throw new NotSupportedException("unusual sensor colors");
            var scale = new float[4];
            for (int i = 0; i < 4; i++)
                scale[i] = gain[channel[i]] / (float)Math.Max(1, white - low[i]);
            // brighten what the lens darkened
            var maps = GainMap.Read(d.Get(51009));
            foreach (var map in maps) map.Prepare((x0 - ax + n) / (double)aw, 2.0 * n / aw, ow);
            var mapsFor = new List<GainMap>[4];
            for (int i = 0; i < 4; i++) mapsFor[i] = maps.FindAll(map => map.Covers(y0 - ay + (i >> 1), x0 - ax + (i & 1)));
            // on all cores, each with rows of its own for the shading
            Parallel.For(0, oh, () => new[] { Ones(ow), Ones(ow), Ones(ow), Ones(ow) }, (y, loop, shading) =>
            {
                for (int i = 0; i < 4; i++)
                {
                    if (mapsFor[i].Count == 0) continue;
                    for (int x = 0; x < ow; x++) shading[i][x] = 1;
                    foreach (var map in mapsFor[i]) map.Apply((y0 - ay + (y + 0.5) * 2 * n) / ah, shading[i]);
                }
                float[] s0 = shading[0], s1 = shading[1], s2 = shading[2], s3 = shading[3];
                var sum = new float[3];
                for (int x = 0, o = y * ow * 3; x < ow; x++, o += 3)
                {
                    float c0 = 0, c1 = 0, c2 = 0, c3 = 0;
                    sum[0] = sum[1] = sum[2] = 0;
                    for (int j = 0; j < n; j++)
                    {
                        int at = (y0 + (y * n + j) * 2) * width + x0 + x * n * 2;
                        for (int i = 0; i < n; i++, at += 2)
                        {
                            c0 += cfa[at] - low[0];
                            c1 += cfa[at + 1] - low[1];
                            c2 += cfa[at + width] - low[2];
                            c3 += cfa[at + width + 1] - low[3];
                        }
                    }
                    sum[channel[0]] += c0 * scale[0] * s0[x];
                    sum[channel[1]] += c1 * scale[1] * s1[x];
                    sum[channel[2]] += c2 * scale[2] * s2[x];
                    sum[channel[3]] += c3 * scale[3] * s3[x];
                    // clip after white balance so blown highlights stay white
                    float r = Clip(sum[0] / count[0]), g = Clip(sum[1] / count[1]), b = Clip(sum[2] / count[2]);
                    rgb[o] = m[0] * r + m[1] * g + m[2] * b;
                    rgb[o + 1] = m[3] * r + m[4] * g + m[5] * b;
                    rgb[o + 2] = m[6] * r + m[7] * g + m[8] * b;
                }
                return shading;
            }, shading => { });
            return Finish(rgb, ow, oh);
        }

        static float[] Ones(int count)
        {
            var row = new float[count];
            for (int i = 0; i < count; i++) row[i] = 1;
            return row;
        }

        static float Clip(float v) { return v < 0 ? 0 : v > 1 ? 1 : v; }

        static Picture Finish(float[] rgb, int w, int h)
        {
            // raws are exposed for the highlights: brighten until about 1% of the picture is white
            var hist = new int[1024];
            for (int i = 1; i < rgb.Length; i += 3) hist[(int)(Clip(rgb[i]) * 1023)]++;
            int over = 0, level = 1023;
            for (int limit = w * h / 100; level > 0 && (over += hist[level]) <= limit; level--) { }
            float gain = Math.Min(4f, Math.Max(1f, 1023f / Math.Max(1, level)));

            var gamma = new byte[4096];
            for (int i = 0; i < gamma.Length; i++)
            {
                double v = i / 4095.0;
                v = v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;
                gamma[i] = (byte)(v * 255 + 0.5);
            }
            var px = new byte[w * h * 4];
            Parallel.For(0, h, y =>
            {
                for (int i = y * w * 3, o = y * w * 4, end = i + w * 3; i < end; i += 3, o += 4)
                {
                    px[o] = gamma[(int)(Clip(rgb[i + 2] * gain) * 4095)];
                    px[o + 1] = gamma[(int)(Clip(rgb[i + 1] * gain) * 4095)];
                    px[o + 2] = gamma[(int)(Clip(rgb[i] * gain) * 4095)];
                    px[o + 3] = 255;
                }
            });
            return new Picture { Width = w, Height = h, Bgra = px };
        }

        /// <summary>White balance gains, and the matrix from balanced camera colors to linear sRGB.</summary>
        void Colors(out float[] gain, out float[] matrix)
        {
            var d = _tiff.Directories[0];
            gain = new float[] { 1, 1, 1 };
            var neutral = d.Get(50728);
            if (neutral != null && neutral.Length == 3 && neutral[0] > 0 && neutral[1] > 0 && neutral[2] > 0)
            {
                double least = Math.Min(1 / neutral[0], Math.Min(1 / neutral[1], 1 / neutral[2]));
                for (int i = 0; i < 3; i++) gain[i] = (float)(1 / neutral[i] / least);
            }
            matrix = new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
            // the second matrix is the daylight one
            var cm = d.Get(50722) ?? d.Get(50721);
            if (cm == null || cm.Length != 9) return;
            double[] srgb = { 0.4124564, 0.3575761, 0.1804375, 0.2126729, 0.7151522, 0.0721750, 0.0193339, 0.1191920, 0.9503041 };
            var a = new double[9];
            for (int r = 0; r < 3; r++)
            {
                double total = 0;
                for (int c = 0; c < 3; c++)
                {
                    for (int k = 0; k < 3; k++) a[r * 3 + c] += cm[r * 3 + k] * srgb[k * 3 + c];
                    total += a[r * 3 + c];
                }
                if (Math.Abs(total) < 1e-6) return;
                for (int c = 0; c < 3; c++) a[r * 3 + c] /= total;   // white stays white
            }
            double det = a[0] * (a[4] * a[8] - a[5] * a[7]) - a[1] * (a[3] * a[8] - a[5] * a[6]) + a[2] * (a[3] * a[7] - a[4] * a[6]);
            if (Math.Abs(det) < 1e-9) return;
            matrix = new float[]
            {
                (float)((a[4] * a[8] - a[5] * a[7]) / det), (float)((a[2] * a[7] - a[1] * a[8]) / det), (float)((a[1] * a[5] - a[2] * a[4]) / det),
                (float)((a[5] * a[6] - a[3] * a[8]) / det), (float)((a[0] * a[8] - a[2] * a[6]) / det), (float)((a[2] * a[3] - a[0] * a[5]) / det),
                (float)((a[3] * a[7] - a[4] * a[6]) / det), (float)((a[1] * a[6] - a[0] * a[7]) / det), (float)((a[0] * a[4] - a[1] * a[3]) / det)
            };
        }

        ushort[] ReadSensor(TiffDirectory d, int width, int height)
        {
            bool tiled = d.Has(324);
            var at = d.Get(tiled ? 324 : 273);
            var len = d.Get(tiled ? 325 : 279);
            if (at == null || len == null || at.Length != len.Length) throw new InvalidDataException("no sensor data");
            int tw = tiled ? d.Int(322, 0) : width;
            int th = tiled ? d.Int(323, 0) : (int)Math.Min(height, d.Number(278, height));
            if (tw <= 0 || th <= 0) throw new InvalidDataException("bad tile size");
            int across = (width + tw - 1) / tw, bits = d.Int(258, 16);
            bool jpeg = d.Int(259, 1) == 7;
            // a damaged file must not claim more than it can hold: lossless JPEG takes a bit per sample or more
            double stored = 0;
            foreach (double l in len) stored += l;
            if (stored > _s.Length || (double)width * height * (jpeg ? 1 : bits) / 8 > stored) throw new InvalidDataException("the sensor data is cut short");
            var o = new ushort[width * height];
            for (int i = 0; i < at.Length; i++)
            {
                int x = i % across * tw, y = i / across * th;
                if (y >= height) break;
                int cols = Math.Min(tw, width - x), rows = Math.Min(th, height - y);
                if (len[i] > int.MaxValue) throw new InvalidDataException("bad tile size");
                var data = _tiff.Bytes((long)at[i], (int)len[i]);
                if (jpeg)
                {
                    int stride, lines;
                    var px = LosslessJpeg.Decode(data, 2L * tw * th, out stride, out lines);
                    // some cameras code two sensor rows as one JPEG row: the samples still run on in order
                    if (stride != tw)
                    {
                        if ((long)stride * lines < (long)tw * rows) throw new InvalidDataException("bad tile size");
                        stride = tw;
                    }
                    else if (lines < rows) rows = lines;
                    for (int r = 0; r < rows; r++) Array.Copy(px, r * stride, o, (y + r) * width + x, cols);
                }
                else Unpack(data, bits, tw, cols, rows, o, y * width + x, width);
            }
            var curve = d.Get(50712);
            if (curve != null && curve.Length > 0)
                for (int i = 0; i < o.Length; i++) o[i] = (ushort)curve[Math.Min(o[i], curve.Length - 1)];
            return o;
        }

        void Unpack(byte[] b, int bits, int rowSamples, int cols, int rows, ushort[] o, int at, int stride)
        {
            int rowBytes = (int)(((long)rowSamples * bits + 7) / 8);
            if (b.Length < (long)rowBytes * (rows - 1) + ((long)cols * bits + 7) / 8) throw new EndOfStreamException();
            bool le = _tiff.LittleEndian;
            for (int r = 0; r < rows; r++)
            {
                int p = r * rowBytes, q = at + r * stride;
                if (bits == 16)
                    for (int c = 0; c < cols; c++, p += 2) o[q + c] = (ushort)(le ? b[p] | b[p + 1] << 8 : b[p] << 8 | b[p + 1]);
                else if (bits == 8)
                    for (int c = 0; c < cols; c++) o[q + c] = b[p + c];
                else
                {
                    uint acc = 0;
                    int have = 0, mask = (1 << bits) - 1;
                    for (int c = 0; c < cols; c++)
                    {
                        while (have < bits) { acc = acc << 8 | b[p++]; have += 8; }
                        o[q + c] = (ushort)(acc >> (have - bits) & mask);
                        have -= bits;
                    }
                }
            }
        }
    }
}
