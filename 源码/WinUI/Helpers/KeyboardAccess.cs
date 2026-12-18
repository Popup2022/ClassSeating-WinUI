using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>列表/控件共用的键盘判定：菜单键（Application）与 Shift+F10 统一触发上下文菜单。</summary>
    public static class KeyboardAccess
    {
        public static bool IsShiftDown()
        {
            try
            {
                CoreVirtualKeyStates state = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift);
                return (state & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsContextMenuKey(KeyRoutedEventArgs e)
        {
            if (e == null) return false;
            return InteractionPolicy.IsContextMenuKey(e.Key == VirtualKey.Application,
                e.Key == VirtualKey.F10, IsShiftDown());
        }
    }
}
