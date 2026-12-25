// Animated Telegram stickers (.tgs) are gzipped Lottie animations. Windows 10 Mobile has no
// Lottie player, so this draws the subset Telegram allows (shape layers, precomps, fills,
// strokes, gradients, trim paths, masks and mattes) with Skia, one frame at a time.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using SkiaSharp;

namespace RetroTel
{
    public sealed class Lottie
    {
        public double FrameRate, InPoint, OutPoint;
        public double Width, Height;
        readonly List<LottieLayer> _layers = new List<LottieLayer>();
        readonly Dictionary<string, List<LottieLayer>> _assets = new Dictionary<string, List<LottieLayer>>();

        /// <summary>Reads a .tgs file (gzipped) or plain Lottie JSON. Null if it isn't one.</summary>
        public static Lottie Load(byte[] data)
        {
            if (data == null || data.Length < 2) return null;
            if (data[0] == 0x1F && data[1] == 0x8B)
            {
                using (var gz = new GZipStream(new MemoryStream(data), CompressionMode.Decompress))
                using (var ms = new MemoryStream())
                {
                    gz.CopyTo(ms);
                    data = ms.ToArray();
                }
            }
            var root = MiniJson.Parse(Encoding.UTF8.GetString(data, 0, data.Length)) as Dictionary<string, object>;
            if (root == null) return null;
            var a = new Lottie
            {
                FrameRate = J.Num(root, "fr", 30),
                InPoint = J.Num(root, "ip", 0),
                OutPoint = J.Num(root, "op", 60),
                Width = J.Num(root, "w", 512),
                Height = J.Num(root, "h", 512),
            };
            foreach (var asset in J.List(root, "assets"))
            {
                var d = asset as Dictionary<string, object>;
                if (d == null || !d.ContainsKey("layers")) continue;
                a._assets[J.Str(d, "id")] = LottieLayer.ParseAll(J.List(d, "layers"));
            }
            a._layers.AddRange(LottieLayer.ParseAll(J.List(root, "layers")));
            return a;
        }

        /// <summary>Draws one frame into a square canvas of this size.</summary>
        public void Render(SKCanvas canvas, double frame, float size)
        {
            double scale = Math.Min(size / Width, size / Height);
            var m = M.Scale(scale, scale);
            canvas.Save();
            canvas.ClipRect(new SKRect(0, 0, (float)(Width * scale), (float)(Height * scale)));
            DrawLayers(canvas, _layers, frame, m, 1);
            canvas.Restore();
        }

        void DrawLayers(SKCanvas c, List<LottieLayer> layers, double t, M root, double alpha)
        {
            var byInd = new Dictionary<int, LottieLayer>();
            foreach (var l in layers) if (l.Index != int.MinValue) byInd[l.Index] = l;
            // the first layer is on top: draw from the last
            for (int i = layers.Count - 1; i >= 0; i--)
            {
                var layer = layers[i];
                if (layer.IsMatteSource || layer.Hidden) continue;
                if (layer.MatteMode > 0 && i > 0)
                {
                    var matte = layers[i - 1];
                    c.SaveLayer(null);
                    DrawLayer(c, layer, t, root, alpha, byInd);
                    using (var p = new SKPaint { BlendMode = layer.MatteMode == 2 || layer.MatteMode == 4 ? SKBlendMode.DstOut : SKBlendMode.DstIn })
                    {
                        c.SaveLayer(p);
                        DrawLayer(c, matte, t, root, 1, byInd);
                        c.Restore();
                    }
                    c.Restore();
                }
                else DrawLayer(c, layer, t, root, alpha, byInd);
            }
        }

        void DrawLayer(SKCanvas c, LottieLayer layer, double t, M root, double alpha, Dictionary<int, LottieLayer> byInd)
        {
            if (t < layer.InPoint || t >= layer.OutPoint) return;
            double lt = (t - layer.StartTime) / layer.Stretch;
            var m = root * WorldMatrix(layer, t, byInd, 0);
            double a = alpha * layer.Transform.Opacity(lt);
            if (a <= 0.001) return;

            c.Save();
            if (layer.Masks.Count > 0) ApplyMasks(c, layer, lt, m);
            switch (layer.Type)
            {
                case 0:   // precomposition
                    List<LottieLayer> inner;
                    if (layer.RefId != null && _assets.TryGetValue(layer.RefId, out inner))
                    {
                        double it = layer.TimeRemap != null ? layer.TimeRemap.Value(lt)[0] * FrameRate : lt;
                        if (layer.CompWidth > 0) c.ClipPath(RectPath(0, 0, layer.CompWidth, layer.CompHeight, m));
                        DrawLayers(c, inner, it, m, a);
                    }
                    break;
                case 1:   // solid color
                    using (var paint = new SKPaint { IsAntialias = true, Color = layer.SolidColor.WithAlpha((byte)(layer.SolidColor.Alpha * a)) })
                        c.DrawPath(RectPath(0, 0, layer.CompWidth, layer.CompHeight, m), paint);
                    break;
                case 4:   // shapes
                    ShapeDraw.Draw(c, layer.Shapes, lt, m, a);
                    break;
            }
            c.Restore();
        }

        static M WorldMatrix(LottieLayer layer, double t, Dictionary<int, LottieLayer> byInd, int depth)
        {
            double lt = (t - layer.StartTime) / layer.Stretch;
            var m = layer.Transform.Matrix(lt);
            LottieLayer parent;
            if (depth < 20 && layer.Parent != int.MinValue && byInd.TryGetValue(layer.Parent, out parent))
                m = WorldMatrix(parent, t, byInd, depth + 1) * m;
            return m;
        }

        static void ApplyMasks(SKCanvas c, LottieLayer layer, double t, M m)
        {
            SKPath clip = null;
            foreach (var mask in layer.Masks)
            {
                if (mask.Mode == "n") continue;
                var p = mask.Shape.Path(t, m);
                if (mask.Inverted)
                {
                    var all = RectPath(-100000, -100000, 200000, 200000, M.Identity);
                    p = all.Op(p, SKPathOp.Difference) ?? p;
                }
                if (clip == null) clip = mask.Mode == "s" ? RectPath(-100000, -100000, 200000, 200000, M.Identity).Op(p, SKPathOp.Difference) : p;
                else if (mask.Mode == "a") clip = clip.Op(p, SKPathOp.Union) ?? clip;
                else if (mask.Mode == "s") clip = clip.Op(p, SKPathOp.Difference) ?? clip;
                else if (mask.Mode == "i") clip = clip.Op(p, SKPathOp.Intersect) ?? clip;
            }
            if (clip != null) c.ClipPath(clip, SKClipOperation.Intersect, true);
        }

        internal static SKPath RectPath(double x, double y, double w, double h, M m)
        {
            var p = new SKPath();
            p.AddRect(new SKRect((float)x, (float)y, (float)(x + w), (float)(y + h)));
            p.Transform(m.Sk);
            return p;
        }
    }

    // ---------------- layers ----------------

    sealed class LottieLayer
    {
        public int Type, Index = int.MinValue, Parent = int.MinValue, MatteMode;
        public bool IsMatteSource, Hidden;
        public double InPoint, OutPoint, StartTime, Stretch = 1, CompWidth, CompHeight;
        public string RefId;
        public LTransform Transform;
        public Prop TimeRemap;
        public SKColor SolidColor;
        public List<ShapeItem> Shapes = new List<ShapeItem>();
        public List<Mask> Masks = new List<Mask>();

        public static List<LottieLayer> ParseAll(List<object> list)
        {
            var result = new List<LottieLayer>();
            foreach (var o in list)
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                var l = new LottieLayer
                {
                    Type = (int)J.Num(d, "ty", 3),
                    InPoint = J.Num(d, "ip", 0),
                    OutPoint = J.Num(d, "op", 1e9),
                    StartTime = J.Num(d, "st", 0),
                    Stretch = J.Num(d, "sr", 1),
                    RefId = J.Str(d, "refId"),
                    MatteMode = (int)J.Num(d, "tt", 0),
                    IsMatteSource = J.Num(d, "td", 0) == 1,
                    Hidden = J.Bool(d, "hd"),
                    CompWidth = J.Num(d, "w", J.Num(d, "sw", 0)),
                    CompHeight = J.Num(d, "h", J.Num(d, "sh", 0)),
                    Transform = new LTransform(J.Dict(d, "ks")),
                };
                if (l.Stretch == 0) l.Stretch = 1;
                if (d.ContainsKey("ind")) l.Index = (int)J.Num(d, "ind", 0);
                if (d.ContainsKey("parent")) l.Parent = (int)J.Num(d, "parent", 0);
                if (d.ContainsKey("tm")) l.TimeRemap = new Prop(d["tm"]);
                if (d.ContainsKey("sc")) l.SolidColor = J.HexColor(J.Str(d, "sc"));
                l.Shapes = ShapeItem.ParseAll(J.List(d, "shapes"));
                foreach (var mo in J.List(d, "masksProperties"))
                {
                    var md = mo as Dictionary<string, object>;
                    if (md != null) l.Masks.Add(new Mask { Mode = J.Str(md, "mode") ?? "a", Inverted = J.Bool(md, "inv"), Shape = new PathShape(md.ContainsKey("pt") ? md["pt"] : null) });
                }
                result.Add(l);
            }
            return result;
        }
    }

    sealed class Mask
    {
        public string Mode;
        public bool Inverted;
        public PathShape Shape;
    }

    sealed class LTransform
    {
        readonly Prop _a, _p, _px, _py, _s, _r, _o;

        public LTransform(Dictionary<string, object> d)
        {
            if (d == null) d = new Dictionary<string, object>();
            _a = Prop.Of(d, "a");
            var p = J.Dict(d, "p");
            if (p != null && J.Bool(p, "s")) { _px = Prop.Of(p, "x"); _py = Prop.Of(p, "y"); }
            else _p = Prop.Of(d, "p");
            _s = Prop.Of(d, "s");
            _r = Prop.Of(d, "r") ?? Prop.Of(d, "rz");
            _o = Prop.Of(d, "o");
        }

        public double Opacity(double t) { return _o != null ? Clamp(_o.Value(t)[0] / 100) : 1; }

        public M Matrix(double t)
        {
            double ax = 0, ay = 0, px = 0, py = 0, sx = 1, sy = 1, r = 0;
            if (_a != null) { var v = _a.Value(t); ax = v[0]; ay = v.Length > 1 ? v[1] : 0; }
            if (_p != null) { var v = _p.Value(t); px = v[0]; py = v.Length > 1 ? v[1] : 0; }
            if (_px != null) px = _px.Value(t)[0];
            if (_py != null) py = _py.Value(t)[0];
            if (_s != null) { var v = _s.Value(t); sx = v[0] / 100; sy = (v.Length > 1 ? v[1] : v[0]) / 100; }
            if (_r != null) r = _r.Value(t)[0];
            return M.Translate(px, py) * M.Rotate(r) * M.Scale(sx, sy) * M.Translate(-ax, -ay);
        }

        static double Clamp(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
    }

    // ---------------- shapes ----------------

    abstract class ShapeItem
    {
        public bool Hidden;

        public static List<ShapeItem> ParseAll(List<object> list)
        {
            var result = new List<ShapeItem>();
            foreach (var o in list)
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                ShapeItem item = null;
                switch (J.Str(d, "ty"))
                {
                    case "gr": item = new GroupItem(d); break;
                    case "sh": item = new PathItem(d); break;
                    case "rc": item = new RectItem(d); break;
                    case "el": item = new EllipseItem(d); break;
                    case "sr": item = new StarItem(d); break;
                    case "fl": item = new FillItem(d, false); break;
                    case "gf": item = new FillItem(d, true); break;
                    case "st": item = new StrokeItem(d, false); break;
                    case "gs": item = new StrokeItem(d, true); break;
                    case "tm": item = new TrimItem(d); break;
                    case "tr": item = new TransformItem(d); break;
                }
                if (item == null) continue;
                item.Hidden = J.Bool(d, "hd");
                if (!item.Hidden) result.Add(item);
            }
            return result;
        }
    }

    abstract class GeometryItem : ShapeItem
    {
        public abstract SKPath Path(double t, M m);
    }

    sealed class GroupItem : ShapeItem
    {
        public readonly List<ShapeItem> Items;
        public readonly LTransform Transform;

        public GroupItem(Dictionary<string, object> d)
        {
            Items = ParseAll(J.List(d, "it"));
            foreach (var i in Items)
            {
                var tr = i as TransformItem;
                if (tr != null) Transform = tr.Transform;
            }
        }
    }

    sealed class TransformItem : ShapeItem
    {
        public readonly LTransform Transform;
        public TransformItem(Dictionary<string, object> d) { Transform = new LTransform(d); }
    }

    sealed class PathItem : GeometryItem
    {
        readonly PathShape _shape;
        public PathItem(Dictionary<string, object> d) { _shape = new PathShape(d.ContainsKey("ks") ? d["ks"] : null); }
        public override SKPath Path(double t, M m) { return _shape.Path(t, m); }
    }

    sealed class RectItem : GeometryItem
    {
        readonly Prop _p, _s, _r;
        public RectItem(Dictionary<string, object> d) { _p = Prop.Of(d, "p"); _s = Prop.Of(d, "s"); _r = Prop.Of(d, "r"); }
        public override SKPath Path(double t, M m)
        {
            var p = _p != null ? _p.Value(t) : new double[] { 0, 0 };
            var s = _s != null ? _s.Value(t) : new double[] { 0, 0 };
            double r = _r != null ? _r.Value(t)[0] : 0;
            var path = new SKPath();
            var rect = new SKRect((float)(p[0] - s[0] / 2), (float)(p[1] - s[1] / 2), (float)(p[0] + s[0] / 2), (float)(p[1] + s[1] / 2));
            if (r > 0) path.AddRoundedRect(rect, (float)r, (float)r); else path.AddRect(rect);
            path.Transform(m.Sk);
            return path;
        }
    }

    sealed class EllipseItem : GeometryItem
    {
        readonly Prop _p, _s;
        public EllipseItem(Dictionary<string, object> d) { _p = Prop.Of(d, "p"); _s = Prop.Of(d, "s"); }
        public override SKPath Path(double t, M m)
        {
            var p = _p != null ? _p.Value(t) : new double[] { 0, 0 };
            var s = _s != null ? _s.Value(t) : new double[] { 0, 0 };
            var path = new SKPath();
            path.AddOval(new SKRect((float)(p[0] - s[0] / 2), (float)(p[1] - s[1] / 2), (float)(p[0] + s[0] / 2), (float)(p[1] + s[1] / 2)));
            path.Transform(m.Sk);
            return path;
        }
    }

    sealed class StarItem : GeometryItem
    {
        readonly Prop _p, _pt, _r, _ir, _or;
        readonly bool _polygon;
        public StarItem(Dictionary<string, object> d)
        {
            _p = Prop.Of(d, "p"); _pt = Prop.Of(d, "pt"); _r = Prop.Of(d, "r"); _ir = Prop.Of(d, "ir"); _or = Prop.Of(d, "or");
            _polygon = J.Num(d, "sy", 1) == 2;
        }
        public override SKPath Path(double t, M m)
        {
            var p = _p != null ? _p.Value(t) : new double[] { 0, 0 };
            int points = (int)Math.Round(_pt != null ? _pt.Value(t)[0] : 5);
            double rot = (_r != null ? _r.Value(t)[0] : 0) - 90;
            double outer = _or != null ? _or.Value(t)[0] : 10, inner = _ir != null ? _ir.Value(t)[0] : 5;
            var path = new SKPath();
            int n = _polygon ? points : points * 2;
            for (int i = 0; i < n; i++)
            {
                double rad = _polygon || i % 2 == 0 ? outer : inner;
                double ang = (rot + 360.0 * i / n) * Math.PI / 180;
                var pt = new SKPoint((float)(p[0] + rad * Math.Cos(ang)), (float)(p[1] + rad * Math.Sin(ang)));
                if (i == 0) path.MoveTo(pt); else path.LineTo(pt);
            }
            path.Close();
            path.Transform(m.Sk);
            return path;
        }
    }

    sealed class FillItem : ShapeItem
    {
        public readonly Prop Color, Opacity;
        public readonly Gradient Gradient;
        public readonly bool EvenOdd;
        public FillItem(Dictionary<string, object> d, bool gradient)
        {
            Color = Prop.Of(d, "c"); Opacity = Prop.Of(d, "o");
            EvenOdd = J.Num(d, "r", 1) == 2;
            if (gradient) Gradient = new Gradient(d);
        }
    }

    sealed class StrokeItem : ShapeItem
    {
        public readonly Prop Color, Opacity, Width;
        public readonly Gradient Gradient;
        public readonly SKStrokeCap Cap;
        public readonly SKStrokeJoin Join;
        public readonly float Miter;
        public StrokeItem(Dictionary<string, object> d, bool gradient)
        {
            Color = Prop.Of(d, "c"); Opacity = Prop.Of(d, "o"); Width = Prop.Of(d, "w");
            int lc = (int)J.Num(d, "lc", 2), lj = (int)J.Num(d, "lj", 2);
            Cap = lc == 1 ? SKStrokeCap.Butt : lc == 3 ? SKStrokeCap.Square : SKStrokeCap.Round;
            Join = lj == 1 ? SKStrokeJoin.Miter : lj == 3 ? SKStrokeJoin.Bevel : SKStrokeJoin.Round;
            Miter = (float)J.Num(d, "ml", 4);
            if (gradient) Gradient = new Gradient(d);
        }
    }

    sealed class Gradient
    {
        readonly Prop _s, _e, _g;
        readonly int _count;
        readonly bool _radial;
        public Gradient(Dictionary<string, object> d)
        {
            _s = Prop.Of(d, "s"); _e = Prop.Of(d, "e");
            _radial = J.Num(d, "t", 1) == 2;
            var g = J.Dict(d, "g");
            if (g != null) { _count = (int)J.Num(g, "p", 0); _g = Prop.Of(g, "k"); }
        }

        public SKShader Shader(double t, M m, double alpha)
        {
            if (_g == null || _count <= 0) return null;
            var v = _g.Value(t);
            int n = Math.Min(_count, v.Length / 4);
            if (n <= 0) return null;
            var colors = new SKColor[n];
            var pos = new float[n];
            int alphaPairs = (v.Length - n * 4) / 2;
            for (int i = 0; i < n; i++)
            {
                pos[i] = (float)v[i * 4];
                double a = 1;
                if (alphaPairs > 0) a = AlphaAt(v, n * 4, alphaPairs, v[i * 4]);
                colors[i] = new SKColor(B(v[i * 4 + 1]), B(v[i * 4 + 2]), B(v[i * 4 + 3]), B(a * alpha));
            }
            var s = _s != null ? _s.Value(t) : new double[] { 0, 0 };
            var e = _e != null ? _e.Value(t) : new double[] { 0, 0 };
            var p0 = m.Map(s[0], s[1]);
            var p1 = m.Map(e[0], e[1]);
            if (_radial)
            {
                float r = (float)Math.Sqrt((p1.X - p0.X) * (p1.X - p0.X) + (p1.Y - p0.Y) * (p1.Y - p0.Y));
                if (r <= 0) r = 0.01f;
                return SKShader.CreateRadialGradient(p0, r, colors, pos, SKShaderTileMode.Clamp);
            }
            return SKShader.CreateLinearGradient(p0, p1, colors, pos, SKShaderTileMode.Clamp);
        }

        static double AlphaAt(double[] v, int start, int pairs, double at)
        {
            double prevP = v[start], prevA = v[start + 1];
            if (at <= prevP) return prevA;
            for (int i = 1; i < pairs; i++)
            {
                double p = v[start + i * 2], a = v[start + i * 2 + 1];
                if (at <= p) return p - prevP < 1e-6 ? a : prevA + (a - prevA) * (at - prevP) / (p - prevP);
                prevP = p; prevA = a;
            }
            return prevA;
        }

        internal static byte B(double v) { v = v < 0 ? 0 : v > 1 ? 1 : v; return (byte)Math.Round(v * 255); }
    }

    sealed class TrimItem : ShapeItem
    {
        readonly Prop _s, _e, _o;
        public TrimItem(Dictionary<string, object> d) { _s = Prop.Of(d, "s"); _e = Prop.Of(d, "e"); _o = Prop.Of(d, "o"); }

        public void Apply(List<SKPath> paths, double t)
        {
            double s = (_s != null ? _s.Value(t)[0] : 0) / 100, e = (_e != null ? _e.Value(t)[0] : 100) / 100;
            double o = (_o != null ? _o.Value(t)[0] : 0) / 360;
            if (s > e) { var x = s; s = e; e = x; }
            if (s <= 0.0001 && e >= 0.9999) return;
            for (int i = 0; i < paths.Count; i++) paths[i] = Trim(paths[i], s + o, e + o);
        }

        static SKPath Trim(SKPath path, double from, double to)
        {
            var result = new SKPath();
            if (to - from <= 0.0001) return result;
            using (var measure = new SKPathMeasure(path, false))
            {
                // each contour is trimmed on its own, as Lottie does by default
                do
                {
                    float len = measure.Length;
                    if (len <= 0) continue;
                    Segment(measure, len, from, to, result);
                } while (measure.NextContour());
            }
            return result;
        }

        static void Segment(SKPathMeasure measure, float len, double from, double to, SKPath into)
        {
            // offsets can wrap past the end
            double f = from - Math.Floor(from), span = to - from;
            if (span >= 1) { measure.GetSegment(0, len, into, true); return; }
            double end = f + span;
            if (end <= 1) measure.GetSegment((float)(f * len), (float)(end * len), into, true);
            else
            {
                measure.GetSegment((float)(f * len), len, into, true);
                measure.GetSegment(0, (float)((end - 1) * len), into, true);
            }
        }
    }

    static class ShapeDraw
    {
        public static void Draw(SKCanvas c, List<ShapeItem> items, double t, M m, double alpha)
        {
            // later items sit below earlier ones; a fill or stroke paints the shapes listed before it
            for (int i = items.Count - 1; i >= 0; i--)
            {
                var item = items[i];
                var group = item as GroupItem;
                if (group != null)
                {
                    var gm = group.Transform != null ? m * group.Transform.Matrix(t) : m;
                    double ga = group.Transform != null ? alpha * group.Transform.Opacity(t) : alpha;
                    if (ga > 0.001) Draw(c, group.Items, t, gm, ga);
                    continue;
                }
                var fill = item as FillItem;
                var stroke = item as StrokeItem;
                if (fill == null && stroke == null) continue;
                var paths = Collect(items, i, t, m);
                if (paths.Count == 0) continue;
                using (var paint = new SKPaint { IsAntialias = true })
                {
                    if (fill != null) SetUp(paint, fill.Color, fill.Opacity, fill.Gradient, t, m, alpha);
                    else
                    {
                        SetUp(paint, stroke.Color, stroke.Opacity, stroke.Gradient, t, m, alpha);
                        paint.Style = SKPaintStyle.Stroke;
                        paint.StrokeWidth = (float)((stroke.Width != null ? stroke.Width.Value(t)[0] : 1) * m.ScaleFactor);
                        paint.StrokeCap = stroke.Cap;
                        paint.StrokeJoin = stroke.Join;
                        paint.StrokeMiter = stroke.Miter;
                        if (paint.StrokeWidth <= 0) continue;
                    }
                    if (paint.Color.Alpha == 0 && paint.Shader == null) continue;
                    foreach (var p in paths)
                    {
                        if (fill != null) p.FillType = fill.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
                        c.DrawPath(p, paint);
                    }
                    if (paint.Shader != null) paint.Shader.Dispose();
                }
                foreach (var p in paths) p.Dispose();
            }
        }

        static void SetUp(SKPaint paint, Prop color, Prop opacity, Gradient gradient, double t, M m, double alpha)
        {
            double o = (opacity != null ? opacity.Value(t)[0] / 100 : 1) * alpha;
            if (gradient != null)
            {
                paint.Color = SKColors.White;
                paint.Shader = gradient.Shader(t, m, o);
                return;
            }
            var c = color != null ? color.Value(t) : new double[] { 0, 0, 0, 1 };
            // old files give colors as 0 to 255
            double k = c.Length >= 3 && (c[0] > 1 || c[1] > 1 || c[2] > 1) ? 1.0 / 255 : 1;
            paint.Color = new SKColor(Gradient.B(c[0] * k), Gradient.B(c[1] * k), Gradient.B(c[2] * k), Gradient.B(o));
        }

        /// <summary>The shapes listed before index "upto" (groups included), in canvas space.</summary>
        static List<SKPath> Collect(List<ShapeItem> items, int upto, double t, M m)
        {
            var paths = new List<SKPath>();
            for (int i = 0; i < upto; i++)
            {
                var item = items[i];
                var geo = item as GeometryItem;
                if (geo != null) { paths.Add(geo.Path(t, m)); continue; }
                var group = item as GroupItem;
                if (group != null)
                {
                    var gm = group.Transform != null ? m * group.Transform.Matrix(t) : m;
                    paths.AddRange(Collect(group.Items, group.Items.Count, t, gm));
                    continue;
                }
                var trim = item as TrimItem;
                if (trim != null) trim.Apply(paths, t);
            }
            return paths;
        }
    }

    // ---------------- animated values ----------------

    sealed class Prop
    {
        readonly double[] _static;
        readonly List<Key> _keys;

        sealed class Key
        {
            public double T;
            public double[] S, E, To, Ti;
            public double Ox, Oy, Ix, Iy;
            public bool Hold;
        }

        public static Prop Of(Dictionary<string, object> d, string name)
        {
            return d != null && d.ContainsKey(name) && d[name] != null ? new Prop(d[name]) : null;
        }

        public Prop(object raw)
        {
            var d = raw as Dictionary<string, object>;
            object k = d != null && d.ContainsKey("k") ? d["k"] : raw;
            var list = k as List<object>;
            if (list != null && list.Count > 0 && list[0] is Dictionary<string, object>)
            {
                _keys = new List<Key>();
                foreach (var o in list)
                {
                    var kd = o as Dictionary<string, object>;
                    if (kd == null) continue;
                    var key = new Key
                    {
                        T = J.Num(kd, "t", 0),
                        S = J.Nums(kd, "s"),
                        E = J.Nums(kd, "e"),
                        To = J.Nums(kd, "to"),
                        Ti = J.Nums(kd, "ti"),
                        Hold = J.Num(kd, "h", 0) == 1,
                    };
                    var oo = J.Dict(kd, "o");
                    var ii = J.Dict(kd, "i");
                    key.Ox = oo != null ? J.First(oo, "x", 0) : 0;
                    key.Oy = oo != null ? J.First(oo, "y", 0) : 0;
                    key.Ix = ii != null ? J.First(ii, "x", 1) : 1;
                    key.Iy = ii != null ? J.First(ii, "y", 1) : 1;
                    _keys.Add(key);
                }
                if (_keys.Count == 0) { _keys = null; _static = new double[] { 0 }; }
            }
            else _static = J.ToNums(k) ?? new double[] { 0 };
        }

        public double[] Value(double t)
        {
            if (_keys == null) return _static;
            var first = _keys[0];
            if (t <= first.T || _keys.Count == 1) return first.S ?? first.E ?? new double[] { 0 };
            for (int i = 0; i < _keys.Count - 1; i++)
            {
                var a = _keys[i];
                var b = _keys[i + 1];
                if (t >= b.T) continue;
                var from = a.S ?? new double[] { 0 };
                if (a.Hold) return from;
                var to = a.E ?? b.S ?? from;
                double span = b.T - a.T;
                double x = span <= 0 ? 1 : (t - a.T) / span;
                double y = Ease(a.Ox, a.Oy, a.Ix, a.Iy, x);
                return Lerp(from, to, y, a.To, a.Ti);
            }
            var last = _keys[_keys.Count - 1];
            if (last.S != null) return last.S;
            var prev = _keys[_keys.Count - 2];
            return prev.E ?? prev.S ?? new double[] { 0 };
        }

        static double[] Lerp(double[] a, double[] b, double y, double[] to, double[] ti)
        {
            int n = Math.Min(a.Length, b.Length);
            var r = new double[n];
            // positions can move along a curve
            if (to != null && ti != null && n >= 2 && to.Length >= 2 && ti.Length >= 2 && (to[0] != 0 || to[1] != 0 || ti[0] != 0 || ti[1] != 0))
            {
                double u = 1 - y;
                for (int i = 0; i < n; i++)
                {
                    double c1 = a[i] + (i < to.Length ? to[i] : 0), c2 = b[i] + (i < ti.Length ? ti[i] : 0);
                    r[i] = u * u * u * a[i] + 3 * u * u * y * c1 + 3 * u * y * y * c2 + y * y * y * b[i];
                }
                return r;
            }
            for (int i = 0; i < n; i++) r[i] = a[i] + (b[i] - a[i]) * y;
            return r;
        }

        /// <summary>CSS-style cubic easing from (0,0) to (1,1) through (ox,oy) and (ix,iy).</summary>
        internal static double Ease(double ox, double oy, double ix, double iy, double x)
        {
            if (x <= 0) return 0;
            if (x >= 1) return 1;
            if (Math.Abs(ox - oy) < 1e-9 && Math.Abs(ix - iy) < 1e-9) return x;
            double lo = 0, hi = 1, u = x;
            for (int i = 0; i < 30; i++)
            {
                u = (lo + hi) / 2;
                double bx = Bez(ox, ix, u);
                if (Math.Abs(bx - x) < 1e-5) break;
                if (bx < x) lo = u; else hi = u;
            }
            return Bez(oy, iy, u);
        }

        static double Bez(double p1, double p2, double u)
        {
            double v = 1 - u;
            return 3 * v * v * u * p1 + 3 * v * u * u * p2 + u * u * u;
        }
    }

    /// <summary>An animated Bezier path ({i, o, v, c}).</summary>
    sealed class PathShape
    {
        readonly Bez _static;
        readonly List<Tuple<double, Bez, Bez, double[]>> _keys;   // time, from, to, easing (ox, oy, ix, iy, hold)

        sealed class Bez
        {
            public double[][] I, O, V;
            public bool Closed;
        }

        public PathShape(object raw)
        {
            var d = raw as Dictionary<string, object>;
            object k = d != null && d.ContainsKey("k") ? d["k"] : raw;
            var list = k as List<object>;
            if (list != null && list.Count > 0 && list[0] is Dictionary<string, object> && ((Dictionary<string, object>)list[0]).ContainsKey("t"))
            {
                _keys = new List<Tuple<double, Bez, Bez, double[]>>();
                foreach (var o in list)
                {
                    var kd = o as Dictionary<string, object>;
                    if (kd == null) continue;
                    var oo = J.Dict(kd, "o");
                    var ii = J.Dict(kd, "i");
                    var ease = new double[]
                    {
                        oo != null ? J.First(oo, "x", 0) : 0, oo != null ? J.First(oo, "y", 0) : 0,
                        ii != null ? J.First(ii, "x", 1) : 1, ii != null ? J.First(ii, "y", 1) : 1,
                        J.Num(kd, "h", 0)
                    };
                    _keys.Add(Tuple.Create(J.Num(kd, "t", 0), ParseBez(FirstOf(kd, "s")), ParseBez(FirstOf(kd, "e")), ease));
                }
            }
            else _static = ParseBez(k is List<object> && ((List<object>)k).Count > 0 ? ((List<object>)k)[0] : k);
        }

        static object FirstOf(Dictionary<string, object> d, string name)
        {
            if (!d.ContainsKey(name)) return null;
            var l = d[name] as List<object>;
            return l != null && l.Count > 0 ? l[0] : d[name];
        }

        static Bez ParseBez(object o)
        {
            var d = o as Dictionary<string, object>;
            if (d == null) return null;
            return new Bez { I = Points(J.List(d, "i")), O = Points(J.List(d, "o")), V = Points(J.List(d, "v")), Closed = J.Bool(d, "c") };
        }

        static double[][] Points(List<object> list)
        {
            var r = new double[list.Count][];
            for (int i = 0; i < list.Count; i++) r[i] = J.ToNums(list[i]) ?? new double[] { 0, 0 };
            return r;
        }

        Bez At(double t)
        {
            if (_keys == null) return _static;
            if (t <= _keys[0].Item1 || _keys.Count == 1) return _keys[0].Item2 ?? _keys[0].Item3;
            for (int i = 0; i < _keys.Count - 1; i++)
            {
                var a = _keys[i];
                var b = _keys[i + 1];
                if (t >= b.Item1) continue;
                var from = a.Item2;
                if (a.Item4[4] == 1 || from == null) return from;
                var to = a.Item3 ?? b.Item2 ?? from;
                double span = b.Item1 - a.Item1;
                double x = span <= 0 ? 1 : (t - a.Item1) / span;
                double y = Prop.Ease(a.Item4[0], a.Item4[1], a.Item4[2], a.Item4[3], x);
                return Mix(from, to, y);
            }
            var last = _keys[_keys.Count - 1];
            return last.Item2 ?? _keys[_keys.Count - 2].Item3 ?? _keys[_keys.Count - 2].Item2;
        }

        static Bez Mix(Bez a, Bez b, double y)
        {
            if (b == null || a.V.Length != b.V.Length) return y < 1 ? a : b;
            int n = a.V.Length;
            var r = new Bez { I = new double[n][], O = new double[n][], V = new double[n][], Closed = a.Closed };
            for (int i = 0; i < n; i++)
            {
                r.I[i] = Mix2(a.I, b.I, i, y);
                r.O[i] = Mix2(a.O, b.O, i, y);
                r.V[i] = Mix2(a.V, b.V, i, y);
            }
            return r;
        }

        static double[] Mix2(double[][] a, double[][] b, int i, double y)
        {
            var p = i < a.Length ? a[i] : new double[] { 0, 0 };
            var q = i < b.Length ? b[i] : p;
            return new[] { p[0] + (q[0] - p[0]) * y, p[1] + (q[1] - p[1]) * y };
        }

        public SKPath Path(double t, M m)
        {
            var path = new SKPath();
            var b = At(t);
            if (b == null || b.V.Length == 0) return path;
            int n = b.V.Length;
            path.MoveTo(m.Map(b.V[0][0], b.V[0][1]));
            int segments = b.Closed ? n : n - 1;
            for (int i = 0; i < segments; i++)
            {
                int j = (i + 1) % n;
                var v0 = b.V[i];
                var v1 = b.V[j];
                var o = i < b.O.Length ? b.O[i] : new double[] { 0, 0 };
                var ii = j < b.I.Length ? b.I[j] : new double[] { 0, 0 };
                path.CubicTo(m.Map(v0[0] + o[0], v0[1] + o[1]), m.Map(v1[0] + ii[0], v1[1] + ii[1]), m.Map(v1[0], v1[1]));
            }
            if (b.Closed) path.Close();
            return path;
        }
    }

    // ---------------- 2D affine matrix: x' = A x + C y + E, y' = B x + D y + F ----------------

    struct M
    {
        public double A, B, C, D, E, F;

        public static readonly M Identity = new M { A = 1, D = 1 };

        public static M Translate(double x, double y) { return new M { A = 1, D = 1, E = x, F = y }; }
        public static M Scale(double x, double y) { return new M { A = x, D = y }; }
        public static M Rotate(double degrees)
        {
            double r = degrees * Math.PI / 180, cos = Math.Cos(r), sin = Math.Sin(r);
            return new M { A = cos, B = sin, C = -sin, D = cos };
        }

        public static M operator *(M l, M r)
        {
            return new M
            {
                A = l.A * r.A + l.C * r.B,
                B = l.B * r.A + l.D * r.B,
                C = l.A * r.C + l.C * r.D,
                D = l.B * r.C + l.D * r.D,
                E = l.A * r.E + l.C * r.F + l.E,
                F = l.B * r.E + l.D * r.F + l.F,
            };
        }

        public SKPoint Map(double x, double y) { return new SKPoint((float)(A * x + C * y + E), (float)(B * x + D * y + F)); }

        public double ScaleFactor { get { return Math.Sqrt(Math.Abs(A * D - B * C)); } }

        public SKMatrix Sk
        {
            get
            {
                return new SKMatrix
                {
                    ScaleX = (float)A, SkewX = (float)C, TransX = (float)E,
                    SkewY = (float)B, ScaleY = (float)D, TransY = (float)F,
                    Persp0 = 0, Persp1 = 0, Persp2 = 1
                };
            }
        }
    }

    // ---------------- JSON ----------------

    static class J
    {
        public static double Num(Dictionary<string, object> d, string k, double fallback)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return fallback;
            if (v is double) return (double)v;
            if (v is bool) return (bool)v ? 1 : 0;
            var l = v as List<object>;
            if (l != null && l.Count > 0 && l[0] is double) return (double)l[0];
            return fallback;
        }

        public static double First(Dictionary<string, object> d, string k, double fallback) { return Num(d, k, fallback); }

        public static bool Bool(Dictionary<string, object> d, string k) { return Num(d, k, 0) != 0; }

        public static string Str(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) ? v as string : null;
        }

        public static Dictionary<string, object> Dict(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) ? v as Dictionary<string, object> : null;
        }

        public static List<object> List(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) && v is List<object> ? (List<object>)v : new List<object>();
        }

        public static double[] Nums(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) ? ToNums(v) : null;
        }

        public static double[] ToNums(object v)
        {
            if (v is double) return new[] { (double)v };
            var l = v as List<object>;
            if (l == null) return null;
            var r = new double[l.Count];
            for (int i = 0; i < l.Count; i++) r[i] = l[i] is double ? (double)l[i] : 0;
            return r;
        }

        public static SKColor HexColor(string hex)
        {
            SKColor c;
            return hex != null && SKColor.TryParse(hex, out c) ? c : SKColors.Black;
        }
    }

    /// <summary>A small JSON reader: objects, arrays, numbers (as double), strings, true/false/null.</summary>
    static class MiniJson
    {
        public static object Parse(string s)
        {
            int i = 0;
            return Value(s, ref i);
        }

        static void Skip(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object Value(string s, ref int i)
        {
            Skip(s, ref i);
            if (i >= s.Length) return null;
            char ch = s[i];
            if (ch == '{')
            {
                var d = new Dictionary<string, object>();
                i++;
                while (true)
                {
                    Skip(s, ref i);
                    if (i >= s.Length) return d;
                    if (s[i] == '}') { i++; return d; }
                    if (s[i] == ',') { i++; continue; }
                    string key = Str(s, ref i);
                    Skip(s, ref i);
                    if (i < s.Length && s[i] == ':') i++;
                    d[key] = Value(s, ref i);
                }
            }
            if (ch == '[')
            {
                var l = new List<object>();
                i++;
                while (true)
                {
                    Skip(s, ref i);
                    if (i >= s.Length) return l;
                    if (s[i] == ']') { i++; return l; }
                    if (s[i] == ',') { i++; continue; }
                    l.Add(Value(s, ref i));
                }
            }
            if (ch == '"') return Str(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (i == start) { i++; return null; }
            double v;
            double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
            return v;
        }

        static string Str(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') return "";
            i++;
            var sb = new StringBuilder();
            while (i < s.Length && s[i] != '"')
            {
                char ch = s[i++];
                if (ch != '\\' || i >= s.Length) { sb.Append(ch); continue; }
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 4 <= s.Length) { sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; }
                        break;
                    default: sb.Append(e); break;
                }
            }
            i++;
            return sb.ToString();
        }
    }
}
