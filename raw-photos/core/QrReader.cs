// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Collections.Generic;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace RawPhotos.Core
{
    /// <summary>Finds a QR code in a camera picture.</summary>
    public static class QrReader
    {
        /// <summary>The code's text, or null. Pixels are four bytes each: blue, green, red and one unused.</summary>
        public static string Read(byte[] bgra, int width, int height)
        {
            var gray = new byte[width * height];
            for (int i = 0; i < gray.Length; i++) gray[i] = bgra[i * 4 + 1];   // green is close enough to brightness
            var picture = new PlanarYUVLuminanceSource(gray, width, height, 0, 0, width, height, false);
            return new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(picture)),
                new Dictionary<DecodeHintType, object> { { DecodeHintType.TRY_HARDER, true } })?.Text;
        }
    }
}
