// Channels you can only read (mute, gift and search in place of the text box), and the pinned
// message bar at the top of a chat.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace RetroTel
{
    public sealed partial class ChatPage
    {
        bool _readOnlyChannel, _muted;
        List<MessageItemViewModel> _pinned = new List<MessageItemViewModel>();
        int _pinnedIndex;

        /// <summary>Runs after the history loads: the channel bar and the pinned message.</summary>
        async Task LoadChatExtrasAsync()
        {
            ChannelBar.Visibility = Visibility.Collapsed;
            _readOnlyChannel = false;
            if (_topicId == 0 && TgApi.IsChannelPeer(_chat.PeerType, _chat.AccessHash))
            {
                try
                {
                    var rights = await Messages.ChannelRightsAsync(_chat.PeerId, _chat.AccessHash);
                    _readOnlyChannel = rights[0] && !rights[1];
                    if (_readOnlyChannel)
                    {
                        _muted = await Messages.IsMutedAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType);
                        ShowMute();
                        ChannelBar.Visibility = Visibility.Visible;
                    }
                }
                catch { /* keep the text box; Telegram refuses a post anyway */ }
            }
            await LoadPinnedAsync();
        }

        void ShowMute()
        {
            ChannelMuteIcon.Glyph = Ui.Glyph(_muted ? "\uE767" : "\uE74F");
            ChannelMuteText.Text = _muted ? "Unmute" : "Mute";
        }

        async void ChannelMute_Click(object sender, RoutedEventArgs e)
        {
            bool mute = !_muted;
            try
            {
                await TgSession.EnsureConnectedAsync();
                await Messages.SetMutedAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, mute);
                _muted = mute;
                ShowMute();
                var row = MainPage.Model.Dialogs.FirstOrDefault(d => Math.Abs(d.Id) == Math.Abs(_chat.PeerId));
                if (row != null) row.IsMuted = mute;
            }
            catch (Exception ex) { await Ui.ErrorAsync(mute ? "Couldn't mute the channel." : "Couldn't unmute the channel.", ex); }
        }

        void ChannelSearch_Click(object sender, RoutedEventArgs e)
        {
            SearchBar.Visibility = Visibility.Visible;
            SearchBox.Focus(FocusState.Programmatic);
        }

        async void ChannelGift_Click(object sender, RoutedEventArgs e)
        {
            await SendGiftAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, _chat.Title);
        }

        /// <summary>Pick a gift, pay for it with Stars, and send it.</summary>
        internal static async Task SendGiftAsync(long peerId, long accessHash, int peerType, string name)
        {
            List<GiftItem> catalog;
            long balance = -1;
            var stars = new StarsService(TgSession.RpcEngine);
            try
            {
                await TgSession.EnsureConnectedAsync();
                catalog = (await stars.GetGiftCatalogAsync()).Where(g => !g.Unavailable).ToList();
                try { balance = (await stars.GetStatusAsync()).Balance; } catch { }
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't load the gifts.", ex); return; }
            if (catalog.Count == 0) { await Ui.AlertAsync("Telegram has no gifts to send right now.", "Gifts"); return; }

            var list = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 260 };
            foreach (var g in catalog)
                list.Items.Add(new ListViewItem { Content = g.Title + ", " + g.Stars + " Stars", Tag = g });
            var message = new TextBox { Header = "Message (optional)", Margin = new Thickness(0, 8, 0, 0), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
            var hide = new CheckBox { Content = "Hide my name" };
            var panel = new StackPanel();
            if (balance >= 0) panel.Children.Add(new TextBlock { Text = "You have " + balance + " Stars.", Opacity = 0.7, Margin = new Thickness(0, 0, 0, 8) });
            panel.Children.Add(list);
            panel.Children.Add(message);
            panel.Children.Add(hide);
            var dialog = new ContentDialog
            {
                Title = "Send a gift to " + name, Content = new ScrollViewer { Content = panel, MaxHeight = 460 },
                PrimaryButtonText = "Send", SecondaryButtonText = "Cancel", IsPrimaryButtonEnabled = false
            };
            list.SelectionChanged += (s, a) => dialog.IsPrimaryButtonEnabled = list.SelectedItem != null;
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var gift = (GiftItem)((ListViewItem)list.SelectedItem).Tag;
            if (balance >= 0 && balance < gift.Stars)
            {
                await Ui.AlertAsync("This gift costs " + gift.Stars + " Stars and you have " + balance + ". You can buy Stars in Settings.", "Not enough Stars");
                return;
            }
            if (!await Ui.ConfirmAsync("Pay " + gift.Stars + " Stars for " + gift.Title + "?", "Send gift", "Pay")) return;
            try
            {
                await stars.SendGiftAsync(peerId, accessHash, peerType, gift.Id, (message.Text ?? "").Trim(), hide.IsChecked == true);
                await Ui.AlertAsync("Your gift is on its way.", "Gift sent");
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't send the gift.", ex); }
        }

        // ---------------- pinned messages ----------------

        async Task LoadPinnedAsync()
        {
            try
            {
                _pinned = _topicId != 0 ? new List<MessageItemViewModel>() : await Messages.GetPinnedAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType);
            }
            catch { _pinned = new List<MessageItemViewModel>(); }
            _pinnedIndex = 0;
            ShowPinned();
        }

        void ShowPinned()
        {
            if (_pinned.Count == 0) { PinnedBar.Visibility = Visibility.Collapsed; return; }
            if (_pinnedIndex >= _pinned.Count) _pinnedIndex = 0;
            var m = _pinned[_pinnedIndex];
            PinnedTitle.Text = _pinned.Count > 1 ? "Pinned message " + (_pinned.Count - _pinnedIndex) + " of " + _pinned.Count : "Pinned message";
            string text = (m.Text ?? "").Replace('\n', ' ');
            PinnedText.Text = text.Length > 0 ? text : m.PhotoId != 0 ? "Photo" : m.IsVideo ? "Video" : m.HasDocument ? (m.DocumentName ?? "File") : "Message";
            PinnedBar.Visibility = Visibility.Visible;
        }

        async void PinnedBar_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (_pinned.Count == 0) return;
            var target = _pinned[_pinnedIndex];
            _pinnedIndex = (_pinnedIndex + 1) % _pinned.Count;   // the next tap goes one older, like Telegram
            ShowPinned();
            await JumpToAsync((int)target.Id);
        }

        async Task JumpToAsync(int id)
        {
            var loaded = _chat.Messages.FirstOrDefault(m => m.Id == id);
            if (loaded == null)
            {
                try
                {
                    SetBusy(true);
                    await TgSession.EnsureConnectedAsync();
                    var around = await Messages.GetHistoryAroundAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, id);
                    _chat.Messages.Clear();
                    foreach (var m in around) _chat.Messages.Add(m);
                    RegroupAlbums();
                    LatestButton.Visibility = Visibility.Visible;
                    loaded = _chat.Messages.FirstOrDefault(m => m.Id == id);
                    var media = new MediaService(TgSession.RpcEngine);
                    var pics = around.Where(x => x.PhotoId != 0 || x.DocumentThumb != null || x.IsSticker || x.IsGif).ToList();
                    SetBusy(false);
                    if (loaded != null) MessagesList.ScrollIntoView(loaded, ScrollIntoViewAlignment.Leading);
                    foreach (var m in pics) await LoadPhotoAsync(media, m);
                    return;
                }
                catch (Exception ex) { await Ui.ErrorAsync("Couldn't open the pinned message.", ex); return; }
                finally { SetBusy(false); }
            }
            MessagesList.ScrollIntoView(loaded, ScrollIntoViewAlignment.Leading);
        }

        async void Latest_Click(object sender, RoutedEventArgs e)
        {
            LatestButton.Visibility = Visibility.Collapsed;
            await LoadHistoryAsync();
        }
    }
}
