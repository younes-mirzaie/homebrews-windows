// Windows Phone 8.1 (WinRT) has no System.Security.Cryptography. The shared core only needs a
// random number generator and SHA-1/SHA-256, so these stand-ins give it the same names on top of
// Windows.Security.Cryptography.
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.Core;

namespace System.Security.Cryptography
{
    public abstract class RandomNumberGenerator : IDisposable
    {
        public static RandomNumberGenerator Create() { return new SystemRandom(); }
        public abstract void GetBytes(byte[] data);
        public void Dispose() { }

        sealed class SystemRandom : RandomNumberGenerator
        {
            public override void GetBytes(byte[] data)
            {
                if (data == null || data.Length == 0) return;
                byte[] random = CryptographicBuffer.GenerateRandom((uint)data.Length).ToArray();
                Buffer.BlockCopy(random, 0, data, 0, data.Length);
            }
        }
    }

    public abstract class HashAlgorithm : IDisposable
    {
        readonly string _name;
        protected HashAlgorithm(string name) { _name = name; }

        public byte[] ComputeHash(byte[] buffer)
        {
            return HashAlgorithmProvider.OpenAlgorithm(_name).HashData((buffer ?? new byte[0]).AsBuffer()).ToArray();
        }

        public byte[] ComputeHash(byte[] buffer, int offset, int count)
        {
            var part = new byte[count];
            Buffer.BlockCopy(buffer, offset, part, 0, count);
            return ComputeHash(part);
        }

        public void Dispose() { }
    }

    public sealed class SHA1 : HashAlgorithm
    {
        SHA1() : base(HashAlgorithmNames.Sha1) { }
        public static SHA1 Create() { return new SHA1(); }
    }

    public sealed class SHA256 : HashAlgorithm
    {
        SHA256() : base(HashAlgorithmNames.Sha256) { }
        public static SHA256 Create() { return new SHA256(); }
    }

    /// <summary>Not in Windows Phone 8.1's .NET; the core throws it when a handshake check fails.</summary>
    public class CryptographicException : Exception
    {
        public CryptographicException() { }
        public CryptographicException(string message) : base(message) { }
    }
}
