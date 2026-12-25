using SkiaSharp;

namespace RetroTel
{
    /// <summary>
    /// Telegram stickers are WebP pictures, which Windows 10 Mobile can't decode. Skia (through
    /// SkiaSharp) decodes them, and the result is handed to XAML as PNG.
    /// </summary>
    public static class WebP
    {
        public static byte[] ToPng(byte[] data)
        {
            if (data == null || data.Length == 0) return null;
            using (var bitmap = SKBitmap.Decode(data))
            {
                if (bitmap == null) return null;
                using (var image = SKImage.FromBitmap(bitmap))
                using (var png = image.Encode(SKEncodedImageFormat.Png, 100))
                    return png != null ? png.ToArray() : null;
            }
        }
    }
}
