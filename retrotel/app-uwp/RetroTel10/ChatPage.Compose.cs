// Making polls, quizzes and checklists, sharing a contact, and ticking checklist items.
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
    public sealed partial class ChatPage
    {
        ComposeService Compose { get { return new ComposeService(TgSession.RpcEngine); } }

        void AddComposeAttachments(MenuFlyout menu)
        {
            Add(menu, "Contact", () => { var u = ShareContactAsync(); });
            Add(menu, "Poll", () => { var u = MakePollAsync(); });
            Add(menu, "Checklist", () => { var u = MakeChecklistAsync(); });
        }

        static List<string> Lines(string text)
        {
            return (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
                .Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        }

        static TextBox Box(string header, string placeholder, bool multiline)
        {
            var box = new TextBox { Header = header, PlaceholderText = placeholder, Margin = new Thickness(0, 0, 0, 8) };
            if (multiline) { box.AcceptsReturn = true; box.TextWrapping = TextWrapping.Wrap; box.Height = 140; }
            return box;
        }

        async Task MakePollAsync()
        {
            var question = Box("Question", "Ask something", false);
            var answers = Box("Answers, one per line", "Yes\nNo", true);
            var anonymous = new CheckBox { Content = "Anonymous voting", IsChecked = true };
            var multiple = new CheckBox { Content = "Allow more than one answer" };
            var quiz = new CheckBox { Content = "Quiz: the first answer is the right one" };
            quiz.Checked += (s, e) => multiple.IsChecked = false;
            multiple.Checked += (s, e) => quiz.IsChecked = false;
            var panel = new StackPanel();
            foreach (var c in new FrameworkElement[] { question, answers, anonymous, multiple, quiz }) panel.Children.Add(c);
            var dialog = new ContentDialog
            {
                Title = "New poll", Content = new ScrollViewer { Content = panel, MaxHeight = 420 },
                PrimaryButtonText = "Send", SecondaryButtonText = "Cancel"
            };
            while (true)
            {
                if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
                var list = Lines(answers.Text);
                string q = (question.Text ?? "").Trim();
                string problem = q.Length == 0 ? "Write a question." : list.Count < 2 ? "Give at least two answers." : list.Count > 12 ? "A poll can have up to 12 answers." : null;
                if (problem == null)
                {
                    bool isQuiz = quiz.IsChecked == true;
                    var order = list;
                    int correct = 0;
                    if (isQuiz)
                    {
                        // mix the answers so the right one isn't always first
                        var rng = new Random();
                        order = list.OrderBy(x => rng.Next()).ToList();
                        correct = order.IndexOf(list[0]);
                    }
                    await RunAsync("Couldn't send the poll.", () => Compose.SendPollAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, q, order,
                        anonymous.IsChecked == true, multiple.IsChecked == true, isQuiz, correct));
                    return;
                }
                await Ui.AlertAsync(problem, "New poll");
            }
        }

        async Task MakeChecklistAsync()
        {
            var title = Box("Title", "Shopping", false);
            var items = Box("Items, one per line", "Milk\nBread", true);
            var canAdd = new CheckBox { Content = "Others can add items" };
            var canComplete = new CheckBox { Content = "Others can mark items done", IsChecked = true };
            var panel = new StackPanel();
            foreach (var c in new FrameworkElement[] { title, items, canAdd, canComplete }) panel.Children.Add(c);
            panel.Children.Add(new TextBlock
            {
                Text = "Telegram only lets Premium accounts make checklists. Anyone can tick items.",
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0)
            });
            var dialog = new ContentDialog
            {
                Title = "New checklist", Content = new ScrollViewer { Content = panel, MaxHeight = 420 },
                PrimaryButtonText = "Send", SecondaryButtonText = "Cancel"
            };
            while (true)
            {
                if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
                var list = Lines(items.Text);
                string t = (title.Text ?? "").Trim();
                string problem = t.Length == 0 ? "Write a title." : list.Count == 0 ? "Add at least one item." : list.Count > 30 ? "A checklist can have up to 30 items." : null;
                if (problem == null)
                {
                    await RunAsync("Couldn't send the checklist.", () => Compose.SendTodoAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, t, list,
                        canAdd.IsChecked == true, canComplete.IsChecked == true));
                    return;
                }
                await Ui.AlertAsync(problem, "New checklist");
            }
        }

        async Task ShareContactAsync()
        {
            List<ContactItemViewModel> contacts = null;
            await RunAsync("Couldn't load your contacts.", async () =>
                contacts = (await new ContactsService(TgSession.RpcEngine).GetContactsAsync())
                    .Where(c => !string.IsNullOrEmpty(c.Phone)).OrderBy(c => c.FullName).ToList());
            if (contacts == null) return;
            if (contacts.Count == 0) { await Ui.AlertAsync("None of your contacts have a phone number you can see.", "Share contact"); return; }
            var who = await PickAsync("Share contact", contacts, "Share");
            if (who == null) return;
            string phone = who.Phone.StartsWith("+") ? who.Phone : "+" + who.Phone;
            await RunAsync("Couldn't share the contact.", () => Compose.SendContactAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, phone, who.FullName, ""));
        }

        /// <summary>A tapped checklist item: tick it or untick it, if the list allows.</summary>
        async Task ToggleTodoAsync(MessageItemViewModel msg, PollOption item)
        {
            if (msg.Id <= 0) return;
            if (!msg.IsOutgoing && !msg.TodoOthersCanComplete)
            {
                await Ui.AlertAsync("Only the person who made this checklist can mark items done.", msg.PollQuestion);
                return;
            }
            bool done = !item.Chosen;
            await RunAsync("Couldn't change the item.", async () =>
            {
                await Compose.SetTodoDoneAsync(_chat.PeerId, _chat.AccessHash, _chat.PeerType, (int)msg.Id, item.TodoId, done);
                item.Chosen = done;
                msg.RefreshPoll();
            });
        }
    }
}
