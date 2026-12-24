// A secret chat (see Core/TL/SecretChats.cs): text messages, a self-destruct timer, the
// encryption key to compare, and ending the chat.
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using MetroTelegram;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace RetroTel
{
    public sealed partial class SecretChatPage : Page
    {
        SecretChat _chat;
        readonly ObservableCollection<MessageItemViewModel> _items = new ObservableCollection<MessageItemViewModel>();
        readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly DispatcherTimer _typingReset = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        DateTime _lastTypingSent = DateTime.MinValue;

        public SecretChatPage()
        {
            InitializeComponent();
            MessagesList.ItemsSource = _items;
            // disappearing messages go when their time is up
            _tick.Tick += (s, e) => { if (_chat != null && SecretChats.RemoveExpired(_chat)) Fill(); };
            _typingReset.Tick += (s, e) => { _typingReset.Stop(); ShowSubtitle(); };
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _chat = SecretChats.Find(e.Parameter is int ? (int)e.Parameter : 0);
            if (_chat == null) { if (Frame.CanGoBack) Frame.GoBack(); return; }
            TitleText.Text = _chat.Title;
            SecretChats.Changed += OnChanged;
            SecretChats.Typing += OnTyping;
            // nobody takes screenshots of a secret chat
            Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().IsScreenCaptureEnabled = false;
            Fill();
            _tick.Start();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            SecretChats.Changed -= OnChanged;
            SecretChats.Typing -= OnTyping;
            _tick.Stop();
            Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().IsScreenCaptureEnabled = true;
            base.OnNavigatedFrom(e);
        }

        void OnChanged(object sender, SecretChatEventArgs e)
        {
            if (e.Chat != _chat) return;
            var u = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, Fill);
        }

        void OnTyping(object sender, SecretChatEventArgs e)
        {
            if (e.Chat != _chat) return;
            var u = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => { SubtitleText.Text = "typing..."; _typingReset.Start(); });
        }

        void ShowSubtitle()
        {
            SubtitleText.Text = _chat.State == 0 ? "Waiting for " + _chat.Title + " to come online"
                : _chat.State == 2 ? "Secret chat ended"
                : _chat.Ttl > 0 ? "Secret chat, messages disappear after " + SecretChats.TimerText(_chat.Ttl)
                : "Secret chat, end-to-end encrypted";
        }

        void Fill()
        {
            ShowSubtitle();
            ComposeBox.IsEnabled = SendButton.IsEnabled = _chat.State == 1;
            _items.Clear();
            foreach (var m in _chat.Messages.ToList())
                _items.Add(new MessageItemViewModel
                {
                    Id = m.RandomId, Text = m.Text, IsOutgoing = m.Out, IsService = m.IsService,
                    Date = TgApi.FromUnix(m.Date), DeliveryStatus = m.Read ? 2 : 1,
                });
            if (_items.Count > 0) MessagesList.ScrollIntoView(_items[_items.Count - 1]);
            var u = SecretChats.MarkReadAsync(_chat);
        }

        async void Send_Click(object sender, RoutedEventArgs e)
        {
            string text = (ComposeBox.Text ?? "").Trim();
            if (text.Length == 0 || _chat.State != 1) return;
            ComposeBox.Text = "";
            SendButton.IsEnabled = false;
            try { await SecretChats.SendTextAsync(_chat, text); }
            catch (Exception ex)
            {
                ComposeBox.Text = text;
                TgSession.Disconnect();
                await Ui.ErrorAsync("Couldn't send the message.", ex, "Not sent");
            }
            finally { SendButton.IsEnabled = _chat.State == 1; }
        }

        void ComposeBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_chat.State != 1 || string.IsNullOrEmpty(ComposeBox.Text) || (DateTime.Now - _lastTypingSent).TotalSeconds < 5) return;
            _lastTypingSent = DateTime.Now;
            var u = SecretChats.SendTypingAsync(_chat);
        }

        void Message_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            var element = sender as FrameworkElement;
            var vm = element != null ? element.DataContext as MessageItemViewModel : null;
            if (vm == null) return;
            e.Handled = true;
            var m = _chat.Messages.FirstOrDefault(x => x.RandomId == vm.Id);
            if (m == null) return;
            var menu = new MenuFlyout();
            var copy = new MenuFlyoutItem { Text = "Copy" };
            copy.Click += (s, a) =>
            {
                var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
                data.SetText(m.Text ?? "");
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
            };
            menu.Items.Add(copy);
            var delete = new MenuFlyoutItem { Text = "Delete for both of us" };
            delete.Click += async (s, a) =>
            {
                try { await SecretChats.DeleteMessageAsync(_chat, m); }
                catch (Exception ex) { await Ui.ErrorAsync("Couldn't delete the message.", ex); }
            };
            menu.Items.Add(delete);
            menu.ShowAt(element, e.GetPosition(element));
        }

        void More_Click(object sender, RoutedEventArgs e)
        {
            var menu = new MenuFlyout();
            if (_chat.State == 1)
            {
                var timer = new MenuFlyoutSubItem { Text = "Self-destruct timer" };
                foreach (var t in new[] { 0, 5, 30, 60, 3600, 86400, 604800 })
                {
                    int ttl = t;
                    var item = new ToggleMenuFlyoutItem { Text = ttl == 0 ? "Off" : SecretChats.TimerText(ttl), IsChecked = _chat.Ttl == ttl };
                    item.Click += async (s, a) =>
                    {
                        try { await SecretChats.SetTimerAsync(_chat, ttl); }
                        catch (Exception ex) { await Ui.ErrorAsync("Couldn't change the timer.", ex); }
                    };
                    timer.Items.Add(item);
                }
                menu.Items.Add(timer);
                var key = new MenuFlyoutItem { Text = "Encryption key" };
                key.Click += async (s, a) => await Ui.AlertAsync(
                    "If this matches the key on " + _chat.Title + "'s phone, nobody can read this chat but the two of you.\n\n" + KeyText(), "Encryption key");
                menu.Items.Add(key);
            }
            var end = new MenuFlyoutItem { Text = _chat.State == 2 ? "Delete chat" : "End secret chat" };
            end.Click += async (s, a) =>
            {
                if (!await Ui.ConfirmAsync("End this secret chat and delete its messages on both phones?", "End secret chat", "End")) return;
                await SecretChats.DiscardAsync(_chat);
                if (Frame.CanGoBack) Frame.GoBack();
            };
            menu.Items.Add(end);
            menu.ShowAt((FrameworkElement)sender);
        }

        // the start of the key's SHA-1 and SHA-256 hashes, as Telegram's apps show it
        string KeyText()
        {
            if (_chat.Key == null) return "";
            byte[] h1, h2;
            using (var sha1 = MetroTelegram.Crypto.Hashes.Sha1()) h1 = sha1.ComputeHash(_chat.Key);
            using (var sha256 = MetroTelegram.Crypto.Hashes.Sha256()) h2 = sha256.ComputeHash(_chat.Key);
            var bytes = h1.Take(16).Concat(h2.Take(20)).ToArray();
            var sb = new StringBuilder();
            for (int i = 0; i < bytes.Length; i++)
            {
                sb.Append(bytes[i].ToString("x2"));
                sb.Append(i % 8 == 7 ? "\n" : i % 2 == 1 ? " " : "");
            }
            return sb.ToString().Trim();
        }
    }
}
