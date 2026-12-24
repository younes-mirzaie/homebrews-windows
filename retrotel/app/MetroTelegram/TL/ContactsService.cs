using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using MetroTelegram.ViewModels;

namespace MetroTelegram.TL
{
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
