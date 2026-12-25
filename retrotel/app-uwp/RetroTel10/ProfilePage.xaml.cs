// The profile of a person, group or channel, opened from a chat's title or a sender's picture.
using System;
using System.Linq;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.Services;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace RetroTel
{
    public sealed class ProfileArgs
    {
        public long Id;
        public long AccessHash;
        public int PeerType;
        public string Title;
        public BitmapImage Picture;
        public bool CanMessage;   // opened from a group: offer a private chat
        public int Tab;           // shared media: 0 media, 1 files, 2 links, 3 voice
    }

    public sealed partial class ProfilePage : Page
    {
        ProfileArgs _args;
        FullProfileResult _profile;

        public ProfilePage() { InitializeComponent(); }

#if !WINDOWS_PHONE_APP
        // ---------------- shared photos and videos under the profile, loading as you scroll ----------------

        readonly System.Collections.ObjectModel.ObservableCollection<MessageItemViewModel> _media = new System.Collections.ObjectModel.ObservableCollection<MessageItemViewModel>();
        bool _mediaLoading, _mediaDone;
        ScrollViewer _scroller;
        const int MediaPage = 60;

        void StartMedia()
        {
            MediaGrid.ItemsSource = _media;
            MediaGrid.Loaded += (s, e) =>
            {
                if (_scroller != null) return;   // Loaded can fire again
                _scroller = Ui.FindChild<ScrollViewer>(MediaGrid);
                if (_scroller != null)
                    _scroller.ViewChanged += (s2, e2) =>
                    {
                        // only once the scroll settles, and only near the end
                        if (e2.IsIntermediate || _scroller.ScrollableHeight <= 0) return;
                        if (_scroller.VerticalOffset > _scroller.ScrollableHeight - 600) { var u = LoadMoreMediaAsync(); }
                    };
            };
            var first = LoadMoreMediaAsync();
        }

        async Task LoadMoreMediaAsync()
        {
            if (_mediaLoading || _mediaDone || _args == null) return;
            _mediaLoading = true;
            try
            {
                await TgSession.EnsureConnectedAsync();
                int offset = _media.Count > 0 ? (int)_media[_media.Count - 1].Id : 0;
                var page = await new MessagesService(TgSession.RpcEngine).GetSharedAsync(_args.Id, _args.AccessHash, _args.PeerType, "photoVideo", MediaPage, offset);
                if (page.Count < MediaPage) _mediaDone = true;
                foreach (var m in page) _media.Add(m);
                MediaEmpty.Visibility = _media.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                _mediaLoading = false;
                await SharedMediaPage.LoadThumbsAsync(page);
            }
            catch (Exception ex) { CrashLog.Note("profile media", ex); _mediaDone = true; }   // the profile itself still shows
            finally { _mediaLoading = false; }
            // a short first page may not fill the screen: keep going
            if (!_mediaDone && _scroller != null && _scroller.ScrollableHeight - _scroller.VerticalOffset < 600 && _media.Count < 600)
            {
                await Task.Delay(100);   // let layout catch up first
                await LoadMoreMediaAsync();
            }
        }

        // three or more tiles across, edge to edge between the 12 px gutters
        void MediaGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            var panel = MediaGrid.ItemsPanelRoot as ItemsWrapGrid;
            if (panel == null) return;
            double avail = e.NewSize.Width - 24;
            int cols = Math.Max(3, (int)(avail / 128));
            double size = Math.Floor(avail / cols);
            if (size > 0 && Math.Abs(panel.ItemWidth - size) >= 1) { panel.ItemWidth = size; panel.ItemHeight = size; }
        }

        void MediaItem_Click(object sender, ItemClickEventArgs e)
        {
            var m = e.ClickedItem as MessageItemViewModel;
            if (m != null) SharedMediaPage.OpenMedia(m, NameText.Text);
        }

        void SharedKind_Click(object sender, RoutedEventArgs e)
        {
            int tab = int.Parse((string)((FrameworkElement)sender).Tag);
            Frame.Navigate(typeof(SharedMediaPage), new ProfileArgs { Id = _args.Id, AccessHash = _args.AccessHash, PeerType = _args.PeerType, Title = NameText.Text, Tab = tab });
        }

        void ShowInfoSection()
        {
            bool any = UsernamePanel.Visibility == Visibility.Visible || PhonePanel.Visibility == Visibility.Visible || BirthdayPanel.Visibility == Visibility.Visible
                || AboutPanel.Visibility == Visibility.Visible || NotePanel.Visibility == Visibility.Visible;
            InfoSection.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        }
#endif

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _args = e.Parameter as ProfileArgs;
            if (_args == null) return;
            NameText.Text = _args.Title ?? "";
            Initials.Text = TgApi.Initials(_args.Title ?? "");
            InitialsCircle.Fill = PeerColors.Avatar(_args.Id);
            ShowPicture(_args.Picture);
            MessageButton.Visibility = _args.CanMessage && _args.Id != TgApi.SelfId ? Visibility.Visible : Visibility.Collapsed;
#if !WINDOWS_PHONE_APP
            InfoSection.Visibility = Visibility.Collapsed;
            StartMedia();
#endif
            try
            {
                await TgSession.EnsureConnectedAsync();
                var p = await new ProfileService(TgSession.RpcEngine).GetFullProfileAsync(_args.Id, _args.AccessHash, _args.PeerType, _args.Title);
                NameText.Text = p.Title ?? "";
                Initials.Text = p.Initials ?? "";
                StatusText.Text = p.Status ?? "";
                SecretButton.Visibility = _args.PeerType == 1 && _args.Id != TgApi.SelfId && !p.IsBot ? Visibility.Visible : Visibility.Collapsed;
                GiftsButton.Visibility = _args.PeerType == 1 || _args.PeerType == TgApi.PeerChannel ? Visibility.Visible : Visibility.Collapsed;
                Show(UsernamePanel, UsernameText, string.IsNullOrEmpty(p.Username) ? null : "@" + p.Username);
                Show(PhonePanel, PhoneText, p.Phone);
                AboutLabel.Text = _args.PeerType == 1 ? "Bio" : "Description";
                Show(AboutPanel, AboutText, p.About);
                _profile = p;
                ShowContact();
                if (_args.PeerType != 1 && p.Members.Count > 0)
                {
                    MembersHeader.Text = p.ParticipantsCount > p.Members.Count ? p.Members.Count + " of " + p.ParticipantsCount + " members" : "Members";
                    MembersHeader.Visibility = Visibility.Visible;
                    MembersList.ItemsSource = p.Members.OrderBy(m => m.FullName).ToList();
                }
                if (_args.Picture == null && p.PhotoId != 0)
                {
                    byte[] bytes = await new MediaService(TgSession.RpcEngine).LoadAvatarBytesAsync(_args.Id, _args.AccessHash, _args.PeerType, p.PhotoId);
                    ShowPicture(await Ui.ImageAsync(bytes, 192));
                }
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't load the profile.", ex); }
            finally { Busy.Visibility = Visibility.Collapsed; }
        }

        // ---------------- contacts: add, rename, delete, private note ----------------

        void ShowContact()
        {
            var p = _profile;
            bool person = _args.PeerType == 1 && _args.Id != TgApi.SelfId && !p.IsBot;
            ContactButtons.Visibility = person ? Visibility.Visible : Visibility.Collapsed;
            ContactButton.Content = p.IsContact ? "Edit contact" : "Add to contacts";
            NoteButton.Visibility = DeleteContactButton.Visibility = p.IsContact ? Visibility.Visible : Visibility.Collapsed;
            Show(BirthdayPanel, BirthdayText, p.Birthday);
            Show(NotePanel, NoteText, p.Note);
#if !WINDOWS_PHONE_APP
            ShowInfoSection();
#endif
        }

        ContactsService Contacts { get { return new ContactsService(TgSession.RpcEngine); } }

        async void Contact_Click(object sender, RoutedEventArgs e)
        {
            var p = _profile;
            var first = new TextBox { Header = "First name", Text = p.FirstName ?? "", Margin = new Thickness(0, 0, 0, 8) };
            var last = new TextBox { Header = "Last name", Text = p.LastName ?? "", Margin = new Thickness(0, 0, 0, 8) };
            var share = new CheckBox { Content = "Let them see my phone number", Visibility = p.IsContact ? Visibility.Collapsed : Visibility.Visible };
            var panel = new StackPanel();
            panel.Children.Add(first); panel.Children.Add(last); panel.Children.Add(share);
            var dialog = new ContentDialog { Title = p.IsContact ? "Edit contact" : "Add to contacts", Content = panel, PrimaryButtonText = "Save", SecondaryButtonText = "Cancel" };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            string f = (first.Text ?? "").Trim(), l = (last.Text ?? "").Trim();
            if (f.Length == 0) { await Ui.AlertAsync("Give the contact a first name.", "No name"); return; }
            try
            {
                await TgSession.EnsureConnectedAsync();
                await Contacts.AddContactAsync(_args.Id, _args.AccessHash, f, l, (p.Phone ?? "").TrimStart('+'), share.IsChecked == true);
                p.IsContact = true; p.FirstName = f; p.LastName = l;
                NameText.Text = (f + " " + l).Trim();
                ShowContact();
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't save the contact.", ex); }
        }

        async void Note_Click(object sender, RoutedEventArgs e)
        {
            var box = new TextBox { Text = _profile.Note ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 120, PlaceholderText = "Something to remember about them" };
            var dialog = new ContentDialog { Title = "Note about " + NameText.Text, Content = box, PrimaryButtonText = "Save", SecondaryButtonText = "Cancel" };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            string note = (box.Text ?? "").Trim();
            try
            {
                await TgSession.EnsureConnectedAsync();
                await Contacts.SetNoteAsync(_args.Id, _args.AccessHash, note);
                _profile.Note = note;
                ShowContact();
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't save the note.", ex); }
        }

        async void DeleteContact_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new ContentDialog { Title = "Delete contact?", Content = NameText.Text + " stays on Telegram; they just leave your contacts.", PrimaryButtonText = "Delete", SecondaryButtonText = "Cancel" };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            try
            {
                await TgSession.EnsureConnectedAsync();
                await Contacts.DeleteContactAsync(_args.Id, _args.AccessHash);
                _profile.IsContact = false;
                _profile.Note = null;
                ShowContact();
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't delete the contact.", ex); }
        }

        void ShowPicture(BitmapImage image)
        {
            if (image == null) return;
            PictureBrush.ImageSource = image;
            Picture.Visibility = Visibility.Visible;
        }

        static void Show(FrameworkElement panel, TextBlock text, string value)
        {
            text.Text = value ?? "";
            panel.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
        }

#if WINDOWS_PHONE_APP
        void Media_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(SharedMediaPage), new ProfileArgs { Id = _args.Id, AccessHash = _args.AccessHash, PeerType = _args.PeerType, Title = NameText.Text });
        }
#endif

        void Message_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(ChatPage), new ChatArgs { Id = _args.Id, AccessHash = _args.AccessHash, PeerType = 1, Title = NameText.Text });
        }

        // end-to-end encrypted, on this phone only; opens once their phone answers
        async void Secret_Click(object sender, RoutedEventArgs e)
        {
            var existing = SecretChats.All.FirstOrDefault(c => c.PeerId == _args.Id && c.State != 2);
            if (existing != null) { Frame.Navigate(typeof(SecretChatPage), existing.Id); return; }
            SecretButton.IsEnabled = false;
            try
            {
                var chat = await SecretChats.StartAsync(_args.Id, _args.AccessHash, NameText.Text);
                Frame.Navigate(typeof(SecretChatPage), chat.Id);
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't start a secret chat.", ex); }
            finally { SecretButton.IsEnabled = true; }
        }

        async void Gifts_Click(object sender, RoutedEventArgs e)
        {
            await ShowGiftsAsync(_args.Id, _args.AccessHash, _args.PeerType, "Gifts for " + NameText.Text);
        }

        /// <summary>The gifts on a profile, in a dialog: the gift's picture, name, who sent it and its value.</summary>
        internal static async Task ShowGiftsAsync(long id, long accessHash, int peerType, string title)
        {
            GiftList gifts;
            try
            {
                await TgSession.EnsureConnectedAsync();
                gifts = await new StarsService(TgSession.RpcEngine).GetGiftsAsync(id, accessHash, peerType);
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't load the gifts.", ex); return; }
            if (gifts.Gifts.Count == 0) { await Ui.AlertAsync("No gifts to show.", title); return; }
            var panel = new StackPanel();
            var pictures = new System.Collections.Generic.List<Tuple<Image, MessageItemViewModel>>();
            foreach (var g in gifts.Gifts)
            {
                var row = new Grid { Margin = new Thickness(0, 6, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                var image = new Image { Width = 48, Height = 48, VerticalAlignment = VerticalAlignment.Top };
                if (g.Sticker != null) pictures.Add(Tuple.Create(image, g.Sticker));
                var text = new StackPanel();
                Grid.SetColumn(text, 1);
                text.Children.Add(new TextBlock { Text = g.Title, Style = (Style)Application.Current.Resources["BaseTextBlockStyle"], TextWrapping = TextWrapping.Wrap });
                string line = (string.IsNullOrEmpty(g.From) ? "" : "From " + g.From + ", ") + g.Date.ToString("d") + (g.Stars > 0 ? ", " + g.Stars + " Stars" : "");
                text.Children.Add(new TextBlock { Text = line, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], Opacity = 0.7, TextWrapping = TextWrapping.Wrap });
                if (!string.IsNullOrEmpty(g.Message))
                    text.Children.Add(new TextBlock { Text = g.Message, Style = (Style)Application.Current.Resources["BodyTextBlockStyle"], TextWrapping = TextWrapping.Wrap });
                row.Children.Add(image);
                row.Children.Add(text);
                panel.Children.Add(row);
            }
            var dialog = new ContentDialog
            {
                Title = gifts.Count > gifts.Gifts.Count ? title + " (" + gifts.Count + ")" : title,
                Content = new ScrollViewer { Content = panel, MaxHeight = 420 },
                PrimaryButtonText = "Close"
            };
            var load = LoadGiftPicturesAsync(pictures);
            await dialog.ShowAsync();
        }

        static async Task LoadGiftPicturesAsync(System.Collections.Generic.List<Tuple<Image, MessageItemViewModel>> pictures)
        {
            var media = new MediaService(TgSession.RpcEngine);
            foreach (var p in pictures)
            {
                var s = p.Item2;
                if (s.DocumentThumb == null) continue;
                try
                {
                    byte[] bytes = await media.LoadDocumentThumbAsync(s.DocumentId, s.DocumentAccessHash, s.DocumentFileReference, s.DocumentThumb);
                    var image = await Ui.ImageAsync(bytes, 96);
                    if (image == null)
                    {
                        byte[] png = await Task.Run(() => WebP.ToPng(bytes));
                        if (png != null) image = await Ui.ImageAsync(png, 96);
                    }
                    if (image != null) p.Item1.Source = image;
                }
                catch { }
            }
        }

#if WINDOWS_PHONE_APP
        void Member_Click(object sender, ItemClickEventArgs e)
        {
            var m = e.ClickedItem as ContactItemViewModel;
#else
        void Member_Click(object sender, RoutedEventArgs e)
        {
            var m = (sender as FrameworkElement)?.DataContext as ContactItemViewModel;
#endif
            if (m == null) return;
            Frame.Navigate(typeof(ProfilePage), new ProfileArgs { Id = m.UserId, AccessHash = m.AccessHash, PeerType = 1, Title = m.FullName, CanMessage = true });
        }
    }
}
