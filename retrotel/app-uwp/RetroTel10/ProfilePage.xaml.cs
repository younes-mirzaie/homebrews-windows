// The profile of a person, group or channel, opened from a chat's title or a sender's picture.
using System;
using System.Linq;
using MetroTelegram;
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
    }

    public sealed partial class ProfilePage : Page
    {
        ProfileArgs _args;

        public ProfilePage() { InitializeComponent(); }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _args = e.Parameter as ProfileArgs;
            if (_args == null) return;
            NameText.Text = _args.Title ?? "";
            Initials.Text = TgApi.Initials(_args.Title ?? "");
            ShowPicture(_args.Picture);
            MessageButton.Visibility = _args.CanMessage && _args.Id != TgApi.SelfId ? Visibility.Visible : Visibility.Collapsed;
            try
            {
                await TgSession.EnsureConnectedAsync();
                var p = await new ProfileService(TgSession.RpcEngine).GetFullProfileAsync(_args.Id, _args.AccessHash, _args.PeerType, _args.Title);
                NameText.Text = p.Title ?? "";
                Initials.Text = p.Initials ?? "";
                StatusText.Text = p.Status ?? "";
                SecretButton.Visibility = _args.PeerType == 1 && _args.Id != TgApi.SelfId && !p.IsBot ? Visibility.Visible : Visibility.Collapsed;
                Show(UsernamePanel, UsernameText, string.IsNullOrEmpty(p.Username) ? null : "@" + p.Username);
                Show(PhonePanel, PhoneText, p.Phone);
                AboutLabel.Text = _args.PeerType == 1 ? "Bio" : "Description";
                Show(AboutPanel, AboutText, p.About);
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

        void Member_Click(object sender, ItemClickEventArgs e)
        {
            var m = e.ClickedItem as ContactItemViewModel;
            if (m == null) return;
            Frame.Navigate(typeof(ProfilePage), new ProfileArgs { Id = m.UserId, AccessHash = m.AccessHash, PeerType = 1, Title = m.FullName, CanMessage = true });
        }
    }
}
