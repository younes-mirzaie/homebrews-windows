// The check for new messages while RetroTel is closed, on Windows 10. Telegram's push service
// (WNS) is only for Store apps, so Windows runs this every 15 minutes in the app's own process
// (OnBackgroundActivated): connect, read the chat list, and show one notification per chat that
// has new unread messages since the last check. Muted chats stay quiet.
using System;
using System.Linq;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.TL;
using Windows.ApplicationModel.Background;
using Windows.Data.Xml.Dom;
using Windows.Storage;
using Windows.UI.Notifications;

namespace RetroTel
{
    static class BackgroundCheck
    {
        const string TaskName = "RetroTelMessageCheck";
        const string LastSeenKey = "bg.lastSeenUnix";

        public static async void Schedule()
        {
#if WINDOWS_PHONE_APP
            // Windows Phone 8.1 runs background tasks only from a separate component: not yet
            await Task.Yield();
            return;
#endif
            try
            {
                if (BackgroundTaskRegistration.AllTasks.Values.Any(t => t.Name == TaskName)) return;
                var access = await BackgroundExecutionManager.RequestAccessAsync();
#if WINDOWS_PHONE_APP
                if (access == BackgroundAccessStatus.Denied || access == BackgroundAccessStatus.Unspecified)
#else
                if (access == BackgroundAccessStatus.Denied || access == BackgroundAccessStatus.DeniedByUser ||
                    access == BackgroundAccessStatus.DeniedBySystemPolicy)
#endif
                    return;   // the user turned background apps off for RetroTel
                var b = new BackgroundTaskBuilder { Name = TaskName };   // no entry point: runs in this process
                b.SetTrigger(new TimeTrigger(15, false));
                b.AddCondition(new SystemCondition(SystemConditionType.InternetAvailable));
                b.Register();
                // don't announce what's already unread when the check starts
                ApplicationData.Current.LocalSettings.Values[LastSeenKey] = NowUnix();
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("background check not scheduled: " + ex.Message); }
        }

        public static void Cancel()
        {
            foreach (var t in BackgroundTaskRegistration.AllTasks.Values)
                if (t.Name == TaskName) t.Unregister(true);
        }

        public static async Task RunAsync()
        {
            // the app on screen gets messages live; it's connected only while visible
            if (TgSession.Transport != null && TgSession.Transport.IsConnected) return;
            if (TgSession.Storage == null) TgSession.Init();
            if (TgSession.Storage == null || !TgSession.Storage.IsAuthorized) return;

            var settings = ApplicationData.Current.LocalSettings.Values;
            long lastSeen = settings.ContainsKey(LastSeenKey) ? Convert.ToInt64(settings[LastSeenKey]) : NowUnix();
            long newest = lastSeen;
            try
            {
                await TgSession.EnsureConnectedAsync();
                var chats = await new DialogsService(TgSession.RpcEngine).GetDialogsAsync(30);
                var notifier = ToastNotificationManager.CreateToastNotifier();
                foreach (var c in chats)
                {
                    long when = ToUnix(c.Date);
                    if (when > newest) newest = when;
                    if (c.UnreadCount <= 0 || c.IsMuted || when <= lastSeen) continue;
                    string body = c.UnreadCount > 1
                        ? string.Format("{0} new messages. {1}", c.UnreadCount, c.LastMessage)
                        : c.LastMessage;
                    notifier.Show(new ToastNotification(Toast(c.Title, body)) { Tag = "chat" + Math.Abs(c.Id) });
                }
                settings[LastSeenKey] = newest;
            }
            finally
            {
                TgSession.Disconnect();
            }
        }

        static XmlDocument Toast(string title, string body)
        {
            var xml = ToastNotificationManager.GetTemplateContent(ToastTemplateType.ToastText02);
            var texts = xml.GetElementsByTagName("text");
            texts[0].AppendChild(xml.CreateTextNode(title ?? "RetroTel"));
            texts[1].AppendChild(xml.CreateTextNode(body ?? ""));
            return xml;
        }

        static long NowUnix() { return ToUnix(DateTime.UtcNow); }

        static long ToUnix(DateTime t)
        {
            return (long)(t.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }
    }
}
