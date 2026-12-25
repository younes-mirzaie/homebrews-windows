using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using MetroTelegram.ViewModels;

namespace MetroTelegram.TL
{
    public class BirthdayItem
    {
        public long UserId { get; set; }
        public long AccessHash { get; set; }
        public string Name { get; set; }
        public int Day { get; set; }
        public int Month { get; set; }
        public int Year { get; set; }
        /// <summary>Days until the next birthday, 0 = today.</summary>
        public int DaysAway { get; set; }
        public string Text { get { return ContactsService.BirthdayText(Day, Month, Year); } }
    }

    public class ContactsService
    {
        private readonly TelegramRpcEngine _rpcEngine;

        public ContactsService(TelegramRpcEngine rpcEngine)
        {
            _rpcEngine = rpcEngine;
        }

        public async Task<List<ContactItemViewModel>> GetContactsAsync()
        {
            var result = await _rpcEngine.CallObjAsync(Tl.New("contacts.getContacts", "hash", 0L));
            var list = MapUsers(result, "last seen recently", 0);
            Debug.WriteLine(string.Format("[ContactsService] {0} contacts", list.Count));
            return list;
        }

        /// <summary>Adds someone by phone number. Returns null when nobody on Telegram has that number.</summary>
        public async Task<ContactItemViewModel> AddByPhoneAsync(string phone, string first, string last, string note)
        {
            var contact = Tl.New("inputPhoneContact", "client_id", TgApi.RandomId(), "phone", phone, "first_name", first ?? "", "last_name", last ?? "");
            if (!string.IsNullOrEmpty(note)) contact["note"] = TgApi.PlainText(note);
            var result = await _rpcEngine.CallObjAsync(Tl.New("contacts.importContacts", "contacts", new List<object> { contact }));
            if (result == null || result.Vec("imported").Count == 0) return null;
            return MapUsers(result, "last seen recently", 0).FirstOrDefault();
        }

        /// <summary>Adds a person you can see (or renames a contact); sharePhone lets them see your number.</summary>
        public Task AddContactAsync(long userId, long accessHash, string first, string last, string phone, bool sharePhone)
        {
            var call = Tl.New("contacts.addContact", "id", TgApi.InputUser(userId, accessHash),
                "first_name", first ?? "", "last_name", last ?? "", "phone", phone ?? "");
            if (sharePhone) call["add_phone_privacy_exception"] = true;
            return _rpcEngine.CallAsync(call);
        }

        public Task DeleteContactAsync(long userId, long accessHash)
        {
            return _rpcEngine.CallAsync(Tl.New("contacts.deleteContacts", "id", new List<object> { TgApi.InputUser(userId, accessHash) }));
        }

        /// <summary>A private note about a contact that only you see. Empty clears it.</summary>
        public Task SetNoteAsync(long userId, long accessHash, string note)
        {
            return _rpcEngine.CallAsync(Tl.New("contacts.updateContactNote", "id", TgApi.InputUser(userId, accessHash), "note", TgApi.PlainText(note ?? "")));
        }

        /// <summary>Your contacts' birthdays, the nearest first.</summary>
        public async Task<List<BirthdayItem>> GetBirthdaysAsync()
        {
            var result = await _rpcEngine.CallObjAsync(Tl.New("contacts.getBirthdays"));
            return MapBirthdays(result, DateTime.Today);
        }

        public static List<BirthdayItem> MapBirthdays(TlObject result, DateTime today)
        {
            var list = new List<BirthdayItem>();
            if (result == null) return list;
            var users = new Dictionary<long, PeerInfo>();
            foreach (var u in result.Objs("users")) { var info = TgApi.UserInfo(u); if (info != null) users[info.Id] = info; }
            foreach (var c in result.Objs("contacts"))
            {
                var b = c.Obj("birthday");
                if (b == null) continue;
                PeerInfo info;
                users.TryGetValue(c.Long("contact_id"), out info);
                int day = b.Int("day"), month = b.Int("month");
                if (month < 1 || month > 12 || day < 1) continue;
                list.Add(new BirthdayItem
                {
                    UserId = c.Long("contact_id"), AccessHash = info != null ? info.AccessHash : 0,
                    Name = info != null ? info.Title : "Someone", Day = day, Month = month, Year = b.Has("year") ? b.Int("year") : 0,
                    DaysAway = DaysUntil(today, day, month),
                });
            }
            return list.OrderBy(x => x.DaysAway).ThenBy(x => x.Name).ToList();
        }

        static int DaysUntil(DateTime today, int day, int month)
        {
            for (int y = today.Year; y <= today.Year + 4; y++)
            {
                // Feb 29 birthdays fall on Feb 28 in other years
                int d = Math.Min(day, DateTime.DaysInMonth(y, month));
                var next = new DateTime(y, month, d);
                if (next >= today) return (int)(next - today).TotalDays;
            }
            return 365;
        }

        /// <summary>"March 5" or "March 5, 1990".</summary>
        public static string BirthdayText(int day, int month, int year)
        {
            if (month < 1 || month > 12) return "";
            string text = new CultureInfo("en-US").DateTimeFormat.GetMonthName(month) + " " + day;
            return year > 0 ? text + ", " + year : text;
        }

        public Task SetMyBirthdayAsync(int day, int month, int year)
        {
            var call = Tl.New("account.updateBirthday");
            if (day > 0) call["birthday"] = year > 0 ? Tl.New("birthday", "day", day, "month", month, "year", year) : Tl.New("birthday", "day", day, "month", month);
            return _rpcEngine.CallAsync(call);
        }

        public static string StatusText(TlObject status, string fallback)
        {
            if (status == null) return fallback;
            switch (status.Name)
            {
                case "userStatusOnline": return "online";
                case "userStatusOffline": return "last seen " + TgApi.FromUnix(status.Int("was_online")).ToString("g");
                case "userStatusRecently": return "last seen recently";
                case "userStatusLastWeek": return "last seen within a week";
                case "userStatusLastMonth": return "last seen within a month";
                default: return fallback;
            }
        }

        // Every user in result.users, minus one id (the profile owner, for member lists).
        public static List<ContactItemViewModel> MapUsers(TlObject result, string fallbackStatus, long exceptId)
        {
            var list = new List<ContactItemViewModel>();
            var seen = new HashSet<long>();
            if (result == null) return list;
            foreach (var u in result.Objs("users"))
            {
                var info = TgApi.UserInfo(u);
                if (info == null || info.Id == 0 || info.Id == exceptId || !seen.Add(info.Id)) continue;
                TgSession.CacheUser(info.Id, info.Title);
                if (info.AccessHash != 0) TgSession.CacheAccessHash(info.Id, info.AccessHash);
                list.Add(new ContactItemViewModel
                {
                    UserId = info.Id,
                    AccessHash = info.AccessHash,
                    FullName = info.Title,
                    Phone = u.Has("phone") ? "+" + u.Str("phone") : "",
                    Status = u.Flag("bot") ? "bot" : StatusText(u.Obj("status"), fallbackStatus),
                    Initials = info.Initials
                });
            }
            return list;
        }
    }
}
