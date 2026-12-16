using System;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>页面挂载生命周期：主窗口在切换模块时通知页面隐藏/显示。</summary>
    public interface IPageLifecycle
    {
        void OnPageActivated();
        void OnPageDeactivated();
    }

    /// <summary>
    /// 隐藏页面延迟刷新门闩：页面不可见时只记录“有变化待刷新”，
    /// 重新显示时由 Activate 返回 true 触发一次合并刷新，避免后台页面反复全量刷新。
    /// </summary>
    public sealed class DeferredRefreshGate
    {
        private bool _active = true;
        private bool _pending;

        public bool IsActive
        {
            get { return _active; }
        }

        public bool IsPending
        {
            get { return _pending; }
        }

        /// <summary>隐藏期间被合并跳过的刷新请求次数（诊断用）。</summary>
        public int DeferredEvents { get; private set; }

        /// <summary>
        /// 询问当前是否可以立即刷新：可见时返回 true；
        /// 隐藏时记录待刷新并返回 false，调用方应直接返回等待激活时补刷新。
        /// </summary>
        public bool CanRefreshNow()
        {
            if (_active) return true;
            _pending = true;
            DeferredEvents++;
            return false;
        }

        public void Deactivate()
        {
            _active = false;
        }

        /// <summary>重新激活；返回 true 表示隐藏期间有变化需要立即补一次刷新。</summary>
        public bool Activate()
        {
            _active = true;
            bool pending = _pending;
            _pending = false;
            return pending;
        }

        public void MarkRefreshed()
        {
            _pending = false;
        }
    }
}
