using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
#if WINDOWS_UWP || WINDOWS_PHONE_APP
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
#else
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
#endif

namespace MetroTelegram.ViewModels
{
    /// <summary>Someone who reacted, shown as a small profile picture.</summary>
    public class ReactionFace : INotifyPropertyChanged
    {
        public long UserId { get; set; }
        public string Initials { get; set; }
        public Windows.UI.Xaml.Media.Brush AvatarBrush => PeerColors.Avatar(UserId);
        private BitmapImage _image;
        public BitmapImage Image
        {
            get { return _image; }
            set { _image = value; OnPropertyChanged(); OnPropertyChanged(nameof(ImageVisibility)); }
        }
        public Visibility ImageVisibility => Image != null ? Visibility.Visible : Visibility.Collapsed;
        public event PropertyChangedEventHandler PropertyChanged;
        void OnPropertyChanged([CallerMemberName] string name = null) { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)); }
    }

    /// <summary>One reaction under a message: the emoji, then faces or a count.</summary>
    public class ReactionChip
    {
        public string Label { get; set; }
        public int Count { get; set; }
        public bool Mine { get; set; }
        public List<ReactionFace> Faces { get; } = new List<ReactionFace>();
        public string CountText => Faces.Count > 0 ? "" : Count.ToString();
        public Visibility CountVisibility => Faces.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        public double ChipOpacity => Mine ? 1.0 : 0.75;
    }

    /// <summary>One answer of a poll, with its share once you've voted or the poll is closed.</summary>
    public class PollOption : INotifyPropertyChanged
    {
        public string Text { get; set; }
        public byte[] Option { get; set; }
        public int TodoId { get; set; }   // a checklist item
        public bool Chosen { get; set; }
        public bool Correct { get; set; }
        public int Voters { get; set; }
        public bool ShowResults { get; set; }
        public int Percent { get; set; }
        public Brush Fill { get; set; }   // the bubble's text color

        public string PercentText => ShowResults ? Percent + "%" : "";
        public double BarWidth => ShowResults ? Math.Max(2, Percent * 2.0) : 0;   // up to 200 px
        public string Mark => Chosen ? "\u2713 " : Correct && ShowResults ? "\u2605 " : "";

        public event PropertyChangedEventHandler PropertyChanged;
        public void Refresh()
        {
            var h = PropertyChanged;
            if (h == null) return;
            foreach (var n in new[] { "PercentText", "BarWidth", "Mark", "Text", "Fill" }) h(this, new PropertyChangedEventArgs(n));
        }
    }

    public class MessageItemViewModel : INotifyPropertyChanged
    {
        public long Id { get; set; }
        public long FromId { get; set; }
        public bool IsService { get; set; }

        // Sponsored messages (Telegram's official ads in public channels). Clients using the
        // Telegram API must show them; they have no message id.
        public byte[] SponsoredRandomId { get; set; }
        public string SponsoredUrl { get; set; }
        public string SponsorInfo { get; set; }
        public bool IsSponsored => SponsoredRandomId != null;
        public string SponsorTitle { get; set; }
        public string SponsorButton { get; set; }
        public Visibility SponsoredVisibility => IsSponsored ? Visibility.Visible : Visibility.Collapsed;
        public Visibility SponsorTitleVisibility => string.IsNullOrEmpty(SponsorTitle) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility SponsorButtonVisibility => string.IsNullOrEmpty(SponsorButton) ? Visibility.Collapsed : Visibility.Visible;
        // ads get an accent bar down the left side so they never pass for a post
        public Thickness BubbleBorder => IsSponsored ? new Thickness(3, 0, 0, 0) : new Thickness(0);

        // ---- photo and video size in the chat ----
        public int MediaWidth { get; set; }
        public int MediaHeight { get; set; }
        bool Sized => MediaWidth > 0 && MediaHeight > 0 && !IsSticker && !IsRound && (PhotoId != 0 || IsVideo);
        /// <summary>Shown width: 180 to 280 px, keeping the shape (very tall pictures are cropped).</summary>
        public double PhotoWidth => IsSticker ? 160 : Sized ? Math.Max(180, Math.Min(280, 240.0 * MediaWidth / MediaHeight)) : double.NaN;
        public double PhotoHeight => IsSticker ? 160 : Sized ? Math.Min(320, PhotoWidth * MediaHeight / MediaWidth) : double.NaN;
        public Stretch PhotoStretch => Sized ? Stretch.UniformToFill : Stretch.Uniform;
        /// <summary>A captioned picture fills the bubble edge to edge; the caption wraps to its width.</summary>
        public double BubbleMaxWidth => Sized && !IsBare ? PhotoWidth + 20 : double.PositiveInfinity;
        public Thickness PhotoMargin
        {
            get
            {
                if (IsBare || IsSticker) return new Thickness(0, 2, 0, 4);
                bool above = AuthorVisibility == Visibility.Visible || HasReply || !string.IsNullOrEmpty(ViaBot);
                return new Thickness(-10, above ? 4 : -6, -10, 4);
            }
        }

        // ---- spoilers on photos and videos: covered until tapped ----
        public bool MediaSpoiler { get; set; }
        private bool _spoilerShown;
        public bool SpoilerShown
        {
            get { return _spoilerShown; }
            set { _spoilerShown = value; OnPropertyChanged(); OnPropertyChanged(nameof(SpoilerCoverVisibility)); }
        }
        public Visibility SpoilerCoverVisibility => MediaSpoiler && !SpoilerShown ? Visibility.Visible : Visibility.Collapsed;

        public int ReplyToMsgId { get; set; }
        public string ReplyQuoteText { get; set; }

        private string _replyAuthor;
        public string ReplyAuthor
        {
            get { return _replyAuthor; }
            set { _replyAuthor = value; OnPropertyChanged(); }
        }

        private string _replyText;
        public string ReplyText
        {
            get { return _replyText; }
            set
            {
                _replyText = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasReply));
                OnPropertyChanged(nameof(ReplyVisibility));
            }
        }

        public bool HasReply => ReplyToMsgId > 0 || !string.IsNullOrEmpty(ReplyText);
        public Visibility ReplyVisibility => HasReply ? Visibility.Visible : Visibility.Collapsed;

        public long PhotoId { get; set; }
        public long PhotoAccessHash { get; set; }
        public byte[] PhotoFileReference { get; set; }
        public string PhotoThumbSize { get; set; }
        public string PhotoFullThumbSize { get; set; }

        // Formatting (bold, links, mentions...) as Telegram sends it; offsets are in UTF-16 units of Text.
        private List<MetroTelegram.TL.TextSpan> _entities;
        public List<MetroTelegram.TL.TextSpan> Entities
        {
            get { return _entities; }
            set { _entities = value; OnPropertyChanged(); }
        }

        private bool _isEdited;
        public bool IsEdited
        {
            get { return _isEdited; }
            set { _isEdited = value; OnPropertyChanged(); OnPropertyChanged(nameof(FormattedTime)); }
        }

        public bool IsPinned { get; set; }

        // Reactions under the message, and the one this account picked (null if none)
        private string _reactionsText;
        public string ReactionsText
        {
            get { return _reactionsText; }
            set { _reactionsText = value; OnPropertyChanged(); OnPropertyChanged(nameof(ReactionsVisibility)); }
        }
        public string MyReaction { get; set; }
        private List<ReactionChip> _reactionChips;
        public List<ReactionChip> ReactionChips
        {
            get { return _reactionChips; }
            set { _reactionChips = value; OnPropertyChanged(); }
        }
        public Visibility ReactionsVisibility => string.IsNullOrEmpty(ReactionsText) ? Visibility.Collapsed : Visibility.Visible;

        // A file, voice message, video, sticker or GIF sent as a document
        public long DocumentId { get; set; }
        public long DocumentAccessHash { get; set; }
        public byte[] DocumentFileReference { get; set; }
        public string DocumentName { get; set; }
        public string DocumentMime { get; set; }
        public long DocumentSize { get; set; }
        public bool HasDocument => DocumentId != 0;
        public Visibility DocumentVisibility => HasDocument && !IsVoice && !IsSticker && !(IsVideo && PhotoImage != null) ? Visibility.Visible : Visibility.Collapsed;

        // Sticker: shown as a picture (decoded from WebP); the text fallback is used if that fails
        public bool IsSticker { get; set; }
        public string StickerFallback { get; set; }
        public double PictureMaxHeight => IsSticker ? 160 : 240;
        public double PictureMaxWidth => IsSticker ? 160 : 280;

        // Poll
        public long PollId { get; set; }
        public string PollQuestion { get; set; }
        public bool PollClosed { get; set; }
        public bool PollMultiple { get; set; }
        public bool PollQuiz { get; set; }
        public int PollTotal { get; set; }
        public List<PollOption> PollOptions { get; set; }
        public bool HasPoll => PollOptions != null;
        public bool PollVoted => PollOptions != null && PollOptions.Exists(o => o.Chosen);
        public Visibility PollVisibility => HasPoll ? Visibility.Visible : Visibility.Collapsed;
        // a checklist shows like a poll: its items, a check mark on the done ones, no percentages
        public bool IsTodo { get; set; }
        public bool TodoOthersCanComplete { get; set; }
        public string PollSummary => IsTodo
            ? "Checklist, " + (PollOptions == null ? 0 : PollOptions.FindAll(o => o.Chosen).Count) + " of " + (PollOptions == null ? 0 : PollOptions.Count) + " done"
            : (PollQuiz ? "Quiz" : "Poll") + (PollClosed ? ", closed" : "") + ", " + PollTotal + (PollTotal == 1 ? " vote" : " votes");

        public void RefreshPoll()
        {
            if (PollOptions == null) return;
            bool show = !IsTodo && (PollClosed || PollVoted);
            foreach (var o in PollOptions)
            {
                o.ShowResults = show;
                o.Fill = BubbleForeground;
                o.Percent = PollTotal > 0 ? (int)Math.Round(o.Voters * 100.0 / PollTotal) : 0;
                o.Refresh();
            }
            OnPropertyChanged(nameof(PollSummary));
            OnPropertyChanged(nameof(PollOptions));
        }

        // Location or venue
        public bool HasGeo { get; set; }
        public double GeoLat { get; set; }
        public double GeoLong { get; set; }
        public string GeoTitle { get; set; }
        public string GeoAddress { get; set; }
        public Visibility GeoVisibility => HasGeo ? Visibility.Visible : Visibility.Collapsed;
        public string GeoText => string.IsNullOrEmpty(GeoAddress) ? GeoLat.ToString("0.00000", System.Globalization.CultureInfo.InvariantCulture) + ", " + GeoLong.ToString("0.00000", System.Globalization.CultureInfo.InvariantCulture) : GeoAddress;

        // Video or GIF (Telegram sends GIFs as silent MP4s): a preview picture that opens the player
        public bool IsVideo { get; set; }
        public bool IsGif { get; set; }
        public int VideoSeconds { get; set; }
        public string DocumentThumb { get; set; }   // preview size type, null if none
        // a GIF that plays in the chat once downloaded: a looping playback source over the
        // still preview, which stays underneath so the bubble keeps its size while the video starts
        private object _gifSource;
        public object GifSource
        {
            get { return _gifSource; }
            set { _gifSource = value; OnPropertyChanged(); OnPropertyChanged(nameof(GifVisibility)); OnPropertyChanged(nameof(PhotoVisibility)); OnPropertyChanged(nameof(VideoBadgeVisibility)); }
        }
        public Visibility GifVisibility => GifSource != null ? Visibility.Visible : Visibility.Collapsed;
        public Visibility StillVisibility => StickerFrame == null && !IsRound ? Visibility.Visible : Visibility.Collapsed;
        // a round video message: its preview in a circle; tap to play
        public bool IsRound { get; set; }
        public Visibility RoundVisibility => IsRound ? Visibility.Visible : Visibility.Collapsed;

        // an animated sticker's moving picture, and the player behind it (front-end object)
        private ImageSource _stickerFrame;
        public ImageSource StickerFrame
        {
            get { return _stickerFrame; }
            set { _stickerFrame = value; OnPropertyChanged(); OnPropertyChanged(nameof(StillVisibility)); OnPropertyChanged(nameof(StickerFrameVisibility)); OnPropertyChanged(nameof(HasPhoto)); OnPropertyChanged(nameof(PhotoVisibility)); }
        }
        public Visibility StickerFrameVisibility => StickerFrame != null ? Visibility.Visible : Visibility.Collapsed;
        public object StickerPlayer { get; set; }
        public string VideoBadge => IsGif ? "GIF" : (VideoSeconds / 60) + ":" + (VideoSeconds % 60).ToString("00");
        public Visibility VideoBadgeVisibility => IsVideo && PhotoImage != null && GifSource == null ? Visibility.Visible : Visibility.Collapsed;

        // Voice message (Opus in OGG); the play row replaces the file row
        public bool IsVoice { get; set; }
        public int VoiceSeconds { get; set; }
        public Visibility VoiceVisibility => IsVoice ? Visibility.Visible : Visibility.Collapsed;
        /// <summary>The first link in the message, for the shared links list.</summary>
        public string LinkLabel
        {
            get
            {
                if (!string.IsNullOrEmpty(LinkUrl)) return LinkUrl;
                string text = Text ?? "";
                if (Entities != null)
                    foreach (var e in Entities)
                    {
                        if (e.Kind == "textUrl" && !string.IsNullOrEmpty(e.Url)) return e.Url;
                        if (e.Kind == "url" && e.Offset >= 0 && e.Offset + e.Length <= text.Length) return text.Substring(e.Offset, e.Length);
                    }
                return text;
            }
        }
        public string VoiceText => "Voice message, " + (VoiceSeconds / 60) + ":" + (VoiceSeconds % 60).ToString("00");
        private bool _isPlaying;
        public bool IsPlaying
        {
            get { return _isPlaying; }
            set { _isPlaying = value; OnPropertyChanged(); OnPropertyChanged(nameof(PlayGlyph)); }
        }
        public string PlayGlyph => Glyphs.Map(IsPlaying ? "\uE71A" : "\uE768");   // Stop / Play
        public string DocumentSizeText => MetroTelegram.TL.TgApi.SizeText(DocumentSize);

        // Link preview
        public string LinkSite { get; set; }
        public string LinkTitle { get; set; }
        public string LinkDescription { get; set; }
        public string LinkUrl { get; set; }
        public bool HasLinkPreview => !string.IsNullOrEmpty(LinkTitle) || !string.IsNullOrEmpty(LinkDescription);
        public Visibility LinkVisibility => HasLinkPreview ? Visibility.Visible : Visibility.Collapsed;

        // bot buttons under the message (inline keyboard), and a reply keyboard it sets for the chat
        private List<BotButtonRow> _botRows;
        public List<BotButtonRow> BotRows
        {
            get { return _botRows; }
            set { _botRows = value; OnPropertyChanged(); OnPropertyChanged(nameof(BotRowsVisibility)); }
        }
        public Visibility BotRowsVisibility => _botRows != null && _botRows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        public BotKeyboard Keyboard { get; set; }
        // "via @bot" when an inline bot made the message
        public string ViaBot { get; set; }
        public long ViaBotId { get; set; }
        // a paid post: its price in Stars, and whether this account has bought it
        public long PaidStars { get; set; }
        // a translation shown in place of the text, and the original to switch back to
        public string OriginalText { get; set; }
        public List<MetroTelegram.TL.TextSpan> OriginalEntities { get; set; }
        public bool PaidUnlocked { get; set; }
        public bool IsPaidLocked => PaidStars > 0 && !PaidUnlocked;
        public long ViaBotAccessHash { get; set; }
        public Visibility ViaBotVisibility => string.IsNullOrEmpty(ViaBot) ? Visibility.Collapsed : Visibility.Visible;

        // a disappearing photo or video: the media to open (null once it's gone), and how long it shows
        public MessageItemViewModel SecretMedia { get; set; }
        public int SecretTtl { get; set; }
        // stickers and sized pictures keep their room while loading, so the chat doesn't jump when they arrive
        public bool HasPhoto => PhotoId != 0 || PhotoImage != null || GifSource != null || StickerFrame != null || IsSticker || Sized;
        public Visibility PhotoVisibility => HasPhoto ? Visibility.Visible : Visibility.Collapsed;

        private BitmapImage _photoImage;
        public BitmapImage PhotoImage
        {
            get { return _photoImage; }
            set
            {
                _photoImage = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasPhoto));
                OnPropertyChanged(nameof(PhotoVisibility));
                OnPropertyChanged(nameof(DocumentVisibility));
                OnPropertyChanged(nameof(VideoBadgeVisibility));
            }
        }

        private int _deliveryStatus = 1;
        public int DeliveryStatus
        {
            get { return _deliveryStatus; }
            set
            {
                _deliveryStatus = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusIcon));
                OnPropertyChanged(nameof(PendingVisibility));
                OnPropertyChanged(nameof(SentVisibility));
                OnPropertyChanged(nameof(ReadVisibility));
            }
        }

        // one check: sent, two checks: read, a clock: still sending
        public Visibility PendingVisibility => IsOutgoing && !IsService && DeliveryStatus == 0 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility SentVisibility => IsOutgoing && !IsService && DeliveryStatus == 1 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ReadVisibility => IsOutgoing && !IsService && DeliveryStatus == 2 ? Visibility.Visible : Visibility.Collapsed;

        public string StatusIcon
        {
            get
            {
                if (!IsOutgoing) return string.Empty;
                if (DeliveryStatus == 0) return "🕒";
                if (DeliveryStatus == 2) return "✔✔";
                return "✔";
            }
        }

        public Visibility StatusVisibility => (IsOutgoing && !IsService) ? Visibility.Visible : Visibility.Collapsed;

        private string _authorName;
        public string AuthorName
        {
            get { return _authorName; }
            set
            {
                _authorName = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(AuthorVisibility));
                OnPropertyChanged(nameof(PhotoMargin));
            }
        }

        public Visibility AuthorVisibility => (!IsOutgoing && !string.IsNullOrEmpty(AuthorName) && !IsService && !GroupAfterFirst && !SameAuthorAbove) ? Visibility.Visible : Visibility.Collapsed;

        // The sender's picture beside incoming messages in groups (on the last of a run from one person)
        public long AuthorAccessHash { get; set; }
        public long AuthorPhotoId { get; set; }
        public string AuthorInitials { get; set; }
        public Windows.UI.Xaml.Media.Brush AuthorBrush => PeerColors.Avatar(FromId);
        public Windows.UI.Xaml.Media.Brush AuthorNameBrush => PeerColors.Name(FromId);
        private BitmapImage _authorImage;
        public BitmapImage AuthorImage
        {
            get { return _authorImage; }
            set { _authorImage = value; OnPropertyChanged(); OnPropertyChanged(nameof(AuthorImageVisibility)); }
        }
        public Visibility AuthorImageVisibility => AuthorImage != null ? Visibility.Visible : Visibility.Collapsed;
        private bool _avatarSlot, _showAvatar;
        public bool AvatarSlot   // incoming in a group: keep the column so bubbles line up
        {
            get { return _avatarSlot; }
            set { if (_avatarSlot == value) return; _avatarSlot = value; OnPropertyChanged(nameof(AvatarSlotVisibility)); }
        }
        public bool ShowAvatar
        {
            get { return _showAvatar; }
            set { if (_showAvatar == value) return; _showAvatar = value; OnPropertyChanged(nameof(AvatarVisibility)); }
        }
        public Visibility AvatarSlotVisibility => AvatarSlot ? Visibility.Visible : Visibility.Collapsed;
        public Visibility AvatarVisibility => ShowAvatar ? Visibility.Visible : Visibility.Collapsed;

        // the message above is from the same person: no second name line
        private bool _sameAuthorAbove;
        public bool SameAuthorAbove
        {
            get { return _sameAuthorAbove; }
            set { if (_sameAuthorAbove == value) return; _sameAuthorAbove = value; OnPropertyChanged(nameof(AuthorVisibility)); OnPropertyChanged(nameof(PhotoMargin)); }
        }

        // Album: messages sharing a grouped_id sit close together with one author line
        public long GroupedId { get; set; }
        public int TopicId { get; set; }   // forum topic, 0 outside forums
        private bool _groupAfterFirst, _groupBeforeLast;
        public bool GroupAfterFirst
        {
            get { return _groupAfterFirst; }
            set { if (_groupAfterFirst == value) return; _groupAfterFirst = value; OnPropertyChanged(nameof(AuthorVisibility)); OnPropertyChanged(nameof(PhotoMargin)); }
        }
        public bool GroupBeforeLast
        {
            get { return _groupBeforeLast; }
            set { if (_groupBeforeLast == value) return; _groupBeforeLast = value; OnPropertyChanged(nameof(BubbleMargin)); }
        }

        private string _text;
        public string Text
        {
            get { return _text; }
            set { _text = value; OnPropertyChanged(); }
        }

        private DateTime _date;
        public DateTime Date
        {
            get { return _date; }
            set
            {
                _date = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(FormattedTime));
            }
        }

        public string FormattedTime => (IsEdited ? "edited " : "") + (Date > new DateTime(2015, 1, 1) ? Date.ToString("t") : string.Empty);

        private bool _isOutgoing;
        public bool IsOutgoing
        {
            get { return _isOutgoing; }
            set
            {
                _isOutgoing = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(BubbleAlignment));
                OnPropertyChanged(nameof(BubbleMargin));
                OnPropertyChanged(nameof(BubbleBackground));
                OnPropertyChanged(nameof(BubbleForeground));
                OnPropertyChanged(nameof(AuthorVisibility));
                OnPropertyChanged(nameof(StatusVisibility));
            }
        }

        public HorizontalAlignment BubbleAlignment => IsSponsored ? HorizontalAlignment.Stretch : IsOutgoing ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        public Thickness BubbleMargin => IsOutgoing ? new Thickness(48, 0, 0, GroupBeforeLast ? 2 : 10) : new Thickness(0, 0, 48, GroupBeforeLast ? 2 : 10);

        // stickers, and photos or videos with no caption, show without a bubble
        public bool IsBare => IsSticker || (string.IsNullOrEmpty(Text) && (PhotoId != 0 || (IsVideo && !IsVoice))
            && !HasGeo && PollId == 0 && string.IsNullOrEmpty(LinkUrl));
        public Thickness BubblePadding => IsBare ? new Thickness(0) : new Thickness(10, 6, 10, 6);

        public Brush BubbleBackground
        {
            get
            {
                // stickers float on the chat background, with no bubble behind them
                if (IsBare) return new SolidColorBrush(Colors.Transparent);
                if (IsOutgoing)
                    return (Brush)Application.Current.Resources[ThemeKeys.AccentBrush];

                return (Brush)Application.Current.Resources[ThemeKeys.ChromeBrush];
            }
        }

        // Text on the accent-colored outgoing bubble is always white; incoming text follows the theme.
        public Brush BubbleForeground
        {
            get
            {
                if (IsOutgoing && !IsBare)
                    return new SolidColorBrush(Colors.White);

                return (Brush)Application.Current.Resources[ThemeKeys.ForegroundBrush];
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    /// <summary>Icon font code points. Fronts with another icon font (Windows Phone 8.1) set Map.</summary>
    public static class Glyphs
    {
        public static Func<string, string> Map = g => g;
    }

    /// <summary>One bot button. Kind says what a tap does.</summary>
    public class BotButton
    {
        public string Text { get; set; }
        // inline: callback, url, login, webview, switch, game, buy, profile, copy, disabled, password
        // reply keyboard: text, phone, location, poll, peer, webview
        public string Kind { get; set; }
        public byte[] Data { get; set; }
        public string Url { get; set; }
        public string Query { get; set; }
        public bool SamePeer { get; set; }
        public long UserId { get; set; }
        public MessageItemViewModel Owner { get; set; }

        // a small mark in the corner: links open outside, the rest act in place
        public string Glyph
        {
            get
            {
                switch (Kind)
                {
                    case "url": case "login": return Glyphs.Map("\uE8A7");
                    case "webview": return Glyphs.Map("\uE774");
                    case "switch": return Glyphs.Map("\uE97A");
                    case "copy": return Glyphs.Map("\uE8C8");
                    case "phone": return Glyphs.Map("\uE717");
                    case "location": return Glyphs.Map("\uE707");
                    default: return "";
                }
            }
        }
        public Visibility GlyphVisibility => Glyph.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        public double Opacity => Kind == "disabled" ? 0.5 : 1.0;
    }

    public class BotButtonRow
    {
        public List<BotButton> Buttons { get; set; }
    }

    /// <summary>A reply keyboard a bot shows instead of (or above) the text box.</summary>
    public class BotKeyboard
    {
        public List<BotButtonRow> Rows { get; set; }
        public bool Hide { get; set; }        // replyKeyboardHide: take any keyboard away
        public bool ForceReply { get; set; }  // the bot asks for an answer to this message
        public bool SingleUse { get; set; }
        public bool Persistent { get; set; }
        public string Placeholder { get; set; }
    }

    public class ChatViewModel : INotifyPropertyChanged
    {
        public long PeerId { get; set; }
        public long AccessHash { get; set; }
        public int PeerType { get; set; }
        public string Title { get; set; }
        public int ReadOutboxMaxId { get; set; }

        public ObservableCollection<MessageItemViewModel> Messages { get; set; }

        public ChatViewModel()
        {
            Messages = new ObservableCollection<MessageItemViewModel>();
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    /// <summary>System theme brush names, which differ between Windows Phone 8.1 and Windows 10.</summary>
    internal static class ThemeKeys
    {
#if WINDOWS_UWP || WINDOWS_PHONE_APP
        public const string AccentBrush = "SystemControlBackgroundAccentBrush";
        public const string ChromeBrush = "SystemControlBackgroundChromeMediumBrush";
        public const string ForegroundBrush = "SystemControlForegroundBaseHighBrush";
#else
        public const string AccentBrush = "PhoneAccentBrush";
        public const string ChromeBrush = "PhoneChromeBrush";
        public const string ForegroundBrush = "PhoneForegroundBrush";
#endif
    }
}
