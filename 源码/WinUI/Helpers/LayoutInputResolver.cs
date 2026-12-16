using System;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 教室布局输入框的纯数值解析：数值框被清空（NaN/无穷）时回退到当前已应用布局的对应值，
    /// 保证预览、应用布局与恢复默认同桌分组采用同一套“空缺=保持当前值”口径。
    /// </summary>
    public static class LayoutInputResolver
    {
        public static int Resolve(double value, int currentValue)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return currentValue;
            return (int)Math.Round(value);
        }
    }
}
