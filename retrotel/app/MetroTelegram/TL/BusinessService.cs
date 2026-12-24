using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace MetroTelegram.TL
{
    /// <summary>This account's Telegram Business settings (they need Premium).</summary>
    public class BusinessInfo
    {
        public bool HasHours, AlwaysOpen;
        public string Address;
        public string IntroTitle, IntroDescription;
        public bool GreetingOn, AwayOn;
    }

    public class QuickReplyItem
    {
        public int Id { get; set; }
        public string Shortcut { get; set; }
        public int Count { get; set; }
        public string Preview { get; set; }
    }

    public class BusinessService
    {
        const int Week = 7 * 24 * 60;
        readonly TelegramRpcEngine _rpc;
        public BusinessService(TelegramRpcEngine rpc) { _rpc = rpc; }

        public async Task<BusinessInfo> GetAsync()
        {
            var r = await _rpc.CallObjAsync(Tl.New("users.getFullUser", "id", Tl.New("inputUserSelf")), 15000);
            var info = new BusinessInfo();
            var full = r != null ? r.Obj("full_user") : null;
            if (full == null) return info;
            var hours = full.Obj("business_work_hours");
            if (hours != null)
            {
                info.HasHours = true;
                var spans = hours.Objs("weekly_open").ToList();
                info.AlwaysOpen = spans.Count == 1 && spans[0].Int("start_minute") <= 0 && spans[0].Int("end_minute") >= Week;
            }
            var loc = full.Obj("business_location");
            if (loc != null) info.Address = loc.Str("address");
            var intro = full.Obj("business_intro");
            if (intro != null) { info.IntroTitle = intro.Str("title"); info.IntroDescription = intro.Str("description"); }
            info.GreetingOn = full.Obj("business_greeting_message") != null;
            info.AwayOn = full.Obj("business_away_message") != null;
            return info;
        }

        /// <summary>Telegram's id for the phone's time zone (an IANA name), picked by the current offset.</summary>
        public async Task<string> LocalTimezoneAsync()
        {
            int offset = (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow).TotalSeconds;
            var r = await _rpc.CallObjAsync(Tl.New("help.getTimezonesList", "hash", 0), 15000);
            if (r != null)
                foreach (var t in r.Objs("timezones"))
                    if (t.Int("utc_offset") == offset) return t.Str("id");
            return "Etc/UTC";
        }

        /// <summary>Open around the clock, or no opening hours at all.</summary>
        public async Task SetAlwaysOpenAsync(bool open)
        {
            var call = Tl.New("account.updateBusinessWorkHours");
            if (open)
                call["business_work_hours"] = Tl.New("businessWorkHours", "timezone_id", await LocalTimezoneAsync(),
                    "weekly_open", new List<object> { Tl.New("businessWeeklyOpen", "start_minute", 0, "end_minute", Week) });
            await _rpc.CallAsync(call);
        }

        public async Task SetAddressAsync(string address)
        {
            var call = Tl.New("account.updateBusinessLocation");
            if (!string.IsNullOrWhiteSpace(address)) call["address"] = address.Trim();
            await _rpc.CallAsync(call);
        }

        public async Task SetIntroAsync(string title, string description)
        {
            var call = Tl.New("account.updateBusinessIntro");
            if (!string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(description))
                call["intro"] = Tl.New("inputBusinessIntro", "title", (title ?? "").Trim(), "description", (description ?? "").Trim());
            await _rpc.CallAsync(call);
        }

        public async Task<List<QuickReplyItem>> GetQuickRepliesAsync()
        {
            var r = await _rpc.CallObjAsync(Tl.New("messages.getQuickReplies", "hash", 0L), 15000);
            var list = new List<QuickReplyItem>();
            if (r == null || !r.Is("messages.quickReplies")) return list;
            var tops = new Dictionary<int, string>();
            foreach (var m in r.Objs("messages")) tops[m.Int("id")] = TgApi.Preview(m);
            foreach (var q in r.Objs("quick_replies"))
            {
                string preview;
                tops.TryGetValue(q.Int("top_message"), out preview);
                list.Add(new QuickReplyItem { Id = q.Int("shortcut_id"), Shortcut = q.Str("shortcut"), Count = q.Int("count"), Preview = preview });
            }
            return list;
        }

        /// <summary>Sends all of a quick reply's messages to a chat.</summary>
        public async Task SendQuickReplyAsync(long peerId, long accessHash, int peerType, int shortcutId)
        {
            var r = await _rpc.CallObjAsync(Tl.New("messages.getQuickReplyMessages", "shortcut_id", shortcutId, "hash", 0L), 15000);
            var ids = new List<object>();
            var randoms = new List<object>();
            foreach (var m in r != null ? r.Objs("messages") : new TlObject[0])
            {
                if (m.Is("messageEmpty")) continue;
                ids.Add(m.Int("id"));
                randoms.Add(TgApi.RandomId());
            }
            if (ids.Count == 0) throw new InvalidOperationException("This quick reply has no messages.");
            // oldest first, as they were written
            ids.Sort((a, b) => ((int)a).CompareTo((int)b));
            await _rpc.CallAsync(Tl.New("messages.sendQuickReplyMessages",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "shortcut_id", shortcutId, "id", ids, "random_id", randoms));
        }
    }
}
