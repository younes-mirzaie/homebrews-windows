using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MetroTelegram.ViewModels;

namespace MetroTelegram.TL
{
    /// <summary>One line of the Stars history.</summary>
    public class StarsTransactionItem
    {
        public string Title { get; set; }
        public long Amount { get; set; }      // negative when spent
        public DateTime Date { get; set; }
        public bool Refund { get; set; }
        public string AmountText => (Amount > 0 ? "+" : "") + Amount + " \u2B50";
        public string DateText => Date.ToString("d");
    }

    public class StarsStatus
    {
        public long Balance;
        public List<StarsTransactionItem> History = new List<StarsTransactionItem>();
    }

    /// <summary>A gift on someone's profile.</summary>
    public class GiftItem
    {
        public long Id { get; set; }
        public string Title { get; set; }
        public long Stars { get; set; }
        public bool Unavailable { get; set; }   // sold out, or Premium only
        public string From { get; set; }
        public DateTime Date { get; set; }
        public string Message { get; set; }
        public MessageItemViewModel Sticker { get; set; }
    }

    public class GiftList
    {
        public int Count;
        public List<GiftItem> Gifts = new List<GiftItem>();
    }

    /// <summary>Telegram Stars: balance, history, gifts, paid posts and Star reactions. Buying Stars
    /// happens in Telegram's @PremiumBot, not here.</summary>
    public class StarsService
    {
        readonly TelegramRpcEngine _rpc;
        public StarsService(TelegramRpcEngine rpc) { _rpc = rpc; }

        static TlObject Self() { return Tl.New("inputPeerSelf"); }

        public async Task<StarsStatus> GetStatusAsync()
        {
            var r = await _rpc.CallObjAsync(Tl.New("payments.getStarsTransactions", "peer", Self(), "offset", "", "limit", 30), 20000);
            var status = new StarsStatus();
            if (r == null) return status;
            var bal = r.Obj("balance");
            if (bal != null) status.Balance = bal.Long("amount");
            var peers = TgApi.IndexPeers(r);
            foreach (var t in r.Objs("history"))
            {
                var amount = t.Obj("amount");
                var item = new StarsTransactionItem
                {
                    Amount = amount != null ? amount.Long("amount") : 0,
                    Date = TgApi.FromUnix(t.Int("date")),
                    Refund = t.Flag("refund"),
                    Title = t.Has("title") ? t.Str("title") : null
                };
                if (string.IsNullOrEmpty(item.Title)) item.Title = Describe(t, peers);
                if (item.Refund) item.Title = "Refund: " + item.Title;
                status.History.Add(item);
            }
            return status;
        }

        static string Describe(TlObject t, Dictionary<long, PeerInfo> peers)
        {
            var p = t.Obj("peer");
            string who = null;
            if (p != null)
            {
                switch (p.Name)
                {
                    case "starsTransactionPeerAppStore": who = "App Store"; break;
                    case "starsTransactionPeerPlayMarket": who = "Google Play"; break;
                    case "starsTransactionPeerPremiumBot": who = "Premium Bot"; break;
                    case "starsTransactionPeerFragment": who = "Fragment"; break;
                    case "starsTransactionPeerAds": who = "Telegram Ads"; break;
                    case "starsTransactionPeerAPI": who = "Bot API"; break;
                    case "starsTransactionPeer":
                        var info = TgApi.Find(peers, TgApi.PeerId(p.Obj("peer")));
                        who = info != null ? info.Title : null;
                        break;
                }
            }
            string what = t.Flag("reaction") ? "Star reaction" : t.Has("stargift") ? "Gift" : t.Has("extended_media") ? "Paid post"
                : t.Has("subscription_period") ? "Subscription" : t.Has("premium_gift_months") ? "Premium gift" : null;
            if (what != null && who != null) return what + ", " + who;
            return what ?? who ?? "Stars";
        }

        /// <summary>Whether this account has Telegram Premium.</summary>
        public async Task<bool> IsPremiumAsync()
        {
            var r = await _rpc.CallAsync(Tl.New("users.getUsers", "id", new List<object> { Tl.New("inputUserSelf") }), 10000);
            var list = r as List<object>;
            var me = list != null && list.Count > 0 ? list[0] as TlObject : null;
            return me != null && me.Flag("premium");
        }

        /// <summary>The gifts you can buy with Stars and send, cheapest first.</summary>
        public async Task<List<GiftItem>> GetGiftCatalogAsync()
        {
            var r = await _rpc.CallObjAsync(Tl.New("payments.getStarGifts", "hash", 0), 20000);
            return MapGiftCatalog(r);
        }

        public static List<GiftItem> MapGiftCatalog(TlObject r)
        {
            var list = new List<GiftItem>();
            if (r == null) return list;
            foreach (var g in r.Objs("gifts"))
            {
                if (!g.Is("starGift")) continue;
                var item = new GiftItem
                {
                    Id = g.Long("id"), Stars = g.Long("stars"),
                    Title = g.Has("title") ? g.Str("title") : (g.Flag("limited") ? "Limited gift" : "Gift"),
                    Unavailable = g.Flag("sold_out") || g.Flag("require_premium") || g.Flag("auction"),
                };
                var doc = g.Obj("sticker");
                if (doc != null && doc.Is("document")) { item.Sticker = new MessageItemViewModel(); TgApi.MapDocument(doc, item.Sticker); }
                list.Add(item);
            }
            list.Sort((a, b) => a.Stars.CompareTo(b.Stars));
            return list;
        }

        /// <summary>Buys a gift with your Stars and sends it to a person or channel.</summary>
        public async Task SendGiftAsync(long peerId, long accessHash, int peerType, long giftId, string message, bool hideName)
        {
            var invoice = Tl.New("inputInvoiceStarGift", "peer", TgApi.InputPeer(peerId, accessHash, peerType), "gift_id", giftId);
            if (hideName) invoice["hide_name"] = true;
            if (!string.IsNullOrEmpty(message)) invoice["message"] = TgApi.PlainText(message);
            var form = await _rpc.CallObjAsync(Tl.New("payments.getPaymentForm", "invoice", invoice), 20000);
            if (form == null || !form.Has("form_id")) throw new InvalidOperationException("Telegram didn't offer this gift.");
            await _rpc.CallAsync(Tl.New("payments.sendStarsForm", "form_id", form.Long("form_id"), "invoice", invoice), 30000);
        }

        /// <summary>The gifts shown on a person's or channel's profile.</summary>
        public async Task<GiftList> GetGiftsAsync(long peerId, long accessHash, int peerType)
        {
            var peer = peerId == TgApi.SelfId ? Self() : TgApi.InputPeer(peerId, accessHash, peerType);
            var r = await _rpc.CallObjAsync(Tl.New("payments.getSavedStarGifts", "peer", peer, "offset", "", "limit", 50), 20000);
            var list = new GiftList();
            if (r == null) return list;
            list.Count = r.Int("count");
            var peers = TgApi.IndexPeers(r);
            foreach (var g in r.Objs("gifts"))
            {
                var gift = g.Obj("gift");
                if (gift == null) continue;
                var item = new GiftItem
                {
                    Date = TgApi.FromUnix(g.Int("date")),
                    Stars = gift.Is("starGift") ? gift.Long("stars") : 0,
                    Message = g.Obj("message") != null ? g.Obj("message").Str("text") : null
                };
                if (gift.Is("starGiftUnique")) item.Title = gift.Str("title") + " #" + gift.Int("num");
                else item.Title = gift.Has("title") ? gift.Str("title") : "Gift";
                if (g.Has("from_id") && !g.Flag("name_hidden"))
                {
                    var from = TgApi.Find(peers, TgApi.PeerId(g.Obj("from_id")));
                    item.From = from != null ? from.Title : null;
                }
                var doc = gift.Obj("sticker");
                if (doc != null && doc.Is("document"))
                {
                    item.Sticker = new MessageItemViewModel();
                    TgApi.MapDocument(doc, item.Sticker);
                }
                list.Gifts.Add(item);
            }
            return list;
        }

        /// <summary>Pays the Stars a paid post asks for. The post's media arrives as an edit.</summary>
        public async Task UnlockPaidMediaAsync(long peerId, long accessHash, int peerType, int msgId)
        {
            var invoice = Tl.New("inputInvoiceMessage", "peer", TgApi.InputPeer(peerId, accessHash, peerType), "msg_id", msgId);
            var form = await _rpc.CallObjAsync(Tl.New("payments.getPaymentForm", "invoice", invoice), 20000);
            if (form == null || !form.Is("payments.paymentFormStars"))
                throw new InvalidOperationException("RetroTel can only pay with Stars.");
            await _rpc.CallAsync(Tl.New("payments.sendStarsForm", "form_id", form.Long("form_id"), "invoice", invoice), 20000);
        }

        /// <summary>Sends Stars as a reaction to a channel post.</summary>
        public async Task SendStarReactionAsync(long peerId, long accessHash, int peerType, int msgId, int count)
        {
            await _rpc.CallAsync(Tl.New("messages.sendPaidReaction",
                "peer", TgApi.InputPeer(peerId, accessHash, peerType), "msg_id", msgId, "count", count,
                "random_id", PaidRandomId()));
        }

        // Telegram asks for random_id = unix time in the top 32 bits, random in the low bits
        static long PaidRandomId()
        {
            long now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
            return (now << 32) | (TgApi.RandomId() & 0xFFFFFFFFL);
        }
    }
}
