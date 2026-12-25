// File pickers for both fronts. Windows 10 waits for the picker; Windows Phone 8.1 closes the app's
// view, shows the picker and comes back through App.OnActivated, which hands the files to Continue.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.ApplicationModel.Activation;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace RetroTel
{
    public static class Pickers
    {
        public static async Task<StorageFile> PickFileAsync(FileOpenPicker picker)
        {
#if WINDOWS_PHONE_APP
            var files = await PickFilesAsync(picker, false);
            return files.Count > 0 ? files[0] : null;
#else
            return await picker.PickSingleFileAsync();
#endif
        }

        public static async Task<IReadOnlyList<StorageFile>> PickFilesAsync(FileOpenPicker picker)
        {
#if WINDOWS_PHONE_APP
            return await PickFilesAsync(picker, true);
#else
            return await picker.PickMultipleFilesAsync();
#endif
        }

        public static async Task<StorageFile> SaveFileAsync(FileSavePicker picker)
        {
#if WINDOWS_PHONE_APP
            _save = new TaskCompletionSource<StorageFile>();
            picker.PickSaveFileAndContinue();
            return await _save.Task;
#else
            return await picker.PickSaveFileAsync();
#endif
        }

#if WINDOWS_PHONE_APP
        static TaskCompletionSource<IReadOnlyList<StorageFile>> _open;
        static TaskCompletionSource<StorageFile> _save;

        static Task<IReadOnlyList<StorageFile>> PickFilesAsync(FileOpenPicker picker, bool many)
        {
            _open = new TaskCompletionSource<IReadOnlyList<StorageFile>>();
            if (many) picker.PickMultipleFilesAndContinue(); else picker.PickSingleFileAndContinue();
            return _open.Task;
        }

        /// <summary>From App.OnActivated: the files the person picked (none when they went back).</summary>
        public static void Continue(IActivatedEventArgs args)
        {
            var open = args as FileOpenPickerContinuationEventArgs;
            if (open != null && _open != null)
            {
                var t = _open; _open = null;
                t.TrySetResult(open.Files ?? (IReadOnlyList<StorageFile>)new List<StorageFile>());
            }
            var save = args as FileSavePickerContinuationEventArgs;
            if (save != null && _save != null)
            {
                var t = _save; _save = null;
                t.TrySetResult(save.File);
            }
        }
#endif
    }
}
