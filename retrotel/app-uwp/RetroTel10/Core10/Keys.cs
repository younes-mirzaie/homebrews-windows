#if !WINDOWS_PHONE_APP
using System;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RetroTel
{
    /// <summary>Keyboard shortcuts for a page while it's on screen (PCs and Continuum). Skipped while a menu or dialog is open.</summary>
    static class Keys
    {
        /// <param name="handle">gets the key and whether Ctrl is down; returns true when it used the key</param>
        public static void On(Page page, Func<VirtualKey, bool, bool> handle)
        {
            TypedEventHandler<CoreDispatcher, AcceleratorKeyEventArgs> h = (s, e) =>
            {
                if (e.EventType != CoreAcceleratorKeyEventType.KeyDown || e.Handled) return;
                if (Windows.UI.Xaml.Media.VisualTreeHelper.GetOpenPopups(Window.Current).Count > 0) return;
                bool ctrl = (Window.Current.CoreWindow.GetKeyState(VirtualKey.Control) & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;
                if (handle(e.VirtualKey, ctrl)) e.Handled = true;
            };
            page.Loaded += (s, e) => Window.Current.CoreWindow.Dispatcher.AcceleratorKeyActivated += h;
            page.Unloaded += (s, e) => Window.Current.CoreWindow.Dispatcher.AcceleratorKeyActivated -= h;
        }
    }
}
#endif
