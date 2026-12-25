using System;
using System.Diagnostics;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 帮助/关于与设置页外部链接的打开方式：不再依赖 HyperlinkButton 的默认导航。
    /// 默认导航在“没有关联浏览器、协议被系统拦截”时既不报错也没有提示，点了像是失灵；
    /// 这里统一为自己打开 + 失败给可读原因，并把链接地址放进悬停与读屏说明，便于手动复制。
    /// 纯判定与文案部分可回归，真正启动浏览器的调用留在页面里。
    /// </summary>
    public static class ExternalLinkOpener
    {
        /// <summary>作者 B 站主页（关于对话框与设置页“关于”卡片共用同一地址）。</summary>
        public const string AuthorProfileUrl = "https://space.bilibili.com/3493136462514282";

        /// <summary>链接显示文本（与教程/说明里的写法保持一致，不含协议头便于阅读）。</summary>
        public const string AuthorProfileLabel = "B 站主页：space.bilibili.com/3493136462514282";

        /// <summary>链接悬停与读屏说明：先说做什么，再给出完整地址便于手动访问。</summary>
        public static string LinkTooltip(string url)
        {
            string target = (url ?? "").Trim();
            return target.Length == 0
                ? "在默认浏览器中打开链接"
                : "在默认浏览器中打开：" + target;
        }

        /// <summary>空地址不启动进程，直接给出原因。</summary>
        public static bool CanOpen(string url)
        {
            return !string.IsNullOrWhiteSpace(url);
        }

        /// <summary>
        /// 用系统默认方式打开链接；失败时返回可读原因（不抛到界面线程，避免“点链接把程序带崩”）。
        /// </summary>
        public static bool TryOpen(string url, out string error)
        {
            error = "";
            if (!CanOpen(url))
            {
                error = "链接地址为空";
                return false;
            }
            try
            {
                Process.Start(new ProcessStartInfo(url.Trim()) { UseShellExecute = true })?.Dispose();
                return true;
            }
            catch (Exception ex)
            {
                error = UserErrorText.Describe(ex, "打开链接", url);
                return false;
            }
        }

        /// <summary>
        /// 打开失败的提示：写清是哪个链接与原因，并给出手动入口，
        /// 与教程/说明里“路径打不开要说清”的口径一致。
        /// </summary>
        public static string FailureNote(string url, string error)
        {
            string target = (url ?? "").Trim();
            if (target.Length == 0) target = "外部链接";
            string reason = (error ?? "").Trim();
            return reason.Length == 0
                ? "无法用浏览器打开链接：" + target + "，可在浏览器中手动访问该地址。"
                : "无法用浏览器打开链接：" + target + "（" + reason + "），可在浏览器中手动访问该地址。";
        }
    }
}
