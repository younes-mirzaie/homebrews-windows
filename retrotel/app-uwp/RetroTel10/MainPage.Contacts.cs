// Adding a contact by phone number; the Stories and birthday-today rows on top of the chat list; your picture on the bar.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.TL;
using MetroTelegram.ViewModels;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RetroTel
{
    public sealed partial class MainPage
    {
        async void AddContact_Click(object sender, RoutedEventArgs e)
        {
            var phone = new TextBox { Header = "Phone number", PlaceholderText = "+1 555 123 4567", InputScope = Scope(Windows.UI.Xaml.Input.InputScopeNameValue.TelephoneNumber), Margin = new Thickness(0, 0, 0, 8) };
            var first = new TextBox { Header = "First name", Margin = new Thickness(0, 0, 0, 8) };
            var last = new TextBox { Header = "Last name", Margin = new Thickness(0, 0, 0, 8) };
            var note = new TextBox { Header = "Note (only you see it)", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
            var panel = new StackPanel();
            foreach (var c in new[] { phone, first, last, note }) panel.Children.Add(c);
            var dialog = new ContentDialog { Title = "Add contact", Content = new ScrollViewer { Content = panel, MaxHeight = 420 }, PrimaryButtonText = "Add", SecondaryButtonText = "Cancel" };
            while (true)
            {
                if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
                string digits = new string((phone.Text ?? "").Where(char.IsDigit).ToArray());
                string f = (first.Text ?? "").Trim();
                string problem = digits.Length < 5 ? "Type the full phone number with its country code." : f.Length == 0 ? "Give the contact a first name." : null;
                if (problem != null) { await Ui.AlertAsync(problem, "Add contact"); continue; }
                try
                {
                    await TgSession.EnsureConnectedAsync();
                    var added = await new ContactsService(TgSession.RpcEngine).AddByPhoneAsync(digits, f, (last.Text ?? "").Trim(), (note.Text ?? "").Trim());
                    if (added == null) { await Ui.AlertAsync("Nobody on Telegram has that number, or they only let their contacts find them.", "Not on Telegram"); return; }
                    ChatFrame.Navigate(typeof(ChatPage), new ChatArgs { Id = added.UserId, AccessHash = added.AccessHash, PeerType = 1, Title = added.FullName });
                }
                catch (Exception ex) { await Ui.ErrorAsync("Couldn't add the contact.", ex); }
                return;
            }
        }

        static Windows.UI.Xaml.Input.InputScope Scope(Windows.UI.Xaml.Input.InputScopeNameValue value)
        {
            var scope = new Windows.UI.Xaml.Input.InputScope();
            scope.Names.Add(new Windows.UI.Xaml.Input.InputScopeName(value));
            return scope;
        }

        // ---------------- on top of the chat list: stories, and birthdays today ----------------

        async Task ShowTopRowsAsync()
        {
            List<StoryPeer> stories = null;
            List<BirthdayItem> birthdays = null;
            try { stories = await new DialogsService(TgSession.RpcEngine).GetStoryPeersAsync(); } catch { }
            try { birthdays = (await new ContactsService(TgSession.RpcEngine).GetBirthdaysAsync()).Where(b => b.DaysAway == 0).ToList(); } catch { }
            await OnUi(() =>
            {
                foreach (var old in Model.Dialogs.Where(d => d.SpecialRow == 3 || d.SpecialRow == 4).ToList()) Model.Dialogs.Remove(old);
                int at = 0;
                if (stories != null && stories.Count > 0)
                {
                    var fresh = stories.Where(p => p.Unseen).ToList();
                    Model.Dialogs.Insert(at++, new ChatItemViewModel
                    {
                        SpecialRow = 4, Title = "Stories", AvatarInitials = "", IconGlyph = Ui.Glyph("\uE722"),   // MDL2 Camera
                        LastMessage = string.Join(", ", (fresh.Count > 0 ? fresh : stories).Take(5).Select(p => p.Title)),
                        UnreadCount = fresh.Count, Date = DateTime.MinValue,
                    });
                }
                if (birthdays != null)
                    foreach (var b in birthdays)
                        Model.Dialogs.Insert(at++, new ChatItemViewModel
                        {
                            SpecialRow = 3, Id = b.UserId, AccessHash = b.AccessHash, PeerType = 1, Title = b.Name,
                            AvatarInitials = "\U0001F382",   // birthday cake
                            LastMessage = b.Year > 0 ? "Turns " + (DateTime.Today.Year - b.Year) + " today. Say happy birthday!" : "Birthday today. Say happy birthday!",
                            Date = DateTime.MinValue,
                        });
            });
        }

        // your picture on the bar's Settings button
        async Task ShowMeAsync()
        {
            try
            {
                var r = await TgSession.RpcEngine.CallAsync(Tl.New("users.getUsers", "id", new List<object> { Tl.New("inputUserSelf") }), 10000);
                var list = r as List<object>;
                var me = TgApi.UserInfo(list != null && list.Count > 0 ? list[0] as TlObject : null);
                if (me == null) return;
                await OnUi(() => { MeInitials.Text = me.Initials ?? ""; MeCircle.Fill = PeerColors.Avatar(me.Id); });
                if (me.PhotoId == 0) return;
                byte[] bytes = await new MediaService(TgSession.RpcEngine).LoadAvatarBytesAsync(me.Id, me.AccessHash, 1, me.PhotoId);
                await OnUi(async () =>
                {
                    var image = await Ui.ImageAsync(bytes, 56);
                    if (image == null) return;
                    MeImage.ImageSource = image;
                    MePicture.Visibility = Visibility.Visible;
                });
            }
            catch { /* initials stay */ }
        }
    }
}
