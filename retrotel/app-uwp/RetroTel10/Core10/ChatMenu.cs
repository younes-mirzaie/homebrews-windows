// Press and hold (or right-click) a chat in a list: pin, mute and archive, the same on every list.
using System;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace RetroTel
{
    static class ChatMenu
    {
        /// <summary>The chat under the finger, or null.</summary>
        public static ChatItemViewModel ChatAt(RightTappedRoutedEventArgs e)
        {
            var element = e.OriginalSource as FrameworkElement;
            return element != null ? element.DataContext as ChatItemViewModel : null;
        }

        /// <param name="moved">called after the chat moved in or out of the archive</param>
        public static void Show(FrameworkElement owner, RightTappedRoutedEventArgs e, Action<ChatItemViewModel> moved)
        {
            var chat = ChatAt(e);
            if (chat == null || chat.SpecialRow != 0) return;
            e.Handled = true;
            var menu = new MenuFlyout();
            Add(menu, chat.IsPinned ? "Unpin" : "Pin to top", () => Run("Couldn't change the pin.", d => d.SetPinnedAsync(chat, !chat.IsPinned)));
            Add(menu, chat.IsMuted ? "Unmute" : "Mute", () => Run("Couldn't change notifications.", d => d.SetMutedAsync(chat, !chat.IsMuted)));
            if (!chat.IsSelf)
                Add(menu, chat.IsArchived ? "Unarchive" : "Archive", () => Run("Couldn't move the chat.", async d =>
                {
                    await d.SetArchivedAsync(chat, !chat.IsArchived);
                    if (moved != null) moved(chat);
                }));
            menu.ShowAt(owner, e.GetPosition(owner));
        }

        static void Add(MenuFlyout menu, string text, Action click)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (s, a) => click();
            menu.Items.Add(item);
        }

        static async void Run(string failure, Func<DialogsService, Task> action)
        {
            try
            {
                await TgSession.EnsureConnectedAsync();
                await action(new DialogsService(TgSession.RpcEngine));
            }
            catch (Exception ex) { await Ui.ErrorAsync(failure, ex); }
        }
    }
}
