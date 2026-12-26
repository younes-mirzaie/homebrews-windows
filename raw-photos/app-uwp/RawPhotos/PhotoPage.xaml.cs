// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using RawPhotos.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace RawPhotos
{
    /// <summary>One raw on the whole screen; swipe goes to the next.</summary>
    public sealed partial class PhotoPage : Page
    {
        sealed class Shown
        {
            public string Id;
            public CancellationTokenSource Stop = new CancellationTokenSource();
        }

        ObservableCollection<PhotoInfo> _all;
        bool _deleting;

        public PhotoPage() { InitializeComponent(); }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            string id = (string)e.Parameter;
            var all = App.Photos.Latest;
            if (!all.Exists(p => p.Id == id)) all = await App.Photos.RefreshAsync();
            if (all.Count == 0) { Frame.GoBack(); return; }
            _all = new ObservableCollection<PhotoInfo>(all);
            Flip.ItemsSource = _all;
            Flip.SelectedIndex = Math.Max(0, all.FindIndex(p => p.Id == id));
        }

        void Flip_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var p = Flip.SelectedItem as PhotoInfo;
            if (p == null) return;
            NameText.Text = p.Name;
            AboutText.Text = p.Date.ToLocalTime().ToString("g") + "  " + (p.Size / 1e6).ToString("0.0") + " MB";
        }

        async void Delete_Click(object sender, RoutedEventArgs e)
        {
            var p = Flip.SelectedItem as PhotoInfo;
            if (p == null || _deleting) return;
            _deleting = true;
            try
            {
                if (!await DeletePhotos.AskAsync(1)) return;
                if (!await App.Photos.DeleteAsync(p.Id)) { await DeletePhotos.FailedAsync(1); return; }
                int at = _all.IndexOf(p);
                if (_all.Count == 1) { Frame.GoBack(); return; }
                // on to the next photo, or the one before when it was the last
                Flip.SelectedIndex = at + 1 < _all.Count ? at + 1 : at - 1;
                _all.RemoveAt(at);
            }
            finally { _deleting = false; }
        }

        void Photo_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            var scroll = (ScrollViewer)sender;
            var photo = args.NewValue as PhotoInfo;
            var old = scroll.Tag as Shown;
            if (old != null && photo != null && old.Id == photo.Id) return;
            Clear(scroll);
            if (photo == null) return;
            var l = new Shown { Id = photo.Id };
            scroll.Tag = l;
            scroll.ChangeView(0, 0, 1, true);
            var unused = ShowAsync(scroll, l);
        }

        void Photo_Unloaded(object sender, RoutedEventArgs e) { Clear((ScrollViewer)sender); }

        static void Clear(ScrollViewer scroll)
        {
            (scroll.Tag as Shown)?.Stop.Cancel();
            scroll.Tag = null;
            var parts = (Grid)scroll.Content;
            ((Image)parts.Children[0]).Source = null;
            parts.Children[1].Visibility = Visibility.Collapsed;
        }

        static async Task ShowAsync(ScrollViewer scroll, Shown l)
        {
            var parts = (Grid)scroll.Content;
            var image = (Image)parts.Children[0];
            try
            {
                // the thumbnail at once, then the sharp picture
                var small = await App.Photos.ThumbnailAsync(l.Id, l.Stop.Token);
                if (small != null)
                    using (var s = await small.OpenReadAsync())
                    {
                        var b = new BitmapImage();
                        await b.SetSourceAsync(s);
                        if (l.Stop.IsCancellationRequested) return;
                        image.Source = b;
                    }
                var full = small == null ? null : await App.Photos.FullAsync(l.Id, l.Stop.Token);
                if (l.Stop.IsCancellationRequested) return;
                if (full == null) { if (small == null) parts.Children[1].Visibility = Visibility.Visible; return; }
                var w = new WriteableBitmap(full.Width, full.Height);
                using (var px = w.PixelBuffer.AsStream()) await px.WriteAsync(full.Bgra, 0, full.Bgra.Length);
                if (!l.Stop.IsCancellationRequested) image.Source = w;
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { System.Diagnostics.Debug.WriteLine("photo: " + e); }
        }

        void Photo_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // at 1x the photo fits the screen, also after the phone is turned
            var parts = (Grid)((ScrollViewer)sender).Content;
            parts.Width = e.NewSize.Width;
            parts.Height = e.NewSize.Height;
        }

        void Photo_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            var scroll = (ScrollViewer)sender;
            if (scroll.ZoomFactor > 1.01f) { scroll.ChangeView(0, 0, 1); return; }
            const float zoom = 3;
            var at = e.GetPosition((UIElement)scroll.Content);
            scroll.ChangeView(at.X * zoom - scroll.ViewportWidth / 2, at.Y * zoom - scroll.ViewportHeight / 2, zoom);
        }
    }
}
