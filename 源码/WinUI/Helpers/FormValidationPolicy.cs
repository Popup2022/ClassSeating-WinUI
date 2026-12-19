using System;
using System.Collections.Generic;
using System.Globalization;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 表单数值字段的校验与提示口径：教室布局数字框、设置页数字项的越界值、非法文本与
    /// “留空=沿用当前值”说明集中在这里，页面与回归用例共用同一判断，避免同一类输入
    /// 在不同页面一会儿被控件静默改写、一会儿报不同文案。
    /// 本类只做提示与取值判断，不参与评分、规则评价与文件读写语义。
    /// </summary>
    public static class FormValidationPolicy
    {
        /// <summary>排数/列数的允许范围（与“应用布局”一致，超出即提示，不由控件静默改写）。</summary>
        public const int MinGridSize = 1;
        public const int MaxGridSize = 60;

        /// <summary>每桌人数的允许范围：模型与 .seat 文件都允许 1（每列单独成桌），界面下限不得低于模型。</summary>
        public const int MinPerDesk = 1;
        public const int MaxPerDesk = 6;

        /// <summary>数值框是否处于“留空”状态（NaN/无穷），留空按口径视为沿用当前值而非错误。</summary>
        public static bool IsBlank(double value)
        {
            return double.IsNaN(value) || double.IsInfinity(value);
        }

        /// <summary>把数值写成提示里最短的样式：6 不带小数点，6.5 保留一位。</summary>
        public static string FormatNumber(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return "";
            double rounded = Math.Round(value);
            if (Math.Abs(value - rounded) < 0.0001)
                return ((long)rounded).ToString(CultureInfo.InvariantCulture);
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        /// <summary>越界数值的字段提示；留空或在范围内返回空串。</summary>
        public static string OutOfRangeHint(string label, double value, int min, int max)
        {
            if (IsBlank(value)) return "";
            if (value >= min && value <= max) return "";
            return FieldLabel(label) + "只能填 " + min + "–" + max + " 之间的整数（当前 "
                + FormatNumber(value) + "），请修改后再应用。";
        }

        /// <summary>框内文本是否可当作数值（容忍千分位与首尾空格，与“留空”区分）。</summary>
        public static bool ParsesAsNumber(string text)
        {
            string trimmed = (text ?? "").Trim();
            if (trimmed.Length == 0) return false;
            string probe = trimmed.Replace(",", "").Replace(" ", "");
            return double.TryParse(probe, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                && !double.IsNaN(parsed) && !double.IsInfinity(parsed);
        }

        /// <summary>
        /// 框里是文本但不是数字的提示：校验模式关闭后，这类输入会留在框里、但数值仍是上一次的有效值，
        /// 提交时等于悄悄丢弃了用户刚打的内容，必须给出可读原因并要求改成数字或留空。
        /// 留空不算错误（按口径视为沿用当前值）。
        /// </summary>
        public static string InvalidNumberHint(string label, string text)
        {
            string trimmed = (text ?? "").Trim();
            if (trimmed.Length == 0) return "";
            if (ParsesAsNumber(trimmed)) return "";
            return FieldLabel(label) + "需要填写数字（当前输入“" + trimmed
                + "”无法识别），请改成数字或留空以保持当前值。";
        }

        /// <summary>讲台宽度超过列数时的提示；旧口径会静默按列数取小，现改为写明冲突字段。</summary>
        public static string PodiumWidthHint(int podium, int columns)
        {
            if (podium <= 0 || columns <= 0 || podium <= columns) return "";
            return "讲台宽度不能超过列数（当前 " + columns + " 列，填的是 " + podium
                + "），请把讲台宽度改到不超过列数，或先增加列数。";
        }

        /// <summary>
        /// 按界面上的字段顺序找出第一个有问题的数值字段，返回提示语并通过 <paramref name="badField"/>
        /// 指出该聚焦哪个框（rows/cols/podium/perDesk）。一次只报一处，避免多条提示互相遮挡。
        /// 每个字段同时给出数值与框内文本：文本不是数字与留空是两种不同口径，必须分开说明。
        /// </summary>
        public static string FirstLayoutError(double rows, string rowsText, double cols, string colsText,
            double podium, string podiumText, double perDesk, string perDeskText,
            bool deskmatesOn, out string badField)
        {
            badField = null;
            string error = InvalidNumberHint("排数", rowsText);
            if (!string.IsNullOrEmpty(error)) { badField = "rows"; return error; }
            error = OutOfRangeHint("排数", rows, MinGridSize, MaxGridSize);
            if (!string.IsNullOrEmpty(error)) { badField = "rows"; return error; }
            error = InvalidNumberHint("每排列数", colsText);
            if (!string.IsNullOrEmpty(error)) { badField = "cols"; return error; }
            error = OutOfRangeHint("每排列数", cols, MinGridSize, MaxGridSize);
            if (!string.IsNullOrEmpty(error)) { badField = "cols"; return error; }
            error = InvalidNumberHint("讲台宽度", podiumText);
            if (!string.IsNullOrEmpty(error)) { badField = "podium"; return error; }
            error = OutOfRangeHint("讲台宽度", podium, 0, MaxGridSize);
            if (!string.IsNullOrEmpty(error)) { badField = "podium"; return error; }
            int colCount = Clamped(cols, MinGridSize, MaxGridSize);
            int podiumCount = IsBlank(podium) ? -1 : (int)Math.Round(podium);
            if (podiumCount > colCount)
            {
                badField = "podium";
                return PodiumWidthHint(podiumCount, colCount);
            }
            if (deskmatesOn)
            {
                error = InvalidNumberHint("每桌人数", perDeskText);
                if (!string.IsNullOrEmpty(error)) { badField = "perDesk"; return error; }
                error = OutOfRangeHint("每桌人数", perDesk, MinPerDesk, MaxPerDesk);
                if (!string.IsNullOrEmpty(error)) { badField = "perDesk"; return error; }
            }
            return "";
        }

        /// <summary>把数值钳到范围内（仅在已通过字段校验后用于兜底）。</summary>
        public static int Clamped(double value, int min, int max)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return min;
            double rounded = Math.Round(value);
            if (rounded < min) return min;
            if (rounded > max) return max;
            return (int)rounded;
        }

        /// <summary>数值框留空时的说明：拼在应用结果后面，避免用户以为留空等于改成 0。</summary>
        public static string BlankKeepNote(string label, bool blank, string keptValue)
        {
            if (!blank) return "";
            return FieldLabel(label) + "留空，沿用当前 " + keptValue;
        }

        /// <summary>把若干条说明合成一句括号备注；没有内容时返回空串。</summary>
        public static string JoinNotes(IEnumerable<string> notes)
        {
            List<string> parts = [];
            if (notes != null)
            {
                foreach (string note in notes)
                {
                    if (string.IsNullOrWhiteSpace(note)) continue;
                    parts.Add(note.Trim());
                }
            }
            if (parts.Count == 0) return "";
            return "（" + string.Join("；", parts.ToArray()) + "）";
        }

        /// <summary>设置页数值项的允许范围文案：让用户知道数字被按边界生效前，边界是多少。</summary>
        public static string RangeCaption(int min, int max, string unit)
        {
            string caption = "允许 " + min + "–" + max;
            string trimmedUnit = (unit ?? "").Trim();
            if (trimmedUnit.Length > 0) caption += " " + trimmedUnit;
            return caption;
        }

        /// <summary>把设置值钳到允许范围。</summary>
        public static int ClampSetting(int value, int min, int max)
        {
            if (max < min) max = min;
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        /// <summary>
        /// 设置项越界输入的说明：填写值与生效值不同才提示，避免每次改动都冒出一句无关说明。
        /// </summary>
        public static string ClampedSettingHint(string title, int typed, int min, int max, int applied)
        {
            if (typed == applied) return "";
            string name = string.IsNullOrWhiteSpace(title) ? "该项" : title.Trim();
            return "“" + name + "”填写的 " + typed + " 超出允许范围 " + min + "–" + max
                + "，已按 " + applied + " 生效。";
        }

        /// <summary>最小/最大座位宽互相牵制：抬高最小值会把最大值一起抬上去，必须说明动了哪一项。</summary>
        public static string SeatWidthPairHint(int minSeatWidth, int maxSeatWidth, int previousMax)
        {
            if (maxSeatWidth == previousMax) return "";
            return "最小座位宽不能超过最大座位宽，“最大座位宽”已同步为 " + maxSeatWidth
                + "（当前最小 " + minSeatWidth + "）。";
        }

        private static string FieldLabel(string label)
        {
            return string.IsNullOrWhiteSpace(label) ? "该数值" : label.Trim();
        }
    }
}
