// Plays an animated sticker (Lottie, see Lottie.cs) into a picture XAML can show.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using SkiaSharp;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace RetroTel
{
    public sealed class StickerPlayer
    {
        readonly Lottie _anim;
        readonly int _px;
        readonly SKBitmap _sk;
        readonly WriteableBitmap _bmp;
        readonly byte[] _buffer;
        DispatcherTimer _timer;
        double _frame, _step;

        public ImageSource Source { get { return _bmp; } }

        /// <summary>Call on the UI thread.</summary>
        public StickerPlayer(Lottie anim, int px)
        {
            _anim = anim;
            _px = px;
            _sk = new SKBitmap(new SKImageInfo(px, px, SKColorType.Bgra8888, SKAlphaType.Premul));
            _bmp = new WriteableBitmap(px, px);
            _buffer = new byte[px * px * 4];
            _frame = anim.InPoint;
            Draw();
        }

        /// <summary>Plays the animation once from the start (at most 30 frames a second).</summary>
        public void Play()
        {
            double fps = Math.Max(1, Math.Min(_anim.FrameRate, 30));
            _step = _anim.FrameRate / fps;
            _frame = _anim.InPoint;
            if (_timer == null)
            {
                _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1 / fps) };
                _timer.Tick += (s, e) =>
                {
                    _frame += _step;
                    if (_frame >= _anim.OutPoint) { _frame = _anim.InPoint; _timer.Stop(); }
                    Draw();
                };
            }
            _timer.Start();
            Draw();
        }

        public void Stop() { if (_timer != null) _timer.Stop(); }

        void Draw()
        {
            try
            {
                using (var canvas = new SKCanvas(_sk))
                {
                    canvas.Clear(SKColors.Transparent);
                    _anim.Render(canvas, _frame, _px);
                }
                Marshal.Copy(_sk.GetPixels(), _buffer, 0, _buffer.Length);
                using (var stream = _bmp.PixelBuffer.AsStream())
                {
                    stream.Seek(0, SeekOrigin.Begin);
                    stream.Write(_buffer, 0, _buffer.Length);
                }
                _bmp.Invalidate();
            }
            catch { Stop(); }
        }
    }
}
