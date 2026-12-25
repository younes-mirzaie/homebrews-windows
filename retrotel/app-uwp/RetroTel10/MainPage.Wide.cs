// Wide windows (a PC, a tablet, Continuum on a big screen): chats on the left and the open chat on
// the right, as master/details. Below 720 px the chat opens full screen, as on the phone.
using System;
using System.Linq;
using MetroTelegram.ViewModels;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace RetroTel
{
    public sealed partial class MainPage : IBackHandler
    {
#if WINDOWS_PHONE_APP
        /// <summary>Where chats open. Windows Phone 8.1 always opens them full screen.</summary>
        Frame ChatFrame { get { return Frame; } }
        void SetUpWide() { }
        internal void ShowBackButton() { }
        public bool HandleBack() { return false; }
        void ChatOpened(ChatItemViewModel chat) { }
        void ReselectOpenChat() { }
        void OpenList(string mode) { Frame.Navigate(typeof(ChatListPage), mode); }
        public static bool OpenFromList(Page page, ChatItemViewModel chat) { return false; }
        public static bool CloseDetail(Page page) { return false; }
#else
        const double WideFrom = 720;   // the master/details breakpoint
        const double ListWidth = 360;
        bool _wide;
        Type _detailPage;
        object _detailArgs;

        Frame ChatFrame { get { return _wide ? DetailFrame : Frame; } }

        void SetUpWide()
        {
            // on a PC the backgrounds run up under the caption buttons; the content starts below them
            TitleBar.InsetChanged += (s, e) => ApplyTitleInset();
            ApplyTitleInset();
            // not inside SizeChanged itself: going narrow can navigate, which must not happen mid-layout
            SizeChanged += (s, e) =>
            {
                var u = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => { if (Frame != null && Frame.Content == this) ApplyWidth(ActualWidth); });
            };
            DetailFrame.Navigated += (s, e) =>
            {
                bool blank = e.SourcePageType == typeof(Page);
                _detailPage = blank ? null : e.SourcePageType;
                _detailArgs = blank ? null : e.Parameter;
                DetailEmpty.Visibility = blank ? Visibility.Visible : Visibility.Collapsed;
                ShowBackButton();
            };
        }

        void ApplyWidth(double width)
        {
            bool wide = width >= WideFrom;
            if (wide == _wide) return;
            _wide = wide;
            ListColumn.Width = wide ? new GridLength(ListWidth) : new GridLength(1, GridUnitType.Star);
            DetailColumn.Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            DetailPane.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
            SetListBackdrop(wide);
            // wide: the bar sits on top of the list; narrow: at the bottom, as on the phone
            Grid.SetRow(Bar, wide ? 0 : 2);
            if (!wide && _listMode != null)
            {
                // search or the archive was open in the list pane: carry on full screen
                var mode = _listMode;
                CloseList();
                Frame.Navigate(typeof(ChatListPage), mode);
            }
            ChatsList.SelectionMode = wide ? ListViewSelectionMode.Single : ListViewSelectionMode.None;
            if (!wide && _detailPage != null)
            {
                // the window got narrow with a chat open: keep it open, full screen
                var page = _detailPage;
                var args = _detailArgs;
                ClearDetail();
                if (page != null) Frame.Navigate(page, args);
            }
            ShowBackButton();
        }

        void ApplyTitleInset()
        {
            var top = new Thickness(0, TitleBar.Inset, 0, 0);
            ListPane.Padding = top;
            DetailPane.Padding = top;
        }

        /// <summary>
        /// Wide windows: the list side gets Windows' own blurred acrylic (the desktop shows through,
        /// as in Windows' own apps), bar included. It needs 1709 or later; the 950 and narrow windows
        /// keep the solid page and bar colors. Windows itself drops to a solid color when
        /// transparency is off or on battery saver.
        /// </summary>
        void SetListBackdrop(bool wide)
        {
            object acrylic = null;
            if (wide && Windows.Foundation.Metadata.ApiInformation.IsTypePresent("Windows.UI.Xaml.Media.AcrylicBrush"))
                Application.Current.Resources.TryGetValue("SystemControlAcrylicWindowBrush", out acrylic);
            var brush = acrylic as Windows.UI.Xaml.Media.Brush;
            ListPane.Background = brush;
            if (_barBrush == null) _barBrush = Bar.Background;
            Bar.Background = brush != null ? null : _barBrush;
        }

        Windows.UI.Xaml.Media.Brush _barBrush;   // the bar's own solid color, for narrow windows

        void ClearDetail()
        {
            // an empty page, so the chat that was there gets its "navigated from" and lets go
            if (_detailPage != null) DetailFrame.Navigate(typeof(Page));
            DetailFrame.BackStack.Clear();
            ChatsList.SelectedItem = null;
            ShowBackButton();
        }

        /// <summary>After the list opened a chat: in the right pane it starts its own history.</summary>
        void ChatOpened(ChatItemViewModel chat)
        {
            if (!_wide) return;
            DetailFrame.BackStack.Clear();
            ChatsList.SelectedItem = chat;
            ShowBackButton();
        }

        /// <summary>After the list reloaded: the open chat's row stays selected.</summary>
        void ReselectOpenChat()
        {
            if (!_wide || _detailPage == null || ChatPage.OpenChatId == 0) return;
            ChatsList.SelectedItem = Model.Dialogs.FirstOrDefault(d => d.SpecialRow == 0 && Math.Abs(d.Id) == ChatPage.OpenChatId);
        }

        /// <summary>The title bar's back button follows the right pane while the list is on screen.</summary>
        internal void ShowBackButton()
        {
            if (Frame == null || Frame.Content != this) return;
            bool back = _wide && (_detailPage != null || _listMode != null) || Frame.CanGoBack;
            SystemNavigationManager.GetForCurrentView().AppViewBackButtonVisibility =
                back ? AppViewBackButtonVisibility.Visible : AppViewBackButtonVisibility.Collapsed;
            TitleBar.PlaceCaption();
        }

        string _listMode;   // search or the archive, open over the list in a wide window

        /// <summary>Search and the archive: over the list in a wide window, full screen otherwise.</summary>
        void OpenList(string mode)
        {
            if (!_wide) { Frame.Navigate(typeof(ChatListPage), mode); return; }
            _listMode = mode;
            ListFrame.Navigate(typeof(ChatListPage), mode);
            ListFrame.BackStack.Clear();
            ListFrame.Visibility = Visibility.Visible;
            Tabs.Visibility = Visibility.Collapsed;
            ShowBackButton();
        }

        void CloseList()
        {
            if (_listMode == null) return;
            _listMode = null;
            ListFrame.Navigate(typeof(Page));   // lets the search page go
            ListFrame.BackStack.Clear();
            ListFrame.Visibility = Visibility.Collapsed;
            Tabs.Visibility = Visibility.Visible;
            ShowBackButton();
        }

        /// <summary>A chat picked in search or the archive over the list: it opens on the right.</summary>
        public static bool OpenFromList(Page page, ChatItemViewModel chat)
        {
            var main = (Window.Current.Content as Frame)?.Content as MainPage;
            if (main == null || page.Frame != main.ListFrame || !main._wide) return false;
            ChatArgs.Open(main.DetailFrame, chat);
            main.DetailFrame.BackStack.Clear();
            main.ShowBackButton();
            return true;
        }

        /// <summary>Back: the page in the right pane first (a panel it has open, then the page before it).</summary>
        public bool HandleBack()
        {
            if (!_wide) return false;
            if (_detailPage == null) { if (_listMode == null) return false; CloseList(); return true; }
            var page = DetailFrame.Content as IBackHandler;
            if (page != null && page.HandleBack()) return true;
            if (DetailFrame.CanGoBack) { DetailFrame.GoBack(); ShowBackButton(); return true; }
            ClearDetail();   // Back from an open chat closes it, as Back on the phone returns to the list
            return true;
        }

        /// <summary>A page in the right pane that has nowhere to go back to (a chat that was left or deleted).</summary>
        public static bool CloseDetail(Page page)
        {
            var main = (Window.Current.Content as Frame)?.Content as MainPage;
            if (main == null || page.Frame != main.DetailFrame) return false;
            main.ClearDetail();
            return true;
        }
#endif
    }
}
