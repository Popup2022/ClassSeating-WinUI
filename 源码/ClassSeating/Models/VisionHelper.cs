using System;
using System.Collections.Generic;
using System.Globalization;

namespace ClassSeating.Models
{
    /// <summary>
    /// 视力辅助：视力统一使用标准对数视力表的绝对数值（5.0、4.9、4.8……）。
    /// 数值越大越好，5.0 及以上视为正常，数值越小近视越严重。
    /// </summary>
    public static class VisionHelper
    {
        public const double MinValue = 3.0;
        public const double MaxValue = 5.3;
        public const double NormalValue = 5.0;
        /// <summary>未填写时的默认值（视为正常）</summary>
        public const double DefaultValue = 5.0;

        /// <summary>
        /// 把任意输入（"5.0"、"4.9"、"5"、"1.0"旧写法）解析为绝对数值，失败返回 fallback
        /// </summary>
        public static double Parse(string text, double fallback)
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            // 与 TryParse 保持同一严格范围：越界/非正/非法文本都必须回退，
            // 避免损坏文件中的 Vision=0、Vision=9.9 被静默钳位成 3.0/5.3 并参与规则判定。
            return TryParse(text, out double value) ? value : fallback;
        }

        /// <summary>
        /// 严格解析视力输入；空值、非数字、NaN/Inf 或超出 3.0–5.3 的值返回 false。
        /// 兼容 0.1–2.0 的旧小数写法，换算后仍超范围时同样返回 false。
        /// </summary>
        public static bool TryParse(string text, out double value)
        {
            value = DefaultValue;
            string normalized = RuleInput.NormalizeSyntax(text);
            if (normalized.Length == 0) return false;
            if (!TryParseNumber(normalized, out double v) || double.IsNaN(v) || double.IsInfinity(v))
                return false;
            // 兼容旧的小数记录（0.1~2.0）：换算后先四舍五入再判上限，
            // 否则 2.0 → 5.301 会被 5.3 的严格上限误判为无效（与 Parse 的钳位结果矛盾）。
            if (v > 0 && v < MinValue)
            {
                v = Math.Round(5.0 + Math.Log10(v), 1);
                if (v < MinValue || v > MaxValue) return false;
            }
            else
            {
                if (v < MinValue || v > MaxValue) return false;
                v = Math.Round(v, 1);
            }
            value = v;
            return true;
        }

        public static double Parse(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return DefaultValue;
            if (value <= 0) return DefaultValue;
            if (value > 0 && value < MinValue) value = 5.0 + Math.Log10(value);
            if (value < MinValue) value = MinValue;
            if (value > MaxValue) value = MaxValue;
            return Math.Round(value, 1);
        }

        /// <summary>
        /// 标准显示格式：5.0 / 4.9
        /// </summary>
        public static string Format(double v)
        {
            return Parse(v).ToString("0.0", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 带分级的完整描述：4.9（轻度近视）
        /// </summary>
        public static string Describe(double v)
        {
            return Format(v) + "（" + Category(v) + "）";
        }

        /// <summary>
        /// 视力分级名称
        /// </summary>
        public static string Category(double v)
        {
            double val = Parse(v);
            if (val >= 5.0) return "正常";
            if (val >= 4.8) return "轻度近视";
            if (val >= 4.3) return "中度近视";
            return "重度近视";
        }

        /// <summary>
        /// 分级序号：0 正常 / 1 轻度 / 2 中度 / 3 重度（用于统计分档）
        /// </summary>
        public static int Band(double v)
        {
            double val = Parse(v);
            if (val >= 5.0) return 0;
            if (val >= 4.8) return 1;
            if (val >= 4.3) return 2;
            return 3;
        }

        public static string BandName(int band)
        {
            return band switch
            {
                0 => "正常(≥5.0)",
                1 => "轻度(4.8-4.9)",
                2 => "中度(4.3-4.7)",
                3 => "重度(<4.3)",
                _ => "未填写",
            };
        }

        /// <summary>
        /// 解析 "4.6-4.9" 或 "4.9" 形式的视力范围（规范化全角/空格/倒序，缺失端点或多余分段判为错误）。
        /// </summary>
        public static bool TryParseRange(string text, out double min, out double max)
        {
            min = MinValue;
            max = MaxValue;
            string t = RuleInput.NormalizeRangeSyntax(text);
            if (t.Length == 0) return false;
            string[] parts = t.Split('-');
            if (parts.Length == 1)
            {
                if (!TryParse(parts[0], out double v)) return false;
                min = v;
                max = v;
                return true;
            }
            if (parts.Length == 2)
            {
                if (!TryParse(parts[0], out double a)) return false;
                if (!TryParse(parts[1], out double b)) return false;
                min = Math.Min(a, b);
                max = Math.Max(a, b);
                return true;
            }
            return false;
        }

        /// <summary>
        /// 兼容小数点句点与逗号两种写法，避免不同区域设置下解析失败。
        /// </summary>
        private static bool TryParseNumber(string text, out double value)
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                || double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value);
        }

        public static string FormatRange(double min, double max)
        {
            if (Math.Abs(min - max) < 0.05) return Format(min);
            return Format(min) + "-" + Format(max);
        }

        /// <summary>
        /// 视力是否可以视为“需要前排关照”（中度及以下）
        /// </summary>
        public static bool NeedsFrontRow(double v)
        {
            return Parse(v) < 4.8;
        }
    }
}
