using System;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Concentus.Enums;
using Concentus.Oggfile;
using Concentus.Structs;
using Windows.Media.Capture;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace RetroTel
{
    /// <summary>
    /// Telegram voice messages are Opus in an OGG file. Windows 10 Mobile can't play those, so they're
    /// decoded here (Concentus, a C# port of libopus) to WAV, and recordings are encoded the same way.
    /// </summary>
    public static class Voice
    {
        const int PlayRate = 24000;   // enough for speech, and cheaper to decode on a phone
        const int RecordRate = 16000;

#if WINDOWS_PHONE_APP
        // Windows Phone 8.1 has no MediaPlayer for apps; a MediaElement in a hidden popup plays instead
        static Windows.UI.Xaml.Controls.MediaElement _player;
#else
        static MediaPlayer _player;
#endif
        static long _playingId;

        public static long PlayingId { get { return _playingId; } }

        public static async Task PlayAsync(long id, byte[] ogg)
        {
            Stop();
            byte[] wav = await Task.Run(() => OggToWav(ogg));
            var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(wav.AsBuffer());
            stream.Seek(0);
#if WINDOWS_PHONE_APP
            if (_player == null)
            {
                _player = new Windows.UI.Xaml.Controls.MediaElement { AutoPlay = true, AudioCategory = Windows.UI.Xaml.Media.AudioCategory.Communications, Width = 0, Height = 0 };
                _player.MediaEnded += (s, e) => _playingId = 0;
                new Windows.UI.Xaml.Controls.Primitives.Popup { Child = _player, IsOpen = true };
            }
            _playingId = id;
            _player.SetSource(stream, "audio/wav");
#else
            if (_player == null)
            {
                _player = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Speech };
                _player.MediaEnded += (s, e) => _playingId = 0;
            }
            _player.Source = MediaSource.CreateFromStream(stream, "audio/wav");
            _playingId = id;
            _player.Play();
#endif
        }

        public static void Stop()
        {
            _playingId = 0;
#if WINDOWS_PHONE_APP
            if (_player != null) { _player.Stop(); _player.Source = null; }
#else
            if (_player != null) { _player.Pause(); _player.Source = null; }
#endif
        }

        public static byte[] OggToWav(byte[] ogg)
        {
            var reader = new OpusOggReadStream(OpusDecoder.Create(PlayRate, 1), new MemoryStream(ogg));
            var pcm = new MemoryStream();
            var w = new BinaryWriter(pcm);
            while (reader.HasNextPacket)
            {
                short[] packet = reader.DecodeNextPacket();
                if (packet == null) continue;
                foreach (short s in packet) w.Write(s);
            }
            return Wav(pcm.ToArray(), PlayRate);
        }

        static byte[] Wav(byte[] pcm, int rate)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' }); w.Write(36 + pcm.Length);
            w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' }); w.Write(pcm.Length);
            w.Write(pcm);
            return ms.ToArray();
        }

        // ---------------- recording ----------------

        static MediaCapture _capture;
        static InMemoryRandomAccessStream _recording;
        static DateTime _started;

        public static bool IsRecording { get { return _capture != null; } }

        /// <summary>Starts recording from the microphone. Throws UnauthorizedAccessException when the microphone is off for this app.</summary>
        public static async Task StartRecordingAsync()
        {
            Cancel();
            var capture = new MediaCapture();
            await capture.InitializeAsync(new MediaCaptureInitializationSettings { StreamingCaptureMode = StreamingCaptureMode.Audio });
            var profile = MediaEncodingProfile.CreateWav(AudioEncodingQuality.Low);
            profile.Audio = AudioEncodingProperties.CreatePcm(RecordRate, 1, 16);
            _recording = new InMemoryRandomAccessStream();
            await capture.StartRecordToStreamAsync(profile, _recording);
            _capture = capture;
            _started = DateTime.UtcNow;
        }

        public static TimeSpan Elapsed { get { return _capture == null ? TimeSpan.Zero : DateTime.UtcNow - _started; } }

        /// <summary>Stops recording and returns the voice message as OGG Opus, with its length in seconds.</summary>
        public static async Task<Tuple<byte[], int>> StopRecordingAsync()
        {
            var capture = _capture;
            var stream = _recording;
            _capture = null;
            _recording = null;
            if (capture == null) return null;
            await capture.StopRecordAsync();
            capture.Dispose();
            var bytes = new byte[stream.Size];
            stream.Seek(0);
            await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
            stream.Dispose();
            return await Task.Run(() =>
            {
                int rate;
                short[] samples = WavSamples(bytes, out rate);
                int seconds = Math.Max(1, (int)Math.Round(samples.Length / (double)rate));
                return Tuple.Create(Encode(samples, rate), seconds);
            });
        }

        public static void Cancel()
        {
            var capture = _capture;
            _capture = null;
            if (capture != null)
            {
                try { var u = capture.StopRecordAsync(); } catch { }
                capture.Dispose();
            }
            if (_recording != null) { _recording.Dispose(); _recording = null; }
        }

        public static byte[] Encode(short[] samples, int rate)
        {
            var encoder = OpusEncoder.Create(48000, 1, OpusApplication.OPUS_APPLICATION_VOIP);
            encoder.Bitrate = 32000;
            var ms = new MemoryStream();
            var writer = new OpusOggWriteStream(encoder, ms, new OpusTags(), rate);
            writer.WriteSamples(samples, 0, samples.Length);
            writer.Finish();
            return ms.ToArray();
        }

        /// <summary>The 16-bit mono samples of a WAV file (the data chunk runs to the end if its size wasn't written).</summary>
        public static short[] WavSamples(byte[] wav, out int rate)
        {
            rate = RecordRate;
            int pos = 12, start = -1, length = 0;
            while (pos + 8 <= wav.Length)
            {
                string id = System.Text.Encoding.UTF8.GetString(wav, pos, 4);
                int size = BitConverter.ToInt32(wav, pos + 4);
                if (id == "fmt ") rate = BitConverter.ToInt32(wav, pos + 12);
                if (id == "data")
                {
                    start = pos + 8;
                    length = size <= 0 || start + size > wav.Length ? wav.Length - start : size;
                    break;
                }
                pos += 8 + size + (size & 1);
            }
            if (start < 0) return new short[0];
            var samples = new short[length / 2];
            System.Buffer.BlockCopy(wav, start, samples, 0, samples.Length * 2);
            return samples;
        }
    }
}
