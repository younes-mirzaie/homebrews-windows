// Telegram Business settings for this account. Saving needs Telegram Premium; without it
// Telegram's answer is shown in plain words.
using System;
using System.Threading.Tasks;
using MetroTelegram;
using MetroTelegram.TL;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RetroTel
{
    public sealed partial class BusinessPage : Page
    {
        bool _loading;
        BusinessService Business { get { return new BusinessService(TgSession.RpcEngine); } }

        public BusinessPage() { InitializeComponent(); }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            try
            {
                await TgSession.EnsureConnectedAsync();
                var info = await Business.GetAsync();
                _loading = true;
                AlwaysOpen.IsOn = info.AlwaysOpen;
                _loading = false;
                HoursNote.Visibility = info.HasHours && !info.AlwaysOpen ? Visibility.Visible : Visibility.Collapsed;
                AddressBox.Text = info.Address ?? "";
                IntroTitleBox.Text = info.IntroTitle ?? "";
                IntroTextBox.Text = info.IntroDescription ?? "";
                GreetingText.Text = "Greeting message: " + (info.GreetingOn ? "on" : "off");
                AwayText.Text = "Away message: " + (info.AwayOn ? "on" : "off");
                Form.Visibility = Visibility.Visible;
                try
                {
                    var quick = await Business.GetQuickRepliesAsync();
                    QuickList.ItemsSource = quick;
                    QuickText.Text = quick.Count == 0
                        ? "No quick replies yet. Make them in Telegram's official app, then send them here from the / menu in any chat."
                        : "Send these from the / menu in any chat.";
                }
                catch { QuickText.Text = "Couldn't load quick replies."; }
            }
            catch (Exception ex) { await Ui.ErrorAsync("Couldn't load your Business settings.", ex); }
            finally { _loading = false; Busy.Visibility = Visibility.Collapsed; }
        }

        async Task SaveAsync(string failure, Func<Task> action)
        {
            Busy.Visibility = Visibility.Visible;
            try
            {
                await TgSession.EnsureConnectedAsync();
                await action();
            }
            catch (Exception ex) { await Ui.ErrorAsync(failure, ex); }
            finally { Busy.Visibility = Visibility.Collapsed; }
        }

        async void AlwaysOpen_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            bool on = AlwaysOpen.IsOn;
            await SaveAsync("Couldn't change your opening hours.", async () =>
            {
                await Business.SetAlwaysOpenAsync(on);
                HoursNote.Visibility = Visibility.Collapsed;
            });
        }

        async void SaveAddress_Click(object sender, RoutedEventArgs e)
        {
            string address = AddressBox.Text;
            await SaveAsync("Couldn't save the address.", () => Business.SetAddressAsync(address));
        }

        async void SaveIntro_Click(object sender, RoutedEventArgs e)
        {
            string title = IntroTitleBox.Text, text = IntroTextBox.Text;
            await SaveAsync("Couldn't save the intro.", () => Business.SetIntroAsync(title, text));
        }
    }
}
