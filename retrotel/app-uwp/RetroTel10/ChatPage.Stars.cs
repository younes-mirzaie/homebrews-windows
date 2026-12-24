// Telegram Stars in a chat: unlocking paid posts and Star reactions in channels.
using System;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;

namespace RetroTel
{
    public sealed partial class ChatPage
    {
        StarsService Stars { get { return new StarsService(TgSession.RpcEngine); } }

        async Task<long?> BalanceAsync()
        {
            try { return (await Stars.GetStatusAsync()).Balance; } catch { return null; }
        }

        async Task UnlockPaidAsync(MessageItemViewModel msg)
        {
            if (_busy) return;
            SetBusy(true);
            await TgSession.EnsureConnectedAsync();
            long? balance = await BalanceAsync();
            SetBusy(false);
            if (balance.HasValue && balance.Value < msg.PaidStars)
            {
                await AskToBuyStarsAsync("This post costs " + msg.PaidStars + " Stars and you have " + balance.Value + ".");
                return;
            }
            string have = balance.HasValue ? " You have " + balance.Value + "." : "";
            if (!await Ui.ConfirmAsync("Unlock this post for " + msg.PaidStars + " Stars?" + have, "Paid post", "Unlock")) return;
            await RunAsync("Couldn't unlock the post.", async () =>
            {
                await Stars.UnlockPaidMediaAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, (int)msg.Id);
                await LoadHistoryAsync();
            });
        }

        async Task SendStarAsync(MessageItemViewModel msg)
        {
            if (_busy) return;
            SetBusy(true);
            await TgSession.EnsureConnectedAsync();
            long? balance = await BalanceAsync();
            SetBusy(false);
            if (balance.HasValue && balance.Value < 1) { await AskToBuyStarsAsync("You have no Stars yet."); return; }
            if (!await Ui.ConfirmAsync("Send 1 Star to " + _chat.Title + " for this post?" + (balance.HasValue ? " You have " + balance.Value + "." : ""),
                "Send a Star", "Send")) return;
            await RunAsync("Couldn't send the Star.", async () =>
            {
                await Stars.SendStarReactionAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, (int)msg.Id, 1);
                await RefreshReactionsAsync();
            });
        }

        /// <summary>RetroTel doesn't sell Stars; Telegram's own @PremiumBot does.</summary>
        internal static async Task AskToBuyStarsAsync(string why)
        {
            if (await Ui.ConfirmAsync(why + " You can buy Stars from Telegram's @PremiumBot.", "Not enough Stars", "Open @PremiumBot"))
                await Links.OpenChatAsync("PremiumBot", null);
        }
    }
}
