using System;
using System.Collections.Generic;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using Windows.System;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 演示模式：隐藏窗口外壳（命令栏/标签页/导航/状态栏），座位图占满屏幕，Esc 退出。
    /// 记录进入前的窗口位置与最大化状态，退出时逐级恢复。
    /// </summary>
    public sealed class PresentationMode(Window window, FrameworkElement keyHost)
    {
        private readonly Window _window = window;
        private readonly FrameworkElement _keyHost = keyHost;
        private readonly List<UIElement> _chrome = [];
        private readonly List<Visibility> _chromeVisibility = [];
        private KeyboardAccelerator _escapeAccelerator;
        private Action _exitCallback;
        private bool _boundsCaptured;
        private bool _wasMaximized;
        private bool _chromelessApplied;
        private RectInt32 _bounds;

        public bool IsActive { get; private set; }

        public void RegisterChrome(UIElement element)
        {
            if (element != null) _chrome.Add(element);
        }

        public void Enter(Action exitCallback)
        {
            if (IsActive) return;
            IsActive = true;
            _exitCallback = exitCallback;

            _chromeVisibility.Clear();
            foreach (UIElement element in _chrome)
            {
                _chromeVisibility.Add(element.Visibility);
                element.Visibility = Visibility.Collapsed;
            }

            try
            {
                AppWindow appWindow = _window.AppWindow;
                OverlappedPresenter presenter = appWindow.Presenter as OverlappedPresenter;
                _wasMaximized = presenter != null && presenter.State == OverlappedPresenterState.Maximized;
                _bounds = new RectInt32(appWindow.Position.X, appWindow.Position.Y,
                    appWindow.Size.Width, appWindow.Size.Height);
                _boundsCaptured = true;
                _chromelessApplied = false;
                if (presenter != null)
                {
                    try
                    {
                        presenter.SetBorderAndTitleBar(false, false);
                        _chromelessApplied = true;
                    }
                    catch
                    {
                        _chromelessApplied = false;
                    }
                }
                DisplayArea area = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Nearest);
                appWindow.MoveAndResize(area.WorkArea);
            }
            catch
            {
                try
                {
                    OverlappedPresenter fallback = _window.AppWindow.Presenter as OverlappedPresenter;
                    fallback?.Maximize();
                }
                catch { }
            }

            if (_escapeAccelerator == null)
            {
                _escapeAccelerator = new KeyboardAccelerator
                {
                    Key = VirtualKey.Escape
                };
                _escapeAccelerator.Invoked += (_, _) => { Exit(); };
                _keyHost.KeyboardAccelerators.Add(_escapeAccelerator);
            }
        }

        public void Exit()
        {
            if (!IsActive) return;
            IsActive = false;

            if (_escapeAccelerator != null)
            {
                _keyHost.KeyboardAccelerators.Remove(_escapeAccelerator);
                _escapeAccelerator = null;
            }
            for (int i = 0; i < _chrome.Count && i < _chromeVisibility.Count; i++)
                _chrome[i].Visibility = _chromeVisibility[i];

            try
            {
                AppWindow appWindow = _window.AppWindow;
                OverlappedPresenter presenter = appWindow.Presenter as OverlappedPresenter;
                if (presenter != null)
                {
                    if (_chromelessApplied) presenter.SetBorderAndTitleBar(true, true);
                    presenter.Restore();
                }
                if (_boundsCaptured)
                {
                    if (_wasMaximized)
                    {
                        presenter?.Maximize();
                    }
                    else
                    {
                        appWindow.MoveAndResize(_bounds);
                    }
                }
            }
            catch
            {
            }

            Action callback = _exitCallback;
            _exitCallback = null;
            callback?.Invoke();
        }
    }
}
