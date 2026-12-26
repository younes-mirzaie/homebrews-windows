// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RawPhotos.Core;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace RawPhotos
{
    /// <summary>Every raw on the phone in a grid, newest first.</summary>
    public sealed partial class MainPage : Page
    {
        readonly ObservableCollection<PhotoInfo> _shown = new ObservableCollection<PhotoInfo>();
        bool _loading, _again, _cleaned, _deleting;

        public MainPage()
        {
            InitializeComponent();
            Photos.ItemsSource = _shown;
            App.Photos.Changed += async () => await Dispatcher.RunAsync(CoreDispatcherPriority.Low, Load);
            Application.Current.Resuming += (s, e) => Load();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e) { Load(); }

        async void Load()
        {
            if (_loading) { _again = true; return; }
            _loading = true;
            bool found = false;
            try
            {
                await App.Photos.ClearAsync();
                do
                {
                    _again = false;
                    Update(await App.Photos.RefreshAsync());
                }
                while (_again);
                Empty.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                found = true;
            }
            catch (UnauthorizedAccessException)
            {
                EmptyTitle.Text = "Rawzy can't see your pictures";
                EmptyText.Text = "In the phone's Settings, open Privacy, then Pictures, and turn it on for Rawzy.";
                Empty.Visibility = Visibility.Visible;
            }
            finally { _loading = false; Busy.IsIndeterminate = false; Busy.Visibility = Visibility.Collapsed; }
            if (found && !_cleaned) { _cleaned = true; await App.Photos.CleanCacheAsync(); }
        }

        /// <summary>Adds and removes only what changed, so the grid keeps its place.</summary>
        void Update(List<PhotoInfo> now)
        {
            var ids = new HashSet<string>(now.Select(p => p.Id));
            for (int i = _shown.Count - 1; i >= 0; i--) if (!ids.Contains(_shown[i].Id)) _shown.RemoveAt(i);
            for (int i = 0; i < now.Count; i++)
                if (i >= _shown.Count || _shown[i].Id != now[i].Id)
                {
                    // moved ones are rare (a changed date): take them out of their old place
                    for (int k = i + 1; k < _shown.Count; k++) if (_shown[k].Id == now[i].Id) { _shown.RemoveAt(k); break; }
                    _shown.Insert(i, now[i]);
                }
        }

        void Photos_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            double width = e.NewSize.Width - Photos.Padding.Left - Photos.Padding.Right;
            var panel = Photos.ItemsPanelRoot as ItemsWrapGrid;
            if (panel == null || width <= 0) return;
            // three across on a phone, more on wider windows
            double side = Math.Floor(width / Math.Max(3, Math.Floor(width / 160)));
            panel.ItemWidth = panel.ItemHeight = side;
        }

        void Photos_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            var root = (Grid)args.ItemContainer.ContentTemplateRoot;
            var name = (TextBlock)root.Children[0];
            var image = (Image)root.Children[1];
            (image.Tag as CancellationTokenSource)?.Cancel();
            image.Tag = null;
            image.Source = null;
            args.Handled = true;
            if (args.InRecycleQueue) return;
            var photo = (PhotoInfo)args.Item;
            name.Text = photo.Name;
            AutomationProperties.SetName(args.ItemContainer, photo.Name);
            var stop = new CancellationTokenSource();
            image.Tag = stop;
            var unused = ShowAsync(image, photo.Id, stop.Token);
        }

        static async Task ShowAsync(Image image, string id, CancellationToken stop)
        {
            try
            {
                var file = await App.Photos.ThumbnailAsync(id, stop);
                if (file == null || stop.IsCancellationRequested) return;   // the name stays visible instead
                using (var s = await file.OpenReadAsync())
                {
                    var b = new BitmapImage();
                    await b.SetSourceAsync(s);
                    if (!stop.IsCancellationRequested) image.Source = b;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { System.Diagnostics.Debug.WriteLine("thumbnail: " + e); }
        }

        void Photos_ItemClick(object sender, ItemClickEventArgs e) { Frame.Navigate(typeof(PhotoPage), ((PhotoInfo)e.ClickedItem).Id); }

        // ---- choosing several to delete ----

        void Select_Click(object sender, RoutedEventArgs e) { Selecting(true); }

        void Cancel_Click(object sender, RoutedEventArgs e) { Selecting(false); }

        void Selecting(bool on)
        {
            if (on == (Photos.SelectionMode == ListViewSelectionMode.Multiple)) return;
            Photos.SelectionMode = on ? ListViewSelectionMode.Multiple : ListViewSelectionMode.None;
            Photos.IsItemClickEnabled = !on;
            DeleteButton.Visibility = CancelButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            SelectButton.Visibility = SettingsButton.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            var back = SystemNavigationManager.GetForCurrentView();
            if (on) back.BackRequested += Back; else back.BackRequested -= Back;
            ShowCount();
        }

        void Back(object sender, BackRequestedEventArgs e)
        {
            e.Handled = true;
            Selecting(false);
        }

        void Photos_SelectionChanged(object sender, SelectionChangedEventArgs e) { ShowCount(); }

        void ShowCount()
        {
            bool on = Photos.SelectionMode == ListViewSelectionMode.Multiple;
            int n = on ? Photos.SelectedItems.Count : 0;
            TitleText.Text = on ? n + " SELECTED" : "RAWZY";
            DeleteButton.IsEnabled = n > 0 && !_deleting;
        }

        async void Delete_Click(object sender, RoutedEventArgs e)
        {
            var chosen = Photos.SelectedItems.Cast<PhotoInfo>().ToList();
            if (chosen.Count == 0 || _deleting) return;
            _deleting = true;
            ShowCount();
            try
            {
                if (!await DeletePhotos.AskAsync(chosen.Count)) return;
                int failed = 0;
                foreach (var p in chosen)
                    if (await App.Photos.DeleteAsync(p.Id)) _shown.Remove(p); else failed++;
                Selecting(false);
                Empty.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (failed > 0) await DeletePhotos.FailedAsync(failed);
            }
            finally { _deleting = false; ShowCount(); }
        }

        void Settings_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(SettingsPage)); }
    }
}
