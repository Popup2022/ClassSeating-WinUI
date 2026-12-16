using System;

namespace ClassSeating.WinUI.Helpers
{
    public enum InlineRenameTextAction
    {
        None,
        Continue,
        RevertToOriginal
    }

    public enum InlineRenameFinishAction
    {
        None,
        Commit,
        Drop
    }

    /// <summary>
    /// 内联编辑会话状态机：把一次连续输入合并为单个撤销步骤。
    /// 会话期间只记录起始名称与原始脏状态，结束时若内容回到起始名称则丢弃（不改撤销栈与重做栈），
    /// 否则提交为一次“修改班级名称”。
    /// </summary>
    public sealed class InlineRenameSession
    {
        public bool IsActive { get; private set; }
        public string OriginalName { get; private set; }
        public bool OriginalDirty { get; private set; }

        /// <summary>开始一次编辑会话；会话已在进行时不覆盖原始名称与脏状态。</summary>
        public void Begin(string originalName, bool originalDirty)
        {
            if (IsActive) return;
            OriginalName = originalName ?? "";
            OriginalDirty = originalDirty;
            IsActive = true;
        }

        /// <summary>把当前文本与起始名称比较（序数比较，保留首尾空白等实际输入）。</summary>
        public InlineRenameTextAction ClassifyText(string text)
        {
            if (!IsActive) return InlineRenameTextAction.None;
            return IsAtOriginal(text)
                ? InlineRenameTextAction.RevertToOriginal
                : InlineRenameTextAction.Continue;
        }

        public bool IsAtOriginal(string text)
        {
            return string.Equals(OriginalName ?? "", text ?? "", StringComparison.Ordinal);
        }

        /// <summary>结束会话：内容不同于起始名称则提交一次撤销记录，否则丢弃。</summary>
        public InlineRenameFinishAction Finish(string currentName)
        {
            if (!IsActive) return InlineRenameFinishAction.None;
            InlineRenameFinishAction action = IsAtOriginal(currentName)
                ? InlineRenameFinishAction.Drop
                : InlineRenameFinishAction.Commit;
            Reset();
            return action;
        }

        /// <summary>不提交任何撤销记录地结束会话（切换班级等场景）。</summary>
        public void Cancel()
        {
            Reset();
        }

        private void Reset()
        {
            IsActive = false;
            OriginalName = null;
            OriginalDirty = false;
        }
    }
}
