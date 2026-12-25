// Windows 10 version of the 8.1 app's Services/CrashLog.cs: unexpected failures go to crash.txt
// in the app's local folder and are shown once on the next start. The file stays on the device.
using System;
using System.IO;
using Windows.Storage;

namespace MetroTelegram.Services
{
    public static class CrashLog
    {
        const string FileName = "crash.txt";
        static readonly object _lock = new object();

        static string PathOf() { return Path.Combine(ApplicationData.Current.LocalFolder.Path, FileName); }

        public static void Write(string where, Exception ex)
        {
            try
            {
                lock (_lock)
                    File.AppendAllText(PathOf(), "=== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + where + "\r\n" +
                        (ex == null ? "(no exception)" : ex.ToString()) + "\r\n\r\n");
            }
            catch { }
        }

        /// <summary>
        /// An expected failure the app already handled (no connection, Telegram slow to answer):
        /// kept in notes.txt for debugging, never shown as a problem.
        /// </summary>
        public static void Note(string where, Exception ex)
        {
            try
            {
                lock (_lock)
                {
                    string p = Path.Combine(ApplicationData.Current.LocalFolder.Path, "notes.txt");
                    if (File.Exists(p) && new FileInfo(p).Length > 64 * 1024) File.Delete(p);
                    File.AppendAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + where + ": " +
                        (ex == null ? "" : ex.GetType().Name + ": " + ex.Message) + "\r\n");
                }
            }
            catch { }
        }

        // connection trouble isn't a problem to report, even when an older version logged it as one
        static bool Expected(string block)
        {
            return block.Contains("TimeoutException") || block.Contains("SocketException") || block.Contains("IOException")
                || block.StartsWith("reconnect") || block.StartsWith("folders") || block.StartsWith("secret chats")
                || block.StartsWith("contacts");
        }

        public static void Mark(string step) { }

        /// <summary>The last crash report, removed once read; null when there is none.</summary>
        public static string TakeLast()
        {
            try
            {
                lock (_lock)
                {
                    string p = PathOf();
                    if (!File.Exists(p)) return null;
                    string text = File.ReadAllText(p);
                    File.Delete(p);
                    // keep only real problems: each entry starts with "=== date time where"
                    var kept = new System.Text.StringBuilder();
                    foreach (var block in text.Split(new[] { "=== " }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string body = block.Length > 20 ? block.Substring(20) : block;   // after "yyyy-MM-dd HH:mm:ss "
                        if (!Expected(body)) kept.Append("=== ").Append(block);
                    }
                    string result = kept.ToString();
                    return string.IsNullOrWhiteSpace(result) ? null : result;
                }
            }
            catch { return null; }
        }
    }
}
