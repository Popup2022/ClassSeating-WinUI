using Windows.ApplicationModel.DataTransfer;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>剪贴板写入：统一 Flush，保证应用退出后内容仍可粘贴。</summary>
    public static class ClipboardHelper
    {
        public static bool SetText(string text)
        {
            try
            {
                DataPackage package = new();
                package.SetText(text ?? "");
                Clipboard.SetContent(package);
                Clipboard.Flush();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
