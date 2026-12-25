// A chat's shared photos and videos, files, links and voice messages, opened from its profile.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RetroTel
{
    public sealed partial class SharedMediaPage : Page
    {
        ProfileArgs _args;
        readonly HashSet<string> _loaded = new HashSet<string>();

        public SharedMediaPage() { InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.NavigationMode == NavigationMode.Back) return;
            _args = e.Parameter as ProfileArgs;
            if (_args == null) return;
            Tabs.Title = (_args.Title ?? "Shared media").ToUpper();
            // opened from the profile's Files, Links or Voice: start there (the tab change loads it)
            if (_args.Tab > 0 && _args.Tab < Tabs.Items.Count) Tabs.SelectedIndex = _args.Tab;
            else { var u = LoadAsync("photoVideo"); }
        }

        void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var item = Tabs.SelectedItem as PivotItem;
            if (item != null && _args != null) { var u = LoadAsync((string)item.Tag); }
        }

        async Task LoadAsync(string filter)
        {
            if (!_loaded.Add(filter)) return;
            Busy.Visibility = Visibility.Visible;
            try
            {
                await TgSession.EnsureConnectedAsync();
                var list = await new MessagesService(TgSession.RpcEngine).GetSharedAsync(_args.Id, _args.AccessHash, _args.PeerType, filter);
                switch (filter)
                {
                    case "photoVideo":
                        MediaGrid.ItemsSource = list;
                        MediaEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                        Busy.Visibility = Visibility.Collapsed;
                        await LoadThumbsAsync(list);
                        break;
                    case "document": FilesList.ItemsSource = list; FilesEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed; break;
                    case "url": LinksList.ItemsSource = list; LinksEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed; break;
                    default: VoiceList.ItemsSource = list; VoiceEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed; break;
                }
            }
            catch (Exception ex) { _loaded.Remove(filter); await Ui.ErrorAsync("Couldn't load the shared media.", ex); }
            finally { Busy.Visibility = Visibility.Collapsed; }
        }

        internal static async Task LoadThumbsAsync(IEnumerable<MessageItemViewModel> list)
        {
            var media = new MediaService(TgSession.RpcEngine);
            foreach (var m in list)
            {
                try
                {
                    byte[] bytes = m.PhotoId != 0
                        ? await media.LoadPhotoBytesAsync(m.PhotoId, m.PhotoAccessHash, m.PhotoFileReference, m.PhotoThumbSize)
                        : m.DocumentThumb != null ? await media.LoadDocumentThumbAsync(m.DocumentId, m.DocumentAccessHash, m.DocumentFileReference, m.DocumentThumb) : null;
                    if (bytes != null) m.PhotoImage = await Ui.ImageAsync(bytes, 224);
                }
                catch { /* the tile stays plain */ }
            }
        }

        async void Item_Click(object sender, ItemClickEventArgs e)
        {
            var m = e.ClickedItem as MessageItemViewModel;
            if (m == null) return;
            if (m.IsVoice) { await OpenFileAsync(m, true); return; }
            if (OpenMedia(m, _args.Title)) return;
            if (m.HasDocument) { await OpenFileAsync(m, false); return; }
            Uri uri;
            string link = m.LinkLabel ?? "";
            if (!link.Contains("://")) link = "http://" + link;
            if (Uri.TryCreate(link, UriKind.Absolute, out uri)) await Links.OpenAsync(uri);
        }

        /// <summary>A photo or video opens full screen. False for anything else.</summary>
        internal static bool OpenMedia(MessageItemViewModel m, string title)
        {
            if (m.IsVideo)
            {
                App.Root.Navigate(typeof(VideoPage), new VideoArgs
                {
                    Id = m.DocumentId, AccessHash = m.DocumentAccessHash, FileReference = m.DocumentFileReference,
                    Size = m.DocumentSize, IsGif = m.IsGif, Name = m.DocumentName
                });
                return true;
            }
            if (m.PhotoId != 0)
            {
                App.Root.Navigate(typeof(PhotoPage), new PhotoArgs
                {
                    PhotoId = m.PhotoId, AccessHash = m.PhotoAccessHash, FileReference = m.PhotoFileReference,
                    Size = !string.IsNullOrEmpty(m.PhotoFullThumbSize) ? m.PhotoFullThumbSize : "y",
                    Preview = m.PhotoImage, Title = title,
                });
                return true;
            }
            return false;
        }

        // files open like in the chat: saved to Downloads, then opened with their app
        async Task OpenFileAsync(MessageItemViewModel m, bool voice)
        {
            Busy.Visibility = Visibility.Visible;
            try
            {
                await TgSession.EnsureConnectedAsync();
                byte[] bytes = await new MediaService(TgSession.RpcEngine).LoadDocumentBytesAsync(m.DocumentId, m.DocumentAccessHash, m.DocumentFileReference, m.DocumentSize);
                string name = string.IsNullOrEmpty(m.DocumentName) || voice ? "voice.ogg" : m.DocumentName;
                foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
                var file = await Ui.CreateDownloadAsync(name);
                await FileIO.WriteBytesAsync(file, bytes);
                Busy.Visibility = Visibility.Collapsed;
                if (!await Windows.System.Launcher.LaunchFileAsync(file))
                    await Ui.AlertAsync("Saved " + file.Name + " to Downloads. No app on this phone opens it.", "File saved");
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't download the file.", ex); }
            finally { Busy.Visibility = Visibility.Collapsed; }
        }
    }
}
