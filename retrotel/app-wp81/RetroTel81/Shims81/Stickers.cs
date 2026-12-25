// Windows Phone 8.1 has no WebP decoder and SkiaSharp doesn't run there, so stickers show their
// emoji instead. These stand-ins keep the shared chat code the same on both systems.
using System;
using Windows.UI.Xaml.Media;

namespace RetroTel
{
    public static class WebP
    {
        public static byte[] ToPng(byte[] data) { return null; }
    }

    public sealed class Lottie
    {
        public static Lottie Load(byte[] data) { return null; }
    }

    public sealed class WebM
    {
        public static WebM Read(byte[] data) { return null; }
    }

    public interface IStickerPlayer
    {
        ImageSource Source { get; }
        void Play();
        void Stop();
    }

    public sealed class StickerPlayer : IStickerPlayer
    {
        public StickerPlayer(Lottie anim, int size) { throw new NotSupportedException(); }
        public ImageSource Source { get { return null; } }
        public void Play() { }
        public void Stop() { }
    }

    public sealed class VideoStickerDecoder : IDisposable
    {
        public VideoStickerDecoder(WebM video) { throw new NotSupportedException(); }
        public static bool Available { get { return false; } }
        public void Dispose() { }
    }

    public sealed class VideoStickerPlayer : IStickerPlayer
    {
        public VideoStickerPlayer(VideoStickerDecoder decoder) { throw new NotSupportedException(); }
        public ImageSource Source { get { return null; } }
        public void Play() { }
        public void Stop() { }
    }
}
