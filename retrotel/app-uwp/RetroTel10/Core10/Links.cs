// Opens links. Telegram links to a public user, bot, group or channel (t.me/name,
// t.me/bot?start=..., tg://resolve?domain=...) open in RetroTel; everything else goes to the browser.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.TL;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RetroTel
{
    public static class Links
    {
        // t.me paths that aren't usernames
        static readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "s", "c", "addstickers", "addemoji", "addtheme", "share", "msg", "proxy", "socks", "joinchat", "login",
            "setlanguage", "boost", "giftcode", "invoice", "m", "contact", "bg", "iv", "a", "k", "z", "nft", "addlist", "confirmphone"
        };

        public static async Task OpenAsync(Uri uri)
        {
            if (uri == null) return;
            string name, start, app, startApp;
            if (Parse(uri, out name, out start, out app, out startApp) && await OpenChatAsync(name, start, app, startApp)) return;
            await Launcher.LaunchUriAsync(uri);
        }

        /// <summary>Reads a username and an optional start parameter from a Telegram link.</summary>
        public static bool Parse(Uri uri, out string name, out string start)
        {
            string app, startApp;
            return Parse(uri, out name, out start, out app, out startApp);
        }

        /// <summary>Also reads a Mini App link: t.me/bot?startapp=... or t.me/bot/app?startapp=...</summary>
        public static bool Parse(Uri uri, out string name, out string start, out string app, out string startApp)
        {
            name = null; start = null; app = null; startApp = null;
            string host = (uri.Host ?? "").ToLowerInvariant();
            var query = Query(uri.Query);
            if (uri.Scheme == "tg" && host == "resolve")
            {
                query.TryGetValue("domain", out name);
                query.TryGetValue("start", out start);
                query.TryGetValue("appname", out app);
                query.TryGetValue("startapp", out startApp);
                return Valid(name);
            }
            if (uri.Scheme != "https" && uri.Scheme != "http") return false;
            if (host.StartsWith("www.")) host = host.Substring(4);
            if (host != "t.me" && host != "telegram.me" && host != "telegram.dog") return false;
            var parts = uri.AbsolutePath.Trim('/').Split('/');
            if (parts.Length == 0 || parts.Length > 2 || Reserved.Contains(parts[0]) || parts[0].StartsWith("+")) return false;
            name = parts[0];
            query.TryGetValue("start", out start);
            query.TryGetValue("startapp", out startApp);
            int post;
            if (parts.Length == 2 && !int.TryParse(parts[1], out post)) app = parts[1];
            return Valid(name);
        }

        static bool Valid(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length < 4 || name.Length > 32) return false;
            foreach (char c in name)
                if (!(char.IsLetterOrDigit(c) && c < 128) && c != '_') return false;
            return true;
        }

        static Dictionary<string, string> Query(string q)
        {
            var d = new Dictionary<string, string>();
            foreach (var pair in (q ?? "").TrimStart('?').Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                d[pair.Substring(0, eq)] = Uri.UnescapeDataString(pair.Substring(eq + 1).Replace('+', ' '));
            }
            return d;
        }

        /// <summary>Opens the chat with a public name in RetroTel. False if Telegram doesn't know the name.</summary>
        public static Task<bool> OpenChatAsync(string name, string start)
        {
            return OpenChatAsync(name, start, null, null);
        }

        public static async Task<bool> OpenChatAsync(string name, string start, string app, string startApp)
        {
            var frame = Window.Current.Content as Frame;
            if (frame == null) return false;
            ResolvedPeer peer;
            try
            {
                await TgSession.EnsureConnectedAsync();
                peer = await new BotsService(TgSession.RpcEngine).ResolveAsync(name);
            }
            catch { return false; }
            if (peer == null) return false;
            if (peer.IsBot && (app != null || startApp != null))
            {
                // a Mini App link opens the app itself, as if from the bot's own chat
                frame.Navigate(typeof(WebAppPage), new WebAppArgs
                {
                    Title = peer.Title, BotId = peer.Id, BotAccessHash = peer.AccessHash,
                    PeerId = peer.Id, PeerAccessHash = peer.AccessHash, PeerType = 1,
                    Mode = app != null ? "app" : "main", ShortName = app, StartParam = startApp
                });
                return true;
            }
            var args = new ChatArgs
            {
                Id = peer.Id, AccessHash = peer.AccessHash, PeerType = peer.PeerType, Title = peer.Title,
                StartParam = peer.IsBot ? start : null
            };
            frame.Navigate(peer.IsForum ? typeof(TopicsPage) : typeof(ChatPage), args);
            return true;
        }
    }
}
