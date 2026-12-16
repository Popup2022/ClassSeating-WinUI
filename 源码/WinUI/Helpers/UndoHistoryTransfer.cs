using System;
using System.Collections.Generic;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 撤销/重做栈导出与恢复：数组按栈顶到栈底顺序保存，
    /// 用于切换标签页时把当前文档的撤销历史挂回对应标签，避免切换丢失或顺序颠倒。
    /// </summary>
    public static class UndoHistoryTransfer
    {
        public static T[] Export<T>(Stack<T> stack)
        {
            return stack == null ? Array.Empty<T>() : stack.ToArray();
        }

        public static void Import<T>(Stack<T> stack, T[] items)
        {
            if (stack == null) return;
            stack.Clear();
            if (items == null) return;
            for (int i = items.Length - 1; i >= 0; i--)
                stack.Push(items[i]);
        }
    }
}
