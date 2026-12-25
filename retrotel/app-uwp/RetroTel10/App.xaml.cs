// RetroTel for Windows 10 (UWP). The Telegram code (MTProto 2.0, login, chats, messages, photos)
// is the shared core of the Windows Phone 8.1 app, linked from ..\..\app\MetroTelegram. This
// project adds the Windows 10 pages. One frame holds the pages; Back goes back a page, then
// leaves the app.
using System;
using System.Linq;
using MetroTelegram;
using MetroTelegram.Services;
using MetroTelegram.TL;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RetroTel
{
    sealed partial class App : Application
    {
        public App()
        {
            InitializeComponent();
#if WINDOWS_PHONE_APP
            MetroTelegram.ViewModels.Glyphs.Map = Ui.Glyph;
#endif
            UnhandledException += (s, e) =>
            {
                // keep the app alive on a stray async failure, and say what happened
                e.Handled = true;
                CrashLog.Write("unhandled", e.Exception);
                // this can arrive off the UI thread: show the message on it
                var dispatcher = Windows.ApplicationModel.Core.CoreApplication.MainView.CoreWindow.Dispatcher;
                var unused = dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, async () =>
                {
                    try { await Ui.AlertAsync("Something went wrong in RetroTel. Go back and try again. If it keeps happening, close RetroTel and open it again."); }
                    catch { }
                });
            };
            // the connection doesn't survive being suspended; pages reconnect when they need it
            Suspending += (s, e) => TgSession.Disconnect();
            // back on screen: reconnect so new messages arrive again
            Resuming += async (s, e) =>
            {
                if (TgSession.Storage == null || !TgSession.Storage.IsAuthorized) return;
                try { await TgSession.EnsureConnectedAsync(); }
                catch (Exception ex) { CrashLog.Note("reconnect", ex); }   // pages retry when they need Telegram
                var main = (Window.Current.Content as Frame)?.Content as MainPage;
                if (main != null) main.RefreshOnResume();
            };
        }

        // pictures and the last chat list and histories, kept in the local cache folder (Windows may
        // clear it when space runs low). Trimmed to about 100 MB, oldest first.
        static void SetUpCache()
        {
            string dir = System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalCacheFolder.Path, "tg");
            try { System.IO.Directory.CreateDirectory(dir); } catch { return; }
            Func<string, string> path = key =>
            {
                var chars = key.ToCharArray();
                for (int i = 0; i < chars.Length; i++) if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '_' && chars[i] != '-') chars[i] = '_';
                return System.IO.Path.Combine(dir, new string(chars));
            };
            LocalCache.Read = key => { string p = path(key); return System.IO.File.Exists(p) ? System.IO.File.ReadAllBytes(p) : null; };
            LocalCache.Write = (key, bytes) => System.IO.File.WriteAllBytes(path(key), bytes);
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var files = new System.IO.DirectoryInfo(dir).GetFiles().OrderBy(f => f.LastWriteTimeUtc).ToList();
                    long total = files.Sum(f => f.Length);
                    foreach (var f in files)
                    {
                        if (total < 100L * 1024 * 1024) break;
                        total -= f.Length;
                        try { f.Delete(); } catch { }
                    }
                }
                catch { }
            });
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            var frame = Window.Current.Content as Frame;
            if (frame == null)
            {
                frame = new Frame();
                Window.Current.Content = frame;
                TitleBar.SetUp(frame);
#if !WINDOWS_PHONE_APP
                Accent.Apply();
#endif
                ApplyTheme();
#if WINDOWS_PHONE_APP
                // the phone's Back key: a page's own back first (close a panel), then the page before
                Windows.Phone.UI.Input.HardwareButtons.BackPressed += (s, a) =>
                {
                    var page = frame.Content as IBackHandler;
                    if (page != null && page.HandleBack()) { a.Handled = true; return; }
                    if (!frame.CanGoBack) return;   // leave the app
                    a.Handled = true;
                    frame.GoBack();
                };
#else
                SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) =>
                {
                    var page = frame.Content as IBackHandler;
                    if (!a.Handled && page != null && page.HandleBack()) { a.Handled = true; return; }
                    if (a.Handled || !frame.CanGoBack) return;
                    a.Handled = true;
                    frame.GoBack();
                };
                frame.Navigated += (s, a) =>
                {
                    CrashLog.Mark("page " + (a.SourcePageType != null ? a.SourcePageType.Name : "?"));
                    var main = frame.Content as MainPage;
                    if (main != null) { main.ShowBackButton(); return; }   // it knows about its right pane
                    SystemNavigationManager.GetForCurrentView().AppViewBackButtonVisibility =
                        frame.CanGoBack ? AppViewBackButtonVisibility.Visible : AppViewBackButtonVisibility.Collapsed;
                    TitleBar.PlaceCaption();
                };
#endif
            }
            if (frame.Content == null)
            {
                SecretChats.ReadFile = name =>
                {
                    string path = System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, name);
                    return System.IO.File.Exists(path) ? System.IO.File.ReadAllBytes(path) : null;
                };
                SecretChats.WriteFile = (name, data) =>
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, name), data);
                SecretChats.Attach();
                SetUpCache();
                try { TgSession.Init(); }
                catch (Exception ex) { CrashLog.Write("session init", ex); }
                bool signedIn = TgSession.Storage != null && TgSession.Storage.IsAuthorized;
                frame.Navigate(signedIn ? typeof(MainPage) : typeof(SignInPage));
                if (signedIn) BackgroundCheck.Schedule();
            }
#if !WINDOWS_PHONE_APP
            if (e.PrelaunchActivated) return;
#endif
            Window.Current.Activate();
        }

#if WINDOWS_PHONE_APP
        /// <summary>Windows Phone 8.1 file pickers close the app's view and come back here.</summary>
        protected override void OnActivated(IActivatedEventArgs args)
        {
            base.OnActivated(args);
            Pickers.Continue(args);
        }
#else
        /// <summary>Windows runs the 15-minute message check here, in the app's own process.</summary>
        protected override async void OnBackgroundActivated(BackgroundActivatedEventArgs args)
        {
            var deferral = args.TaskInstance.GetDeferral();
            try { await BackgroundCheck.RunAsync(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("background check stopped: " + ex.Message); }
            finally { deferral.Complete(); }
        }
#endif

        /// <summary>The window's frame. Full-screen pages (photos, videos, Mini Apps) open here, also from the right pane.</summary>
        public static Frame Root { get { return Window.Current.Content as Frame; } }

        /// <summary>After signing in or out: open that page and forget the pages before it.</summary>
        public static void StartOver(Type page)
        {
            var frame = Window.Current.Content as Frame;
            if (frame == null) return;
            frame.Navigate(page);
            frame.BackStack.Clear();
            if (page == typeof(MainPage)) BackgroundCheck.Schedule(); else BackgroundCheck.Cancel();
#if !WINDOWS_PHONE_APP
            SystemNavigationManager.GetForCurrentView().AppViewBackButtonVisibility = AppViewBackButtonVisibility.Collapsed;
#endif
        }
    
        // ---------------- theme: the Windows setting, or always light or dark ----------------

        public const string ThemeKey = "theme";   // "", "light" or "dark"

        public static string ThemeChoice
        {
            get { return Windows.Storage.ApplicationData.Current.LocalSettings.Values[ThemeKey] as string ?? ""; }
            set { Windows.Storage.ApplicationData.Current.LocalSettings.Values[ThemeKey] = value ?? ""; ApplyTheme(); }
        }

        public static void ApplyTheme()
        {
            var root = Window.Current.Content as FrameworkElement;
            if (root == null) return;
            string choice = ThemeChoice;
            root.RequestedTheme = choice == "light" ? ElementTheme.Light : choice == "dark" ? ElementTheme.Dark : ElementTheme.Default;
            MetroTelegram.ViewModels.PeerColors.Dark = choice == "dark" || (choice == "" && Application.Current.RequestedTheme == ApplicationTheme.Dark);
            TitleBar.ApplyColors();
            // the phone's status bar keeps the system theme, so give its text the app's colors
#if WINDOWS_PHONE_APP
            if (true)
#else
            if (Windows.Foundation.Metadata.ApiInformation.IsTypePresent("Windows.UI.ViewManagement.StatusBar"))
#endif
            {
                var bar = Windows.UI.ViewManagement.StatusBar.GetForCurrentView();
                if (choice == "") bar.ForegroundColor = null;
                else bar.ForegroundColor = choice == "dark" ? Windows.UI.Colors.White : Windows.UI.Colors.Black;
                bar.BackgroundColor = choice == "" ? (Windows.UI.Color?)null : (choice == "dark" ? Windows.UI.Colors.Black : Windows.UI.Colors.White);
                bar.BackgroundOpacity = choice == "" ? 0 : 1;
            }
        }
}
}
