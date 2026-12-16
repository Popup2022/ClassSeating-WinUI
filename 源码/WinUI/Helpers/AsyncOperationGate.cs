using System;
using System.Threading;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 异步操作闸门：同一异步调用链内可重入，不同调用链之间互斥。
    /// 用于标签页切换/打开/关闭等会 await 对话框或文件操作的流程，防止快速点击或
    /// 回调重入造成两次操作交错、互相覆盖活动标签或同时弹出多个对话框。
    /// </summary>
    public sealed class AsyncOperationGate
    {
        private readonly AsyncLocal<bool> _owned = new();
        private int _busy;

        public bool IsBusy => Volatile.Read(ref _busy) != 0;

        /// <summary>
        /// 尝试进入操作。当前异步调用链已持有闸门时直接返回 true（嵌套辅助调用），
        /// 其他并发调用链返回 false 且不改变持有状态。
        /// </summary>
        public bool TryEnter(out IDisposable lease)
        {
            if (_owned.Value)
            {
                lease = NoopLease.Instance;
                return true;
            }
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            {
                lease = null;
                return false;
            }
            _owned.Value = true;
            lease = new Lease(this);
            return true;
        }

        private void Exit()
        {
            _owned.Value = false;
            Volatile.Write(ref _busy, 0);
        }

        private sealed class Lease : IDisposable
        {
            private AsyncOperationGate _gate;

            public Lease(AsyncOperationGate gate)
            {
                _gate = gate;
            }

            public void Dispose()
            {
                AsyncOperationGate gate = Interlocked.Exchange(ref _gate, null);
                if (gate != null) gate.Exit();
            }
        }

        private sealed class NoopLease : IDisposable
        {
            public static readonly NoopLease Instance = new();

            public void Dispose()
            {
            }
        }
    }
}
