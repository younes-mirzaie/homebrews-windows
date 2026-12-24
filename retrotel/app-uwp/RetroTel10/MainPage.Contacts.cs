// Adding a contact by phone number, and your contacts' upcoming birthdays.
using System;
using System.Linq;
using MetroTelegram;
using MetroTelegram.TL;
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
                    Frame.Navigate(typeof(ChatPage), new ChatArgs { Id = added.UserId, AccessHash = added.AccessHash, PeerType = 1, Title = added.FullName });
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

        async void Birthdays_Click(object sender, RoutedEventArgs e)
        {
            System.Collections.Generic.List<BirthdayItem> list;
            try
            {
                await TgSession.EnsureConnectedAsync();
                list = await new ContactsService(TgSession.RpcEngine).GetBirthdaysAsync();
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't load birthdays.", ex); return; }
            if (list.Count == 0) { await Ui.AlertAsync("None of your contacts share their birthday with you.", "Birthdays"); return; }
            var view = new ListView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true };
            ContentDialog dialog = null;
            foreach (var b in list)
            {
                string when = b.DaysAway == 0 ? "Today" : b.DaysAway == 1 ? "Tomorrow" : "In " + b.DaysAway + " days";
                if (b.DaysAway == 0 && b.Year > 0) when += ", turns " + (DateTime.Today.Year - b.Year);
                var row = new StackPanel { Padding = new Thickness(0, 6, 0, 6), Tag = b };
                row.Children.Add(new TextBlock { Text = b.Name, Style = (Style)Application.Current.Resources[b.DaysAway == 0 ? "BaseTextBlockStyle" : "BodyTextBlockStyle"] });
                row.Children.Add(new TextBlock { Text = b.Text + ". " + when, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], Opacity = 0.7 });
                view.Items.Add(row);
            }
            view.ItemClick += (s, a) =>
            {
                var b = (BirthdayItem)((FrameworkElement)a.ClickedItem).Tag;
                dialog.Hide();
                Frame.Navigate(typeof(ChatPage), new ChatArgs { Id = b.UserId, AccessHash = b.AccessHash, PeerType = 1, Title = b.Name });
            };
            dialog = new ContentDialog { Title = "Birthdays", Content = new ScrollViewer { Content = view, MaxHeight = 420 }, PrimaryButtonText = "Close" };
            await dialog.ShowAsync();
        }
    }
}
