// Keeps the chat list current while the app runs: new messages move their chat up, pins and
// archive changes (here or on another device) put rows where Telegram has them.
using System;
using System.Linq;
using MetroTelegram;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;
using Windows.ApplicationModel.Core;
using Windows.UI.Core;
using Windows.UI.Xaml;

namespace RetroTel
{
    public sealed partial class MainPage
    {
        static MainPage _current;
        static bool _listening;
        DispatcherTimer _reload;
        bool _reloadOnReturn;

        /// <summary>Called once from the constructor: the list listens for the whole time the app runs.</summary>
        void StartListening()
        {
            _current = this;
            if (_listening) return;
            _listening = true;
            TgSession.MessageReceived += (s, e) => OnUiThread(() => OnListMessage(e));
            UpdatesService.DialogsChanged += (s, e) => OnUiThread(ListChanged);
            UpdatesService.InboxRead += (s, e) => OnUiThread(() =>
            {
                MetroTelegram.Services.CrashLog.Mark("list: read");
                long id = Math.Abs(e.PeerId);
                var row = Model.Dialogs.FirstOrDefault(d => d.SpecialRow == 0 && Math.Abs(d.Id) == id);
                if (row != null) row.UnreadCount = Math.Max(0, e.StillUnread);
            });
        }

        static void OnUiThread(Action action)
        {
            var u = CoreApplication.MainView.CoreWindow.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => action());
        }

        /// <summary>A new message: its chat shows it and moves up (under the pinned ones); unknown chats reload the list.</summary>
        static void OnListMessage(IncomingMessageEventArgs e)
        {
            MetroTelegram.Services.CrashLog.Mark("list: message");
            long id = Math.Abs(e.PeerId);
            var row = Model.Dialogs.FirstOrDefault(d => d.SpecialRow == 0 && Math.Abs(d.Id) == id);
            if (row == null) { ListChanged(); return; }
            string text = !string.IsNullOrEmpty(e.Text) ? e.Text : e.MediaDescription ?? "";
            row.LastMessage = e.IsOut ? "You: " + text : text;
            if (e.Date > row.Date) row.Date = e.Date;
            if (!e.IsOut && ChatPage.OpenChatId != id) row.UnreadCount++;
            Model.Reorder();
        }

        /// <summary>Something changed the list (pin, archive, leave, another device): reload it from Telegram soon.</summary>
        public static void ListChanged()
        {
            MetroTelegram.Services.CrashLog.Mark("list: changed");
            var page = _current;
            if (page == null) return;
            if (page._reload == null)
            {
                page._reload = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                page._reload.Tick += async (s, e) =>
                {
                    page._reload.Stop();
                    // off screen (a chat is open full screen): the list reloads when it comes back
                    if (page.Frame == null || page.Frame.Content != page) { page._reloadOnReturn = true; return; }
                    await page.LoadAsync(true);
                    page.ReselectOpenChat();
                };
            }
            // several changes in a row reload once
            page._reload.Stop();
            page._reload.Start();
        }
    }
}
