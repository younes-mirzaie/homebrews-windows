// Windows Phone 8.1 (WinRT) apps have no System.IO.File or Directory; files go through
// Windows.Storage. These small stand-ins give the shared code the few calls it makes, on top of
// StorageFile, waiting for each call to finish (the files are small: cache entries, logs).
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Storage;

namespace System.IO
{
    internal static class File
    {
        static T Wait<T>(IAsyncOperation<T> op) { return op.AsTask().GetAwaiter().GetResult(); }
        static void Wait(IAsyncAction op) { op.AsTask().GetAwaiter().GetResult(); }

        static StorageFile Find(string path)
        {
            try { return Wait(StorageFile.GetFileFromPathAsync(path)); }
            catch (FileNotFoundException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
        }

        static StorageFile Create(string path, bool replace)
        {
            var folder = Wait(StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(path)));
            return Wait(folder.CreateFileAsync(Path.GetFileName(path), replace ? CreationCollisionOption.ReplaceExisting : CreationCollisionOption.OpenIfExists));
        }

        public static bool Exists(string path) { return Find(path) != null; }

        public static byte[] ReadAllBytes(string path)
        {
            var f = Find(path);
            if (f == null) throw new FileNotFoundException(path);
            var buffer = Wait(FileIO.ReadBufferAsync(f));
            return System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(buffer);
        }

        public static void WriteAllBytes(string path, byte[] bytes)
        {
            Wait(FileIO.WriteBytesAsync(Create(path, true), bytes ?? new byte[0]));
        }

        public static string ReadAllText(string path)
        {
            var f = Find(path);
            if (f == null) throw new FileNotFoundException(path);
            return Wait(FileIO.ReadTextAsync(f));
        }

        public static string[] ReadAllLines(string path)
        {
            return ReadAllText(path).Replace("\r\n", "\n").Split('\n');
        }

        public static void AppendAllText(string path, string text)
        {
            Wait(FileIO.AppendTextAsync(Create(path, false), text ?? ""));
        }

        public static void Delete(string path)
        {
            var f = Find(path);
            if (f != null) Wait(f.DeleteAsync());
        }

        internal static ulong SizeOf(StorageFile f) { return Wait(f.GetBasicPropertiesAsync()).Size; }
        internal static DateTimeOffset ModifiedOf(StorageFile f) { return Wait(f.GetBasicPropertiesAsync()).DateModified; }
        internal static StorageFile FindFile(string path) { return Find(path); }
    }

    internal static class Directory
    {
        public static void CreateDirectory(string path)
        {
            var parent = StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(path)).AsTask().GetAwaiter().GetResult();
            parent.CreateFolderAsync(Path.GetFileName(path), CreationCollisionOption.OpenIfExists).AsTask().GetAwaiter().GetResult();
        }
    }

    internal sealed class FileInfo
    {
        readonly StorageFile _file;
        readonly string _path;
        public FileInfo(string path) { _path = path; _file = File.FindFile(path); }
        internal FileInfo(StorageFile file) { _file = file; _path = file.Path; }
        public long Length { get { return _file == null ? 0 : (long)File.SizeOf(_file); } }
        public DateTime LastWriteTimeUtc { get { return _file == null ? DateTime.MinValue : File.ModifiedOf(_file).UtcDateTime; } }
        public void Delete() { if (_file != null) _file.DeleteAsync().AsTask().GetAwaiter().GetResult(); }
    }

    internal sealed class DirectoryInfo
    {
        readonly string _path;
        public DirectoryInfo(string path) { _path = path; }
        public FileInfo[] GetFiles()
        {
            var folder = StorageFolder.GetFolderFromPathAsync(_path).AsTask().GetAwaiter().GetResult();
            return folder.GetFilesAsync().AsTask().GetAwaiter().GetResult().Select(f => new FileInfo(f)).ToArray();
        }
    }
}

namespace RetroTel
{
    /// <summary>StorageFolder.TryGetItemAsync is Windows 10 only: the same for 8.1 (null when missing).</summary>
    public static class StorageFolderShim
    {
        public static async System.Threading.Tasks.Task<Windows.Storage.IStorageItem> TryGetItemAsync(this Windows.Storage.StorageFolder folder, string name)
        {
            try { return await System.WindowsRuntimeSystemExtensions.AsTask(folder.GetItemAsync(name)); }
            catch (System.IO.FileNotFoundException) { return null; }
        }
    }
}
