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
            string name, start;
            if (Parse(uri, out name, out start) && await OpenChatAsync(name, start)) return;
            await Launcher.LaunchUriAsync(uri);
        }

        /// <summary>Reads a username and an optional start parameter from a Telegram link.</summary>
        public static bool Parse(Uri uri, out string name, out string start)
        {
            name = null; start = null;
            string host = (uri.Host ?? "").ToLowerInvariant();
            var query = Query(uri.Query);
            if (uri.Scheme == "tg" && host == "resolve")
            {
                query.TryGetValue("domain", out name);
                query.TryGetValue("start", out start);
                return Valid(name);
            }
            if (uri.Scheme != "https" && uri.Scheme != "http") return false;
            if (host.StartsWith("www.")) host = host.Substring(4);
            if (host != "t.me" && host != "telegram.me" && host != "telegram.dog") return false;
            var parts = uri.AbsolutePath.Trim('/').Split('/');
            if (parts.Length == 0 || parts.Length > 2 || Reserved.Contains(parts[0]) || parts[0].StartsWith("+")) return false;
            name = parts[0];
            query.TryGetValue("start", out start);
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
        public static async Task<bool> OpenChatAsync(string name, string start)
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
