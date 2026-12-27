using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>确认对话框结果：区分“用户选择取消”与“对话框显示失败”。</summary>
    public sealed class ConfirmResult
    {
        public bool Ok { get; set; }
        /// <summary>非空表示对话框未能显示（而不是用户取消）。</summary>
        public string Error { get; set; }
    }

    /// <summary>三按钮确认框的选择结果：把“取消/关闭/Esc”与两个前进选项分开。</summary>
    public enum ConfirmChoice
    {
        /// <summary>未作出选择（点了关闭按钮、按 Esc 或对话框显示失败）。</summary>
        None = 0,
        Primary = 1,
        Secondary = 2
    }

    /// <summary>三按钮确认框结果。</summary>
    public sealed class ConfirmOutcome
    {
        public ConfirmChoice Choice { get; set; }
        /// <summary>非空表示对话框未能显示；此时 Choice 为 None，调用方不能当成“用户选了取消”。</summary>
        public string Error { get; set; }
    }

    /// <summary>ContentDialog 封装：提示、确认、文本输入。</summary>
    public static class DialogHelper
    {
        // WinUI 同一时刻只允许一个 ContentDialog；排队避免叠开时抛 E_ASYNC_OPERATION_NOT_STARTED。
        private static readonly SemaphoreSlim Gate = new(1, 1);
        private static int _openDialogs;

        /// <summary>当前是否有 ContentDialog 正在显示（用于全局快捷键让位给模态对话框）。</summary>
        public static bool HasOpenDialog
        {
            get { return Volatile.Read(ref _openDialogs) > 0; }
        }

        private static async Task<ContentDialogResult> ShowSerializedAsync(ContentDialog dialog,
            Action<string> onError)
        {
            await Gate.WaitAsync();
            try
            {
                Interlocked.Increment(ref _openDialogs);
                try
                {
                    return await dialog.ShowAsync();
                }
                catch (Exception ex)
                {
                    // 不再把显示失败伪装成“用户取消”，调用方可通过 onError 给出明确提示。
                    CrashLog.Note("ShowSerializedAsync", dialog?.Title + " :: " + ex);
                    onError?.Invoke(UserErrorText.Describe(ex, "显示对话框"));
                    return ContentDialogResult.None;
                }
                finally
                {
                    Interlocked.Decrement(ref _openDialogs);
                }
            }
            finally
            {
                Gate.Release();
            }
        }
        /// <summary>串行显示自定义 ContentDialog（供需要自定义按钮逻辑的调用方使用）。</summary>
        public static Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
        {
            return ShowSerializedAsync(dialog, null);
        }

        /// <summary>串行显示自定义 ContentDialog；显示失败时通过 onError 报告原因。</summary>
        public static Task<ContentDialogResult> ShowAsync(ContentDialog dialog, Action<string> onError)
        {
            return ShowSerializedAsync(dialog, onError);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

        public static async Task ShowMessageAsync(XamlRoot root, string title, string message, string closeText = "确定")
        {
            ContentDialog dialog = new()
            {
                XamlRoot = root,
                Title = title,
                CloseButtonText = closeText,
                DefaultButton = ContentDialogButton.Close,
                Content = CreateMessageContent(message)
            };
            string error = null;
            await ShowSerializedAsync(dialog, (string reason) => { error = reason; });
            if (string.IsNullOrEmpty(error)) return;
            // 错误提示本身无法以 ContentDialog 显示时不能静默丢失：写诊断日志并退回系统消息框。
            CrashLog.Note("ShowMessageAsync", title + " :: " + error);
            ShowNativeMessage(title, message);
        }

        private static void ShowNativeMessage(string title, string message)
        {
            try
            {
                string body = string.IsNullOrEmpty(title) ? (message ?? "") : title + "\n\n" + (message ?? "");
                MessageBoxW(IntPtr.Zero, body, "班级排座系统", 0x10);
            }
            catch (Exception ex)
            {
                CrashLog.Note("ShowNativeMessage", ex?.ToString() ?? "");
            }
        }

        public static async Task<bool> ConfirmAsync(XamlRoot root, string title, string message,
            string primaryText = "确定", bool destructive = false)
        {
            ConfirmResult result = await ConfirmWithErrorAsync(root, title, message, primaryText, destructive);
            return result.Ok;
        }

        /// <summary>确认对话框；若对话框本身无法显示，Error 会给出原因而不是静默当作取消。</summary>
        public static async Task<ConfirmResult> ConfirmWithErrorAsync(XamlRoot root, string title, string message,
            string primaryText = "确定", bool destructive = false)
        {
            ContentDialog dialog = new()
            {
                XamlRoot = root,
                Title = title,
                Content = CreateMessageContent(message),
                PrimaryButtonText = primaryText,
                CloseButtonText = "取消"
            };
            if (destructive)
            {
                dialog.PrimaryButtonStyle = Application.Current.Resources["DangerButtonStyle"] as Style;
                // 破坏性操作默认聚焦“取消”，避免回车误触。
                dialog.DefaultButton = ContentDialogButton.Close;
            }
            else
            {
                dialog.DefaultButton = ContentDialogButton.Primary;
            }
            string error = null;
            ContentDialogResult result = await ShowSerializedAsync(dialog, (string message2) => { error = message2; });
            ConfirmResult outcome = new()
            {
                Ok = result == ContentDialogResult.Primary,
                Error = error
            };
            return outcome;
        }

        /// <summary>
        /// 三按钮确认框：主按钮执行破坏性动作、次按钮执行“较温和的另一条前进路径”、
        /// 关闭按钮（含 Esc）表示什么都不做。用于旧口径把“取消”当成一种前进路径的场景
        /// （如切换数据目录时“取消=仍然切换但不复制”）。
        /// <paramref name="destructive"/> 为真时主按钮用危险样式且默认聚焦“取消”，避免回车误触。
        /// </summary>
        public static async Task<ConfirmOutcome> ConfirmWithOptionsAsync(XamlRoot root, string title,
            string message, string primaryText, string secondaryText, string closeText, bool destructive)
        {
            ContentDialog dialog = new()
            {
                XamlRoot = root,
                Title = title,
                Content = CreateMessageContent(message),
                PrimaryButtonText = primaryText,
                SecondaryButtonText = secondaryText,
                CloseButtonText = string.IsNullOrWhiteSpace(closeText) ? "取消" : closeText
            };
            if (destructive)
            {
                dialog.PrimaryButtonStyle = Application.Current.Resources["DangerButtonStyle"] as Style;
                dialog.DefaultButton = ContentDialogButton.Close;
            }
            else
            {
                dialog.DefaultButton = ContentDialogButton.Primary;
            }
            string error = null;
            ContentDialogResult result = await ShowSerializedAsync(dialog, (string message2) => { error = message2; });
            ConfirmChoice choice = result switch
            {
                ContentDialogResult.Primary => ConfirmChoice.Primary,
                ContentDialogResult.Secondary => ConfirmChoice.Secondary,
                _ => ConfirmChoice.None
            };
            ConfirmOutcome outcome = new()
            {
                Choice = choice,
                Error = error
            };
            return outcome;
        }

        private static TextBlock CreateMessageContent(string message)
        {
            return new TextBlock
            {
                Text = message ?? "",
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 520
            };
        }

        // async void 事件入口用同一操作名防重入，避免反复点击重复弹窗或重复写入。
        private static readonly HashSet<string> ActiveActions = new(StringComparer.Ordinal);

        /// <summary>
        /// 受保护地执行 async void 事件逻辑：异常写入崩溃日志并提示用户，
        /// 而不是让异常逃逸到 XAML 未处理异常边界。不做重入限制，适合需要逐次响应的事件。
        /// </summary>
        public static async Task RunSafeAsync(XamlRoot root, string actionName, Func<Task> action)
        {
            if (action == null) return;
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                await ReportActionErrorAsync(root, actionName, ex);
            }
        }

        /// <summary>
        /// 异常兜底执行的动作名枚举版（第 61 轮）：错误框标题与崩溃日志标签都取
        /// <see cref="ClassActions.Name"/>，与拦截语、撤销栈同一处说法。
        /// </summary>
        public static Task RunSafeAsync(XamlRoot root, ClassAction actionName, Func<Task> action)
        {
            return RunSafeAsync(root, ClassActions.Name(actionName), action);
        }

        private static async Task ReportActionErrorAsync(XamlRoot root, string actionName, Exception ex)
        {
            try
            {
                string logPath = CrashLog.Write(ex, actionName);
                string message = "操作失败：" + DescribeError(ex);
                if (!string.IsNullOrEmpty(logPath))
                    message += "\n\n错误日志已保存到：\n" + logPath;
                await ShowMessageAsync(root, actionName ?? "操作失败", message);
            }
            catch (Exception noteEx)
            {
                // 提示失败时绝不能再次抛出异常；至少留下日志。
                CrashLog.Note("ReportActionErrorAsync", noteEx?.ToString() ?? "");
            }
        }

        private static string DescribeError(Exception ex)
        {
            return UserErrorText.Describe(ex, "完成操作");
        }

        /// <summary>
        /// 受保护地执行 async void 事件逻辑：同一操作重入直接忽略，异常写入崩溃日志并提示用户，
        /// 而不是让异常逃逸到 XAML 未处理异常边界。
        /// </summary>
        public static async Task RunGuardedAsync(XamlRoot root, string actionName, Func<Task> action)
        {
            if (action == null) return;
            string key = actionName ?? "";
            lock (ActiveActions)
            {
                if (!ActiveActions.Add(key)) return;
            }
            try
            {
                await RunSafeAsync(root, actionName, action);
            }
            finally
            {
                lock (ActiveActions)
                {
                    ActiveActions.Remove(key);
                }
            }
        }

        /// <summary>
        /// 动作名枚举版（第 61 轮）：标题与重入键都取 <see cref="ClassActions.Name"/>，
        /// 新入口不能再就地写一条只属于自己的动作名。运行时合成的名字（如「启用第 3 排座位」）
        /// 仍走 <see cref="RunGuardedAsync(XamlRoot, string, Func{Task})"/>。
        /// </summary>
        public static Task RunGuardedAsync(XamlRoot root, ClassAction actionName, Func<Task> action)
        {
            return RunGuardedAsync(root, ClassActions.Name(actionName), action);
        }

        /// <summary>
        /// 对话框标题/动作名的枚举转发（第 61 轮）：标题只能取 <see cref="ClassActions.Name"/>，
        /// 与拦截语、撤销栈、菜单项同一处说法；输出的标题文字与本轮之前的字面量逐字相同。
        /// </summary>
        public static Task ShowMessageAsync(XamlRoot root, ClassAction title, string message,
            string closeText = "确定")
        {
            return ShowMessageAsync(root, ClassActions.Name(title), message, closeText);
        }

        /// <summary>确认对话框的动作名枚举版。</summary>
        public static Task<bool> ConfirmAsync(XamlRoot root, ClassAction title, string message,
            string primaryText = "确定", bool destructive = false)
        {
            return ConfirmAsync(root, ClassActions.Name(title), message, primaryText, destructive);
        }

        /// <summary>带错误回传的确认对话框动作名枚举版。</summary>
        public static Task<ConfirmResult> ConfirmWithErrorAsync(XamlRoot root, ClassAction title, string message,
            string primaryText = "确定", bool destructive = false)
        {
            return ConfirmWithErrorAsync(root, ClassActions.Name(title), message, primaryText, destructive);
        }

        /// <summary>文本输入对话框的动作名枚举版。</summary>
        public static Task<string> InputAsync(XamlRoot root, ClassAction title, string label, string initial,
            string requiredError = null)
        {
            return InputAsync(root, ClassActions.Name(title), label, initial, requiredError);
        }

        /// <summary>
        /// 文本输入对话框。传入 <paramref name="requiredError"/> 时要求内容非空白：
        /// 校验失败不关闭对话框，在输入框下方就地提示并重新聚焦输入框。
        /// 留空用于“恢复默认名称/目录”的场景时省略该参数。
        /// </summary>
        public static async Task<string> InputAsync(XamlRoot root, string title, string label, string initial,
            string requiredError = null)
        {
            TextBox box = new()
            {
                Text = initial ?? "",
                Header = label,
                MinWidth = 320
            };
            TextBlock error = new()
            {
                Foreground = Visuals.Brush(Visuals.Palette(root?.Content as FrameworkElement).VisionAlert),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };
            AutomationProperties.SetLiveSetting(error, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            StackPanel content = new() { Spacing = 6 };
            content.Children.Add(box);
            content.Children.Add(error);

            ContentDialog dialog = new()
            {
                XamlRoot = root,
                Title = title,
                Content = content,
                PrimaryButtonText = "确定",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            };
            box.TextChanged += (_, _) =>
            {
                if (error.Visibility == Visibility.Visible)
                    error.Visibility = Visibility.Collapsed;
            };
            dialog.PrimaryButtonClick += (_, args) =>
            {
                if (requiredError == null || !string.IsNullOrWhiteSpace(box.Text)) return;
                error.Text = requiredError;
                error.Visibility = Visibility.Visible;
                content.UpdateLayout();
                box.Focus(FocusState.Programmatic);
                box.SelectAll();
                error.StartBringIntoView();
                args.Cancel = true;
            };
            dialog.Opened += (_, _) =>
            {
                box.Focus(FocusState.Programmatic);
                box.SelectAll();
            };
            ContentDialogResult result = await ShowSerializedAsync(dialog, null);
            if (result != ContentDialogResult.Primary) return null;
            return box.Text;
        }
    }
}
