// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System;
using System.Threading.Tasks;
using Windows.UI.Xaml.Controls;

namespace RawPhotos
{
    /// <summary>The questions around deleting.</summary>
    static class DeletePhotos
    {
        public static async Task<bool> AskAsync(int count)
        {
            var d = new ContentDialog
            {
                Title = count == 1 ? "Delete this raw photo?" : "Delete " + count + " raw photos?",
                Content = count == 1
                    ? "This can't be undone. A JPEG the camera saved with it stays, and so do copies on your computer."
                    : "This can't be undone. JPEGs the camera saved with them stay, and so do copies on your computer.",
                PrimaryButtonText = "Delete",
                SecondaryButtonText = "Cancel"
            };
            return await d.ShowAsync() == ContentDialogResult.Primary;
        }

        public static async Task FailedAsync(int count)
        {
            await new ContentDialog
            {
                Title = count == 1 ? "The photo wasn't deleted" : count + " photos weren't deleted",
                Content = "Another app may be using it. Try again in a moment.",
                PrimaryButtonText = "Close"
            }.ShowAsync();
        }
    }
}
