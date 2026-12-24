// Draws a QR code (for QR sign-in) as a black-on-white bitmap. Encoding is ZXing.Net's
// (Apache License 2.0); this only turns its module grid into pixels.
using System.Collections.Generic;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.UI.Xaml.Media.Imaging;
using ZXing;
using ZXing.QrCode;
using ZXing.QrCode.Internal;

namespace RetroTel
{
    static class Qr
    {
        public static WriteableBitmap Render(string text, int size)
        {
            var hints = new Dictionary<EncodeHintType, object>
            {
                { EncodeHintType.ERROR_CORRECTION, ErrorCorrectionLevel.M },
                { EncodeHintType.MARGIN, 2 }
            };
            var matrix = new QRCodeWriter().encode(text, BarcodeFormat.QR_CODE, size, size, hints);
            int w = matrix.Width, h = matrix.Height;
            var pixels = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    byte v = matrix[x, y] ? (byte)0 : (byte)255;
                    int i = (y * w + x) * 4;
                    pixels[i] = v; pixels[i + 1] = v; pixels[i + 2] = v; pixels[i + 3] = 255;   // BGRA
                }
            var bmp = new WriteableBitmap(w, h);
            using (var stream = bmp.PixelBuffer.AsStream()) stream.Write(pixels, 0, pixels.Length);
            bmp.Invalidate();
            return bmp;
        }
    }
}
