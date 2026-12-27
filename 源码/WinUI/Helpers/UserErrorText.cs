using System;
using System.IO;
using System.Security;
using ClassSeating.Services;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 把异常转换为可展示给用户的中文说明：文件访问异常保留已有的友好提示，
    /// 其余未预期异常不再直接暴露 .NET/WinRT 内部异常文本。
    /// </summary>
    public static class UserErrorText
    {
        public const string GenericFailure =
            "程序遇到未预期的错误，操作未完成。请稍后重试；如问题持续出现，请查看错误日志。";
        public const string UnknownFailure = "程序遇到未知错误，操作未完成。请稍后重试。";

        /// <summary>
        /// 动作名枚举版（第 61 轮）：错误说明里的动作名与拦截语、撤销栈同一处取值；
        /// 传入的字面量不变，因此用户可见文字逐字相同。
        /// </summary>
        public static string Describe(Exception ex, ClassAction action, string filePath = null)
        {
            return Describe(ex, ClassActions.Name(action), filePath);
        }

        public static string Describe(Exception ex, string action = "完成操作", string filePath = null)
        {
            if (ex == null) return UnknownFailure;
            // FriendlyFileIOException / ClassFileException / InvalidDataException 的消息由本程序生成，
            // 已经是可直接展示的中文说明，必须先于 IOException 分支判断。
            if (ex is FriendlyFileIOException || ex is ClassFileException || ex is InvalidDataException)
            {
                string friendly = ex.Message?.Trim();
                return string.IsNullOrEmpty(friendly) ? GenericFailure : friendly;
            }
            if (ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException)
                return ClassFileService.DescribeFileError(ex, action, filePath);
            if (ex is OperationCanceledException)
                return "操作已取消。";
            return GenericFailure;
        }
    }
}
