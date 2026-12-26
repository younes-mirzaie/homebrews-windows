// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
//
// Everything between the phone and a linked computer is encrypted. The computer's QR code gives both a
// secret key, new for each link, and each connection starts with a handshake of the Noise protocol
// (https://noiseprotocol.org, Noise_NNpsk0_25519_AESGCM_SHA256) that works only when both know it. It
// makes new keys every time, so a link key that leaks later doesn't open what was copied before.
// Plain http goes through the connection after that. The other side is core/secure.go in rawzy-companion.
//
// On the wire, each message has its length in front, in two bytes. A computer that isn't linked gets
// the length zero. Windows itself (bcrypt.dll) does the X25519 and AES, so this runs only there.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace RawPhotos.Core
{
    /// <summary>What a linked computer sends, decrypted, and what it gets, encrypted.</summary>
    sealed class SecureStream : Stream
    {
        const int MaxMessage = 65535, MaxPart = MaxMessage - Aes.TagSize;
        // both sides mix this into the handshake, so that a later version can't be mistaken for this one
        static readonly byte[] Protocol = Encoding.ASCII.GetBytes("Rawzy 1");

        readonly Stream _input, _output;
        readonly Aes _receive, _send;
        readonly byte[] _in = new byte[MaxMessage], _out = new byte[2 + MaxMessage];
        int _at, _end, _filled;

        /// <summary>The computer at the other side.</summary>
        public LinkedDevice Computer { get; private set; }

        SecureStream(Stream input, Stream output, LinkedDevice computer, Aes receive, Aes send)
        {
            _input = input; _output = output; Computer = computer; _receive = receive; _send = send;
        }

        /// <summary>Does the handshake. Null when it isn't one of these computers.</summary>
        public static SecureStream Open(Stream input, Stream output, IEnumerable<LinkedDevice> computers)
        {
            var hello = new byte[X25519.Size + Aes.TagSize];
            var length = new byte[2];
            if (!Fill(input, length, 2) || (length[0] << 8 | length[1]) != hello.Length || !Fill(input, hello, hello.Length)) return null;
            var theirs = new byte[X25519.Size];
            Array.Copy(hello, theirs, theirs.Length);
            foreach (var computer in computers)
            {
                var h = new Handshake(Protocol);
                h.MixKeyAndHash(computer.Key);
                h.MixHash(theirs, theirs.Length);
                h.MixKey(theirs);
                if (!h.Check(hello, theirs.Length)) continue;
                using (var mine = new X25519())
                {
                    var answer = new byte[2 + hello.Length];
                    answer[1] = (byte)hello.Length;
                    Array.Copy(mine.Public, 0, answer, 2, X25519.Size);
                    h.MixHash(mine.Public, X25519.Size);
                    h.MixKey(mine.Public);
                    h.MixKey(mine.Agree(theirs));
                    h.Sign(answer, 2 + X25519.Size);
                    output.Write(answer, 0, answer.Length);
                    output.Flush();
                }
                byte[] receive, send;
                h.Split(out receive, out send);
                return new SecureStream(input, output, computer, new Aes(receive), new Aes(send));
            }
            output.Write(new byte[2], 0, 2);
            output.Flush();
            return null;
        }

        static bool Fill(Stream s, byte[] b, int n)
        {
            for (int got = 0; got < n;)
            {
                int k = s.Read(b, got, n - got);
                if (k <= 0) return false;
                got += k;
            }
            return true;
        }

        public override int Read(byte[] b, int o, int n)
        {
            while (_at == _end)
            {
                var head = new byte[2];
                if (!Fill(_input, head, 2)) return 0;
                int length = head[0] << 8 | head[1];
                if (length < Aes.TagSize || !Fill(_input, _in, length)) return 0;
                if (!_receive.Decrypt(_in, 0, length - Aes.TagSize, null)) throw new IOException("a message was changed on the way");
                _at = 0;
                _end = length - Aes.TagSize;
            }
            n = Math.Min(n, _end - _at);
            Array.Copy(_in, _at, b, o, n);
            _at += n;
            return n;
        }

        public override void Write(byte[] b, int o, int n)
        {
            while (n > 0)
            {
                int k = Math.Min(n, MaxPart - _filled);
                Array.Copy(b, o, _out, 2 + _filled, k);
                _filled += k; o += k; n -= k;
                if (_filled == MaxPart) Send();
            }
        }

        void Send()
        {
            if (_filled == 0) return;
            _send.Encrypt(_out, 2, _filled, null);
            int length = _filled + Aes.TagSize;
            _out[0] = (byte)(length >> 8);
            _out[1] = (byte)length;
            _filled = 0;
            _output.Write(_out, 0, 2 + length);
        }

        public override void Flush() { Send(); _output.Flush(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _receive.Dispose(); _send.Dispose(); }
            base.Dispose(disposing);
        }

        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return false; } }
        public override bool CanWrite { get { return true; } }
        public override long Length { get { throw new NotSupportedException(); } }
        public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
        public override long Seek(long o, SeekOrigin w) { throw new NotSupportedException(); }
        public override void SetLength(long v) { throw new NotSupportedException(); }

        /// <summary>The symmetric state of the Noise specification, section 5.2.</summary>
        sealed class Handshake
        {
            byte[] _chain = Encoding.ASCII.GetBytes("Noise_NNpsk0_25519_AESGCM_SHA256"), _hash, _key;

            public Handshake(byte[] prologue)
            {
                _hash = _chain;   // the name is as long as a hash, so it is used as it is
                MixHash(prologue, prologue.Length);
            }

            public void MixHash(byte[] data, int length)
            {
                var all = new byte[_hash.Length + length];
                _hash.CopyTo(all, 0);
                Array.Copy(data, 0, all, _hash.Length, length);
                using (var sha = SHA256.Create()) _hash = sha.ComputeHash(all);
            }

            public void MixKey(byte[] data)
            {
                var k = Derive(data, 2);
                _chain = k[0];
                _key = k[1];
            }

            public void MixKeyAndHash(byte[] data)
            {
                var k = Derive(data, 3);
                _chain = k[0];
                MixHash(k[1], k[1].Length);
                _key = k[2];
            }

            /// <summary>Whether the other side, which sent this tag, has the same keys so far.</summary>
            public bool Check(byte[] message, int tag)
            {
                var sent = new byte[Aes.TagSize];
                Array.Copy(message, tag, sent, 0, sent.Length);
                using (var aes = new Aes(_key)) if (!aes.Decrypt(message, tag, 0, _hash)) return false;
                MixHash(sent, sent.Length);
                return true;
            }

            public void Sign(byte[] message, int tag)
            {
                using (var aes = new Aes(_key)) aes.Encrypt(message, tag, 0, _hash);
            }

            public void Split(out byte[] fromComputer, out byte[] toComputer)
            {
                var k = Derive(new byte[0], 2);
                fromComputer = k[0];
                toComputer = k[1];
            }

            /// <summary>HKDF.</summary>
            byte[][] Derive(byte[] data, int count)
            {
                var keys = new byte[count][];
                byte[] root;
                using (var mac = new HMACSHA256(_chain)) root = mac.ComputeHash(data);
                var last = new byte[0];
                for (int i = 0; i < count; i++)
                {
                    var next = new byte[last.Length + 1];
                    last.CopyTo(next, 0);
                    next[last.Length] = (byte)(i + 1);
                    using (var mac = new HMACSHA256(root)) keys[i] = last = mac.ComputeHash(next);
                }
                return keys;
            }
        }

        /// <summary>A new key pair for one connection.</summary>
        sealed class X25519 : IDisposable
        {
            public const int Size = 32;
            const int Header = 8;
            readonly IntPtr _provider, _pair;
            public readonly byte[] Public = new byte[Size];

            public X25519()
            {
                Native.Check(Native.BCryptOpenAlgorithmProvider(out _provider, "ECDH", null, 0));
                var curve = Encoding.Unicode.GetBytes("curve25519\0");
                Native.Check(Native.BCryptSetProperty(_provider, "ECCCurveName", curve, curve.Length, 0));
                Native.Check(Native.BCryptGenerateKeyPair(_provider, out _pair, 255, 0));
                Native.Check(Native.BCryptFinalizeKeyPair(_pair, 0));
                var blob = new byte[Header + 2 * Size];   // a header, X, and Y, which this curve doesn't use
                int length;
                Native.Check(Native.BCryptExportKey(_pair, IntPtr.Zero, "ECCPUBLICBLOB", blob, blob.Length, out length, 0));
                Array.Copy(blob, Header, Public, 0, Size);
            }

            public byte[] Agree(byte[] theirs)
            {
                var blob = new byte[Header + 2 * Size];
                BitConverter.GetBytes(0x504B4345).CopyTo(blob, 0);   // BCRYPT_ECDH_PUBLIC_GENERIC_MAGIC
                BitConverter.GetBytes(Size).CopyTo(blob, 4);
                theirs.CopyTo(blob, Header);
                IntPtr other, secret = IntPtr.Zero;
                Native.Check(Native.BCryptImportKeyPair(_provider, IntPtr.Zero, "ECCPUBLICBLOB", out other, blob, blob.Length, 0));
                try
                {
                    Native.Check(Native.BCryptSecretAgreement(_pair, other, out secret, 0));
                    var shared = new byte[Size];
                    int length;
                    Native.Check(Native.BCryptDeriveKey(secret, "TRUNCATE", IntPtr.Zero, shared, shared.Length, out length, 0));
                    Array.Reverse(shared);   // Windows gives the bytes the other way around
                    return shared;
                }
                finally
                {
                    if (secret != IntPtr.Zero) Native.BCryptDestroySecret(secret);
                    Native.BCryptDestroyKey(other);
                }
            }

            public void Dispose()
            {
                Native.BCryptDestroyKey(_pair);
                Native.BCryptCloseAlgorithmProvider(_provider, 0);
            }
        }

        /// <summary>AES-256-GCM for one direction. Each message has the next number as its nonce.</summary>
        sealed class Aes : IDisposable
        {
            public const int TagSize = 16;
            static readonly IntPtr Provider = Open();
            IntPtr _key;
            readonly byte[] _nonce = new byte[12];
            ulong _count;

            static IntPtr Open()
            {
                IntPtr p;
                Native.Check(Native.BCryptOpenAlgorithmProvider(out p, "AES", null, 0));
                var mode = Encoding.Unicode.GetBytes("ChainingModeGCM\0");
                Native.Check(Native.BCryptSetProperty(p, "ChainingMode", mode, mode.Length, 0));
                return p;
            }

            public Aes(byte[] key)
            {
                Native.Check(Native.BCryptGenerateSymmetricKey(Provider, out _key, IntPtr.Zero, 0, key, key.Length, 0));
            }

            /// <summary>Encrypts in place and puts the tag behind.</summary>
            public void Encrypt(byte[] b, int start, int length, byte[] also) { Native.Check(Run(true, b, start, length, also)); }

            /// <summary>Decrypts in place. False when anything isn't as it was sent.</summary>
            public bool Decrypt(byte[] b, int start, int length, byte[] also) { return Run(false, b, start, length, also) == 0; }

            int Run(bool encrypt, byte[] b, int start, int length, byte[] also)
            {
                for (int i = 0; i < 8; i++) _nonce[4 + i] = (byte)(_count >> (56 - 8 * i));
                _count++;
                GCHandle data = GCHandle.Alloc(b, GCHandleType.Pinned), nonce = GCHandle.Alloc(_nonce, GCHandleType.Pinned),
                         more = GCHandle.Alloc(also, GCHandleType.Pinned);
                try
                {
                    IntPtr at = data.AddrOfPinnedObject() + start;
                    var info = new Native.AuthInfo
                    {
                        Size = Marshal.SizeOf<Native.AuthInfo>(), Version = 1,
                        Nonce = nonce.AddrOfPinnedObject(), NonceSize = _nonce.Length,
                        Also = also == null ? IntPtr.Zero : more.AddrOfPinnedObject(), AlsoSize = also == null ? 0 : also.Length,
                        Tag = at + length, TagSize = TagSize
                    };
                    int done;
                    return encrypt ? Native.BCryptEncrypt(_key, at, length, ref info, IntPtr.Zero, 0, at, length, out done, 0)
                                   : Native.BCryptDecrypt(_key, at, length, ref info, IntPtr.Zero, 0, at, length, out done, 0);
                }
                finally { data.Free(); nonce.Free(); more.Free(); }
            }

            public void Dispose()
            {
                if (_key != IntPtr.Zero) Native.BCryptDestroyKey(_key);
                _key = IntPtr.Zero;
            }
        }

        static class Native
        {
            [StructLayout(LayoutKind.Sequential)]
            public struct AuthInfo   // BCRYPT_AUTHENTICATED_CIPHER_MODE_INFO
            {
                public int Size, Version;
                public IntPtr Nonce; public int NonceSize;
                public IntPtr Also; public int AlsoSize;
                public IntPtr Tag; public int TagSize;
                public IntPtr MacContext; public int MacContextSize;
                public int AlsoTotal;
                public long DataTotal;
                public int Flags;
            }

            public static void Check(int status)
            {
                if (status != 0) throw new CryptographicException("Windows couldn't encrypt: 0x" + status.ToString("x8"));
            }

            const string Dll = "bcrypt.dll";
            [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern int BCryptOpenAlgorithmProvider(out IntPtr provider, string id, string implementation, int flags);
            [DllImport(Dll)] public static extern int BCryptCloseAlgorithmProvider(IntPtr provider, int flags);
            [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern int BCryptSetProperty(IntPtr o, string name, byte[] value, int size, int flags);
            [DllImport(Dll)] public static extern int BCryptGenerateKeyPair(IntPtr provider, out IntPtr key, int bits, int flags);
            [DllImport(Dll)] public static extern int BCryptFinalizeKeyPair(IntPtr key, int flags);
            [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern int BCryptExportKey(IntPtr key, IntPtr with, string kind, [Out] byte[] blob, int size, out int written, int flags);
            [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern int BCryptImportKeyPair(IntPtr provider, IntPtr with, string kind, out IntPtr key, byte[] blob, int size, int flags);
            [DllImport(Dll)] public static extern int BCryptSecretAgreement(IntPtr mine, IntPtr theirs, out IntPtr secret, int flags);
            [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern int BCryptDeriveKey(IntPtr secret, string how, IntPtr parameters, [Out] byte[] key, int size, out int written, int flags);
            [DllImport(Dll)] public static extern int BCryptDestroySecret(IntPtr secret);
            [DllImport(Dll)] public static extern int BCryptGenerateSymmetricKey(IntPtr provider, out IntPtr key, IntPtr memory, int memorySize, byte[] secret, int size, int flags);
            [DllImport(Dll)] public static extern int BCryptEncrypt(IntPtr key, IntPtr input, int size, ref AuthInfo info, IntPtr iv, int ivSize, IntPtr output, int outputSize, out int written, int flags);
            [DllImport(Dll)] public static extern int BCryptDecrypt(IntPtr key, IntPtr input, int size, ref AuthInfo info, IntPtr iv, int ivSize, IntPtr output, int outputSize, out int written, int flags);
            [DllImport(Dll)] public static extern int BCryptDestroyKey(IntPtr key);
        }
    }
}
