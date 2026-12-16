using System;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 撤销/重做保存点跟踪器：每次保存生成新的保存令牌，
    /// 只有携带当前保存令牌的状态才被视为“已保存”，避免撤销回旧保存点或重做跨过保存后误显示干净。
    /// </summary>
    public sealed class UndoSavePoint
    {
        private long _nextToken = 1;
        private long _savedToken;

        public UndoSavePoint()
        {
            _savedToken = _nextToken++;
        }

        /// <summary>当前有效保存点令牌。</summary>
        public long SavedToken => _savedToken;

        /// <summary>为当前文档状态生成撤销快照令牌：仅未修改状态继承当前保存点。</summary>
        public long TokenForCurrentState(bool isDirty)
        {
            return isDirty ? 0 : _savedToken;
        }

        /// <summary>成功保存到文件后调用，旧保存点立即失效。</summary>
        public void MarkSaved()
        {
            _savedToken = _nextToken++;
        }

        /// <summary>载入/切换班级后调用，清空旧文档保存点。</summary>
        public void Reset()
        {
            _savedToken = _nextToken++;
        }

        /// <summary>判断某个撤销快照是否正好对应当前保存点。</summary>
        public bool IsSaved(long stateToken)
        {
            return stateToken != 0 && stateToken == _savedToken;
        }
    }
}
