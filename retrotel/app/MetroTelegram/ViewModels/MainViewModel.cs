using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.ComponentModel;
using System.Runtime.CompilerServices;
#if WINDOWS_UWP || WINDOWS_PHONE_APP
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media.Imaging;
#else
using System.Windows;
using System.Windows.Media.Imaging;
#endif

namespace MetroTelegram.ViewModels
{
    public class ChatItemViewModel : INotifyPropertyChanged
    {
        private long _id;
        public long Id
        {
            get { return _id; }
            set { _id = value; OnPropertyChanged(); }
        }

        public long AccessHash { get; set; }
        public long PhotoId { get; set; }
        private bool _isMuted;
        public bool IsMuted
        {
            get { return _isMuted; }
            set { _isMuted = value; OnPropertyChanged(); OnPropertyChanged(nameof(MutedVisibility)); OnPropertyChanged(nameof(UnreadBrush)); }
        }
        public Visibility MutedVisibility => IsMuted ? Visibility.Visible : Visibility.Collapsed;
        /// <summary>Unread count badge: accent, or gray for a muted chat (as official apps do).</summary>
        public Windows.UI.Xaml.Media.Brush UnreadBrush => IsMuted ? MutedGray : PeerColors.Accent;
        // the same mid gray on light and dark, so white numbers stay readable on both
        static Windows.UI.Xaml.Media.Brush _mutedGray;
        static Windows.UI.Xaml.Media.Brush MutedGray => _mutedGray ?? (_mutedGray = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x8A, 0x8A, 0x8E)));
        public bool IsArchived { get; set; }
        public bool IsContact { get; set; }
        public bool IsBot { get; set; }
        public bool CanManage { get; set; }
        public bool IsCreator { get; set; }
        public bool IsForum { get; set; }
        public bool IsSelf { get; set; }
        public string Draft { get; set; }

        private BitmapImage _avatarImage;
        public BitmapImage AvatarImage
        {
            get { return _avatarImage; }
            set
            {
                _avatarImage = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasAvatarImage));
                OnPropertyChanged(nameof(AvatarImageVisibility));
                OnPropertyChanged(nameof(AvatarInitialsVisibility));
            }
        }

        public bool HasAvatarImage => AvatarImage != null;
        public Visibility AvatarImageVisibility => HasAvatarImage ? Visibility.Visible : Visibility.Collapsed;
        public Visibility AvatarInitialsVisibility => !HasAvatarImage ? Visibility.Visible : Visibility.Collapsed;

        private int _peerType;
        public int PeerType
        {
            get { return _peerType; }
            set { _peerType = value; OnPropertyChanged(); }
        }

        public bool IsChannel { get; set; }

        private bool _isPinned;
        public bool IsPinned
        {
            get { return _isPinned; }
            set
            {
                _isPinned = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(PinnedVisibility));
            }
        }

        public Visibility PinnedVisibility => IsPinned ? Visibility.Visible : Visibility.Collapsed;

        private string _title;
        public string Title
        {
            get { return _title; }
            set { _title = value; OnPropertyChanged(); }
        }

        private string _lastMessage;
        public string LastMessage
        {
            get { return _lastMessage; }
            set
            {
                _lastMessage = value != null ? value.Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ").Trim() : string.Empty;
                OnPropertyChanged();
            }
        }

        private DateTime _date;
        public DateTime Date
        {
            get { return _date; }
            set
            {
                _date = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(FormattedDate));
            }
        }

        public string FormattedDate
        {
            get
            {
                if (Date <= new DateTime(2015, 1, 1))
                    return string.Empty;

                if (Date.Date == DateTime.Today)
                    return Date.ToString("t");

                if (Date.Year == DateTime.Today.Year)
                    return Date.ToString("MMM d");

                return Date.ToString("d");
            }
        }

        private int _unreadCount;
        public int UnreadCount
        {
            get { return _unreadCount; }
            set
            {
                _unreadCount = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(UnreadVisibility));
            }
        }

        public Visibility UnreadVisibility => UnreadCount > 0 ? Visibility.Visible : Visibility.Collapsed;

        /// <summary>0 a normal chat; 1 the "Archived chats" row; 2 a secret chat (SecretChatId says which);
        /// 3 a contact's birthday today; 4 the stories row.</summary>
        public int SpecialRow { get; set; }
        /// <summary>An MDL2 glyph shown in place of the picture (Archived chats, Saved Messages, Stories).</summary>
        public string IconGlyph { get; set; }
        public Visibility IconVisibility => string.IsNullOrEmpty(IconGlyph) ? Visibility.Collapsed : Visibility.Visible;
        /// <summary>Saved Messages shows a bookmark ribbon (drawn, MDL2 has none).</summary>
        public Visibility SelfIconVisibility => IsSelf ? Visibility.Visible : Visibility.Collapsed;
        public int SecretChatId { get; set; }

        private string _avatarInitials;
        public string AvatarInitials
        {
            get { return _avatarInitials; }
            set { _avatarInitials = value; OnPropertyChanged(); }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public int ReadOutboxMaxId { get; set; }

        /// <summary>The row's kind for UI Automation (no names or text): channel, bot, group, user or special, then read or unread.</summary>
        public string RowKind => (SpecialRow != 0 || IsSelf ? "special" : IsChannel ? "channel" : IsBot ? "bot" : PeerType == 1 ? "user" : "group")
            + (UnreadCount > 0 ? "-unread" : "-read");

        /// <summary>Placeholder picture color, the same as in official apps (accent for Saved, Archived and the top rows).</summary>
        public Windows.UI.Xaml.Media.Brush AvatarBrush => SpecialRow == 1 || SpecialRow == 3 || SpecialRow == 4 || IsSelf ? PeerColors.Accent : PeerColors.Avatar(Id);

        /// <summary>Takes a fresh copy's values, so the row on screen changes in place instead of being replaced.</summary>
        public void CopyFrom(ChatItemViewModel f)
        {
            if (Title != f.Title) Title = f.Title;
            if (LastMessage != f.LastMessage) LastMessage = f.LastMessage;
            if (Date != f.Date) Date = f.Date;
            if (UnreadCount != f.UnreadCount) UnreadCount = f.UnreadCount;
            if (IsPinned != f.IsPinned) IsPinned = f.IsPinned;
            if (IsMuted != f.IsMuted) IsMuted = f.IsMuted;
            if (PhotoId != f.PhotoId) { PhotoId = f.PhotoId; AvatarImage = f.AvatarImage; }
            AccessHash = f.AccessHash; IsArchived = f.IsArchived; IsContact = f.IsContact; IsBot = f.IsBot;
            CanManage = f.CanManage; IsCreator = f.IsCreator; IsForum = f.IsForum; IsChannel = f.IsChannel;
            Draft = f.Draft; ReadOutboxMaxId = f.ReadOutboxMaxId;
        }
    }

    public class ContactItemViewModel
    {
        public long UserId { get; set; }
        public Windows.UI.Xaml.Media.Brush AvatarBrush => PeerColors.Avatar(UserId);
        public long AccessHash { get; set; }
        public string FullName { get; set; }
        public string Phone { get; set; }
        public string Status { get; set; }
        public string Initials { get; set; }
    }

    public class AlphaKeyGroup<T> : System.Collections.Generic.List<T>
    {
        public string Key { get; private set; }
        public bool HasItems => Count > 0;

        public AlphaKeyGroup(string key)
        {
            Key = key;
        }

        public static System.Collections.Generic.List<AlphaKeyGroup<ContactItemViewModel>> CreateGroups(System.Collections.Generic.IEnumerable<ContactItemViewModel> items)
        {
            string alphabet = "#ABCDEFGHIJKLMNOPQRSTUVWXYZАБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЭЮЯ";
            var groups = new System.Collections.Generic.Dictionary<string, AlphaKeyGroup<ContactItemViewModel>>();

            foreach (char c in alphabet)
            {
                groups[c.ToString()] = new AlphaKeyGroup<ContactItemViewModel>(c.ToString());
            }

            foreach (var item in System.Linq.Enumerable.OrderBy(items, i => i.FullName))
            {
                string firstLetter = "#";
                if (!string.IsNullOrEmpty(item.FullName))
                {
                    firstLetter = item.FullName.Substring(0, 1).ToUpper();
                    if (!groups.ContainsKey(firstLetter))
                    {
                        firstLetter = "#";
                    }
                }
                groups[firstLetter].Add(item);
            }

            return System.Linq.Enumerable.ToList(System.Linq.Enumerable.Where(groups.Values, g => g.HasItems));
        }
    }

    public class MainViewModel : INotifyPropertyChanged
    {
        public ObservableCollection<ChatItemViewModel> Dialogs { get; set; }
        public ObservableCollection<AlphaKeyGroup<ContactItemViewModel>> GroupedContacts { get; set; }
        public SettingsViewModel Settings { get; set; }

        private bool _isConnecting;
        public bool IsConnecting
        {
            get { return _isConnecting; }
            set
            {
                _isConnecting = value;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// Puts the list in Telegram's order: rows shown on top (stories, birthdays), the Archived row,
        /// pinned chats (a chat pinned just now goes first), then the rest newest first.
        /// Moves rows in place, so the list animates instead of reloading.
        /// </summary>
        /// <summary>
        /// Brings the list to the fresh one with as few changes as possible: rows that stay are updated in place
        /// and moved, so the list doesn't flash, keeps its scroll position and keeps the selected chat.
        /// The top rows (stories, birthdays) and secret chats are left alone.
        /// </summary>
        public void Merge(List<ChatItemViewModel> fresh)
        {
            Func<ChatItemViewModel, bool> ours = d => d.SpecialRow == 0 || d.SpecialRow == 1;
            var have = new Dictionary<string, ChatItemViewModel>();
            foreach (var d in Dialogs.Where(ours)) have[d.SpecialRow + ":" + d.Id] = d;
            var target = new List<ChatItemViewModel>();
            foreach (var f in fresh)
            {
                ChatItemViewModel old;
                string key = f.SpecialRow + ":" + f.Id;
                if (have.TryGetValue(key, out old)) { old.CopyFrom(f); target.Add(old); have.Remove(key); }
                else target.Add(f);
            }
            foreach (var gone in have.Values) Dialogs.Remove(gone);
            // our rows go after the top rows, in the fresh order
            int at = Dialogs.TakeWhile(d => d.SpecialRow == 3 || d.SpecialRow == 4).Count();
            foreach (var row in target)
            {
                while (at < Dialogs.Count && Dialogs[at].SpecialRow == 2) at++; // secret chats are placed on their own
                int now = Dialogs.IndexOf(row);
                if (now < 0) Dialogs.Insert(at, row);
                else if (now != at) Dialogs.Move(now, at);
                at++;
            }
        }

        public void Reorder(ChatItemViewModel pinnedNow = null)
        {
            var top = new List<ChatItemViewModel>();
            var archive = new List<ChatItemViewModel>();
            var pinned = new List<ChatItemViewModel>();
            var rest = new List<ChatItemViewModel>();
            foreach (var d in Dialogs)
            {
                if (d.SpecialRow == 3 || d.SpecialRow == 4) top.Add(d);
                else if (d.SpecialRow == 1) archive.Add(d);
                else if (d.IsPinned && d.SpecialRow == 0) pinned.Add(d);
                else rest.Add(d);
            }
            if (pinnedNow != null && pinned.Remove(pinnedNow)) pinned.Insert(0, pinnedNow);
            var order = new List<ChatItemViewModel>(Dialogs.Count);
            order.AddRange(top);
            order.AddRange(archive);
            order.AddRange(pinned);
            order.AddRange(rest.OrderByDescending(d => d.Date));   // stable, so equal times keep their order
            for (int i = 0; i < order.Count; i++)
            {
                int at = Dialogs.IndexOf(order[i]);
                if (at != i) Dialogs.Move(at, i);
            }
        }

        public MainViewModel()
        {
            Dialogs = new ObservableCollection<ChatItemViewModel>();
            GroupedContacts = new ObservableCollection<AlphaKeyGroup<ContactItemViewModel>>();
            Settings = new SettingsViewModel();
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}