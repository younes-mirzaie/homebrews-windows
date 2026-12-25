// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
//
// The phone's raw photos: finding them, their thumbnails (made once, then kept in the app's cache)
// and full pictures.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using RawPhotos.Core;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Search;
using Windows.Storage.Streams;

namespace RawPhotos
{
    public sealed class PhotoLibrary : IPhotoLibrary
    {
        const int ThumbSide = 480;   // a third of the 950's screen width
        const int FullSide = 2560;   // the 950's screen height
        readonly object _lock = new object();
        readonly SemaphoreSlim _one = new SemaphoreSlim(1);   // developing takes memory and both cores
        readonly SemaphoreSlim _listing = new SemaphoreSlim(1);
        List<PhotoInfo> _photos = new List<PhotoInfo>();
        Dictionary<string, StorageFile> _files = new Dictionary<string, StorageFile>();
        StorageFileQueryResult _query;

        /// <summary>Which raws are copied and may go after a while.</summary>
        public Clearing Clearing { get; private set; }

        public PhotoLibrary()
        {
            string file = Path.Combine(ApplicationData.Current.LocalFolder.Path, "clearing.txt");
            string state = null;
            try { if (File.Exists(file)) state = File.ReadAllText(file); }
            catch (IOException) { }   // then clearing is off
            Clearing = new Clearing(state);
            Clearing.Changed += () => { lock (Clearing) File.WriteAllText(file, Clearing.State); };
        }

        /// <summary>Raised, on any thread, when photos were added or taken away.</summary>
        public event Action Changed;

        /// <summary>Every raw in the Pictures library (phone and SD card), newest first.</summary>
        public async Task<List<PhotoInfo>> RefreshAsync()
        {
            await _listing.WaitAsync();
            try
            {
                if (_query == null)
                {
                    var options = new QueryOptions(CommonFileQuery.DefaultQuery, RawFile.Extensions)
                    {
                        FolderDepth = FolderDepth.Deep,
                        IndexerOption = IndexerOption.UseIndexerWhenAvailable
                    };
                    options.SetPropertyPrefetch(PropertyPrefetchOptions.BasicProperties, new string[0]);
                    _query = KnownFolders.PicturesLibrary.CreateFileQueryWithOptions(options);
                    _query.ContentsChanged += (s, a) => Changed?.Invoke();
                }
                var photos = new List<PhotoInfo>();
                var files = new Dictionary<string, StorageFile>();
                foreach (var f in await _query.GetFilesAsync())
                {
                    BasicProperties p;
                    try { p = await f.GetBasicPropertiesAsync(); }
                    catch (Exception) { continue; }   // deleted meanwhile
                    var date = f.DateCreated < p.DateModified ? f.DateCreated : p.DateModified;
                    string id = PhotoInfo.MakeId(f.Path, (long)p.Size, p.DateModified);
                    if (files.ContainsKey(id)) continue;
                    files[id] = f;
                    photos.Add(new PhotoInfo { Id = id, Name = f.Name, Size = (long)p.Size, Date = date });
                }
                photos = photos.OrderByDescending(p => p.Date).ThenByDescending(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
                PhotoInfo.MakeNamesUnique(photos);
                lock (_lock) { _photos = photos; _files = files; }
                return photos;
            }
            finally { _listing.Release(); }
        }

        StorageFile FileOf(string id)
        {
            lock (_lock) { StorageFile f; return _files.TryGetValue(id, out f) ? f : null; }
        }

        /// <summary>Deletes a raw from the phone for good. False when it is still there.</summary>
        public async Task<bool> DeleteAsync(string id)
        {
            var file = FileOf(id);
            if (file == null) return true;
            try { await file.DeleteAsync(); }
            catch (FileNotFoundException) { }   // already gone
            catch (Exception e)
            {
                System.Diagnostics.Debug.WriteLine(file.Name + ": " + e);
                return false;
            }
            lock (_lock)
            {
                _photos = _photos.Where(p => p.Id != id).ToList();
                _files = _files.Where(p => p.Key != id).ToDictionary(p => p.Key, p => p.Value);
            }
            return true;
        }

        /// <summary>Deletes the raws whose time is up. One that is in use stays until the next time.</summary>
        public async Task ClearAsync()
        {
            var due = Clearing.Due(Clearing.Days);
            if (due.Count == 0) return;
            await RefreshAsync();   // a raw that changed since has another id and stays
            var gone = new List<string>();
            foreach (var id in due) if (await DeleteAsync(id)) gone.Add(id);
            Clearing.Forget(gone);
        }

        // ---- for the web server, on its own threads; it can't delete ----

        public IList<PhotoInfo> List() { return RefreshAsync().GetAwaiter().GetResult(); }

        public PhotoInfo Find(string id) { lock (_lock) return _photos.FirstOrDefault(p => p.Id == id); }

        public Stream Open(string id)
        {
            var f = FileOf(id);
            if (f == null) return null;
            try { return f.OpenStreamForReadAsync().GetAwaiter().GetResult(); }
            catch (Exception) { return null; }   // deleted meanwhile
        }

        public byte[] Thumbnail(string id)
        {
            try
            {
                var f = ThumbnailAsync(id, CancellationToken.None).GetAwaiter().GetResult();
                return f == null ? null : FileIO.ReadBufferAsync(f).AsTask().GetAwaiter().GetResult().ToArray();
            }
            catch (Exception) { return null; }
        }

        // ---- pictures ----

        /// <summary>The thumbnail's JPEG in the cache, or null when the raw can't be shown.</summary>
        public async Task<StorageFile> ThumbnailAsync(string id, CancellationToken stop)
        {
            var folder = await ApplicationData.Current.LocalCacheFolder.CreateFolderAsync("thumbnails", CreationCollisionOption.OpenIfExists);
            var have = await folder.TryGetItemAsync(id + ".jpg") as StorageFile;
            if (have != null) return have;
            await _one.WaitAsync(stop);
            try
            {
                have = await folder.TryGetItemAsync(id + ".jpg") as StorageFile;
                if (have != null) return have;
                var picture = await Task.Run(() => LoadAsync(id, ThumbSide));
                if (picture == null) return null;
                // written under another name first, so a half-written one is never used
                var part = await folder.CreateFileAsync(id + ".part", CreationCollisionOption.ReplaceExisting);
                using (var s = await part.OpenAsync(FileAccessMode.ReadWrite))
                {
                    var e = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, s);
                    e.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)picture.Width, (uint)picture.Height, 96, 96, picture.Bgra);
                    double scale = Math.Min(1, (double)ThumbSide / Math.Max(picture.Width, picture.Height));
                    e.BitmapTransform.ScaledWidth = (uint)Math.Max(1, picture.Width * scale);
                    e.BitmapTransform.ScaledHeight = (uint)Math.Max(1, picture.Height * scale);
                    e.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Fant;
                    await e.FlushAsync();
                }
                await part.RenameAsync(id + ".jpg", NameCollisionOption.ReplaceExisting);
                return part;
            }
            finally { _one.Release(); }
        }

        /// <summary>The picture for the whole screen, or null when the raw can't be shown.</summary>
        public async Task<Picture> FullAsync(string id, CancellationToken stop)
        {
            await _one.WaitAsync(stop);
            try { return await Task.Run(() => LoadAsync(id, FullSide)); }
            finally { _one.Release(); }
        }

        async Task<Picture> LoadAsync(string id, int side)
        {
            var file = FileOf(id);
            if (file == null) return null;
            try
            {
                using (var s = await file.OpenStreamForReadAsync())
                {
                    var raw = new RawFile(s);
                    var jpeg = raw.Preview(side);
                    // the camera's own preview when it is big enough, else the sensor data
                    if (jpeg != null && Math.Max(jpeg.Width, jpeg.Height) < side * 0.6 && raw.CanDevelop) jpeg = null;
                    if (jpeg != null) return (await DecodeAsync(jpeg.Data, side)).Upright(raw.Orientation);
                    var plain = raw.PlainPreview(side * 6 / 10);
                    if (plain != null) return plain.Upright(raw.Orientation);
                    if (raw.CanDevelop) return raw.Develop(side).Upright(raw.Orientation);
                }
            }
            catch (Exception e) { System.Diagnostics.Debug.WriteLine(file.Name + ": " + e); }
            try
            {
                // a raw format only Windows knows
                using (var t = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, (uint)side))
                    if (t != null && t.Type == ThumbnailType.Image) return await DecodeAsync(t, side);
            }
            catch (Exception e) { System.Diagnostics.Debug.WriteLine(file.Name + ": " + e); }
            return null;
        }

        static async Task<Picture> DecodeAsync(byte[] jpeg, int side)
        {
            using (var m = new InMemoryRandomAccessStream())
            {
                await m.WriteAsync(jpeg.AsBuffer());
                m.Seek(0);
                return await DecodeAsync(m, side);
            }
        }

        static async Task<Picture> DecodeAsync(IRandomAccessStream s, int side)
        {
            var d = await BitmapDecoder.CreateAsync(s);
            double scale = Math.Min(1, (double)side / Math.Max(d.PixelWidth, d.PixelHeight));
            var t = new BitmapTransform
            {
                ScaledWidth = (uint)Math.Max(1, d.PixelWidth * scale),
                ScaledHeight = (uint)Math.Max(1, d.PixelHeight * scale),
                InterpolationMode = BitmapInterpolationMode.Fant
            };
            // the raw's own orientation is applied by the caller
            var px = await d.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, t,
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb);
            var b = px.DetachPixelData();
            for (int i = 3; i < b.Length; i += 4) b[i] = 255;
            return new Picture { Width = (int)t.ScaledWidth, Height = (int)t.ScaledHeight, Bgra = b };
        }

        /// <summary>Drops cached thumbnails of photos that are gone.</summary>
        public async Task CleanCacheAsync()
        {
            var folder = await ApplicationData.Current.LocalCacheFolder.CreateFolderAsync("thumbnails", CreationCollisionOption.OpenIfExists);
            foreach (var f in await folder.GetFilesAsync())
                if (f.FileType == ".jpg" && FileOf(f.DisplayName) == null) await f.DeleteAsync();
        }
    }
}
