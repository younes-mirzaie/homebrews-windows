using System;
using System.IO;
using System.IO.IsolatedStorage;

namespace MetroTelegram.Services
{
    /// <summary>
    /// Writes unhandled exceptions to isolated storage (crash.txt) so a startup crash can be read
    /// on the next launch or pulled from the phone.
    /// </summary>
    public static class CrashLog
    {
        private const string FileName = "crash.txt";

        /// <summary>
        /// An expected failure (no connection, Telegram slow to answer) that the app already handled:
        /// kept in notes.txt for debugging, never shown as a crash.
        /// </summary>
        public static void Note(string where, Exception ex)
        {
            try
            {
                using (var store = IsolatedStorageFile.GetUserStoreForApplication())
                {
                    if (store.FileExists("notes.txt"))
                        using (var s = store.OpenFile("notes.txt", FileMode.Open, FileAccess.Read))
                            if (s.Length > 64 * 1024) { s.Dispose(); store.DeleteFile("notes.txt"); }
                    using (var stream = store.OpenFile("notes.txt", FileMode.Append, FileAccess.Write))
                    using (var writer = new StreamWriter(stream))
                        writer.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + where + ": " + (ex == null ? "" : ex.GetType().Name + ": " + ex.Message));
                }
            }
            catch { }
        }

        // connection trouble isn't a crash, even when an older version logged it as one
        static bool Expected(string block)
        {
            return block.Contains("TimeoutException") || block.Contains("SocketException") || block.Contains("IOException")
                || block.StartsWith("reconnect") || block.StartsWith("folders") || block.StartsWith("secret chats")
                || block.StartsWith("contacts");
        }

        public static void Write(string where, Exception ex)
        {
            try
            {
                using (var store = IsolatedStorageFile.GetUserStoreForApplication())
                using (var stream = store.OpenFile(FileName, FileMode.Append, FileAccess.Write))
                using (var writer = new StreamWriter(stream))
                {
                    writer.WriteLine("=== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + where);
                    writer.WriteLine(ex == null ? "(no exception)" : ex.ToString());
                    writer.WriteLine();
                }
            }
            catch
            {
                // Never let logging crash the app.
            }
        }

        /// <summary>
        /// Startup breadcrumb (boot.txt): shows how far the app got before closing.
        /// Temporary while the close-on-launch crash on the Lumia 820 is diagnosed.
        /// </summary>
        public static void Mark(string step)
        {
            try
            {
                using (var store = IsolatedStorageFile.GetUserStoreForApplication())
                using (var stream = store.OpenFile("boot.txt", FileMode.Append, FileAccess.Write))
                using (var writer = new StreamWriter(stream))
                {
                    writer.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + " " + step);
                }
            }
            catch
            {
            }
        }

        /// <summary>Returns the saved crash text and deletes it, or null if there is none.</summary>
        public static string TakeLast()
        {
            try
            {
                using (var store = IsolatedStorageFile.GetUserStoreForApplication())
                {
                    if (!store.FileExists(FileName)) return null;
                    string text;
                    using (var stream = store.OpenFile(FileName, FileMode.Open, FileAccess.Read))
                    using (var reader = new StreamReader(stream))
                    {
                        text = reader.ReadToEnd();
                    }
                    store.MoveFile(FileName, "crash-shown.txt.tmp");
                    if (store.FileExists("crash-shown.txt")) store.DeleteFile("crash-shown.txt");
                    store.MoveFile("crash-shown.txt.tmp", "crash-shown.txt");
                    // keep only real problems: each entry starts with "=== date time where"
                    var kept = new System.Text.StringBuilder();
                    foreach (var block in text.Split(new[] { "=== " }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string body = block.Length > 20 ? block.Substring(20) : block;   // after "yyyy-MM-dd HH:mm:ss "
                        if (!Expected(body)) kept.Append("=== ").Append(block);
                    }
                    return kept.Length > 0 ? kept.ToString() : null;
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
