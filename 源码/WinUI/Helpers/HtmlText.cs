namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 导出的 HTML（可打印座位表、排座报告）共用的文本转义（纯函数）。
    /// 两份网页以前各写一份转义，出现单边漏转义时只有其中一份会被名字里的尖括号破坏。
    /// </summary>
    public static class HtmlText
    {
        /// <summary>转义 &amp; &lt; &gt; 与双引号；空串原样返回，供直接拼进标签与属性。</summary>
        public static string Encode(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
                .Replace("\"", "&quot;");
        }
    }
}
