using System;
using System.Collections.Generic;
using System.Linq;

namespace MetroTelegram.TL
{
    /// <summary>
    /// What RetroTel keeps on the phone so things show at once, like Telegram's apps do:
    /// downloaded pictures, and the last chat list and chat histories as Telegram sent them.
    /// The app plugs in where the files live; without it nothing is kept.
    /// </summary>
    public static class LocalCache
    {
        public static Func<string, byte[]> Read;
        public static Action<string, byte[]> Write;

        // pictures in memory too, capped so a long session doesn't fill the phone's memory
        static readonly Dictionary<string, byte[]> _memory = new Dictionary<string, byte[]>();
        static readonly Queue<string> _order = new Queue<string>();
        static long _memoryBytes;
        const long MemoryLimit = 24L * 1024 * 1024;

        public static byte[] LoadMedia(string key)
        {
            lock (_memory)
            {
                byte[] hit;
                if (_memory.TryGetValue(key, out hit)) return hit;
            }
            byte[] disk = null;
            try { if (Read != null) disk = Read("m_" + key); } catch { }
            if (disk != null) Remember(key, disk);
            return disk;
        }

        public static void SaveMedia(string key, byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return;
            Remember(key, bytes);
            try { if (Write != null) Write("m_" + key, bytes); } catch { }
        }

        static void Remember(string key, byte[] bytes)
        {
            lock (_memory)
            {
                if (_memory.ContainsKey(key)) return;
                _memory[key] = bytes;
                _order.Enqueue(key);
                _memoryBytes += bytes.Length;
                while (_memoryBytes > MemoryLimit && _order.Count > 1)
                {
                    var old = _order.Dequeue();
                    byte[] b;
                    if (_memory.TryGetValue(old, out b)) { _memoryBytes -= b.Length; _memory.Remove(old); }
                }
            }
        }

        /// <summary>A saved Telegram answer (chat list, history) for this account, or null.</summary>
        public static TlObject LoadAnswer(string key)
        {
            try
            {
                var bytes = Read != null ? Read("t_" + TgApi.SelfId + "_" + key) : null;
                return bytes != null ? Tl.DeserializeObject(bytes) : null;
            }
            catch { return null; }
        }

        public static void SaveAnswer(string key, TlObject answer)
        {
            if (answer == null || Write == null || TgApi.SelfId == 0) return;
            try { Write("t_" + TgApi.SelfId + "_" + key, Tl.Serialize(answer)); } catch { }
        }
    }
}
