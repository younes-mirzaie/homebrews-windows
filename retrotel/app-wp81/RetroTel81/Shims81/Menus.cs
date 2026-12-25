// Windows Phone 8.1 menus have no submenus. This stand-in is a menu item that opens a second menu
// with the sub items, so the shared pages can build menus the same way on both systems.
using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RetroTel
{
    public class MenuFlyoutSubItem : MenuFlyoutItem
    {
        readonly List<MenuFlyoutItemBase> _items = new List<MenuFlyoutItemBase>();
        MenuFlyout _menu;

        public IList<MenuFlyoutItemBase> Items { get { return _items; } }

        public MenuFlyoutSubItem()
        {
            Click += (s, e) =>
            {
                if (_menu == null)
                {
                    _menu = new MenuFlyout();
                    foreach (var item in _items) _menu.Items.Add(item);
                }
                var owner = Window.Current.Content as FrameworkElement;
                if (owner != null) _menu.ShowAt(owner);
            };
        }
    }
}
