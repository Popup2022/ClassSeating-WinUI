using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace ClassSeating.WinUI
{
    /// <summary>
    /// WinUI 3 应用入口（单实例：第二次启动会把参数转给已运行窗口并退出）。
    /// </summary>
    public partial class App : Application
    {
        private const string InstanceKey = "ClassSeating.WinUI.Main";
        private Window _window;
        private readonly object _activationLock = new();
        private readonly List<string> _pendingActivations = [];
        private bool _windowReady;

        public App()
        {
            InitializeComponent();
            UnhandledException += App_UnhandledException;
            AppDomain.CurrentDomain.UnhandledException += AppDomain_UnhandledException;
            TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;
        }

        private void AppDomain_UnhandledException(object sender, System.UnhandledExceptionEventArgs e)
        {
            // 后台线程异常无法在 UI 线程提示，至少留下日志。
            try { Helpers.CrashLog.Write(e.ExceptionObject as Exception, "AppDomain.UnhandledException"); }
            catch { }
        }

        private void TaskScheduler_UnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            try { Helpers.CrashLog.Write(e.Exception, "UnobservedTaskException"); }
            catch { }
            e.SetObserved();
        }

        private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            // 先写日志再吞掉异常，保证 async void 入口不会直接结束进程。
            string logPath = Helpers.CrashLog.Write(e.Exception, "UnhandledException");
            e.Handled = true;
            ShowErrorAsync(e.Exception, logPath);
        }

        private async void ShowErrorAsync(Exception ex, string logPath)
        {
            string detail = "操作失败：" + Helpers.UserErrorText.Describe(ex, "完成操作");
            if (!string.IsNullOrEmpty(logPath))
                detail += "\n\n错误日志已保存到：\n" + logPath;
            try
            {
                if (_window != null && _window.Content is FrameworkElement root && root.XamlRoot != null)
                {
                    await Helpers.DialogHelper.ShowMessageAsync(root.XamlRoot, "出现错误", detail);
                    return;
                }
            }
            catch (Exception noteEx)
            {
                Helpers.CrashLog.Note("ShowErrorAsync", noteEx?.ToString() ?? "");
            }
            // 窗口/内容尚未就绪时不能只写日志静默吞掉异常：退回系统消息框确保用户可见。
            ShowNativeError(detail);
        }

        private static void ShowNativeError(string detail)
        {
            try { MessageBoxW(IntPtr.Zero, detail, "班级排座系统", 0x10); }
            catch (Exception ex) { Helpers.CrashLog.Note("ShowNativeError", ex?.ToString() ?? ""); }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

        protected override async void OnLaunched(LaunchActivatedEventArgs args)
        {
            try
            {
                await LaunchAsync(args);
            }
            catch (Exception ex)
            {
                // 窗口尚未创建时 ContentDialog 无法显示，使用系统消息框确保启动失败可见并留下日志。
                string logPath = Helpers.CrashLog.Write(ex, "OnLaunched");
                string message = "程序启动失败：" + Helpers.UserErrorText.Describe(ex, "启动程序");
                if (!string.IsNullOrEmpty(logPath))
                    message += "\n\n错误日志已保存到：\n" + logPath;
                try { MessageBoxW(IntPtr.Zero, message, "班级排座系统", 0x10); }
                catch { }
            }
        }

        private async Task LaunchAsync(LaunchActivatedEventArgs args)
        {
            AppInstance instance = AppInstance.FindOrRegisterForKey(InstanceKey);
            if (!instance.IsCurrent)
            {
                // 未打包应用的 RedirectActivationToAsync 不携带命令行参数，
                // 先把本进程命令行里的 .seat 路径写入交接文件，再转发激活并退出。
                Helpers.ActivationHandoff.WriteSeatPath(MainWindow.FindSeatArgument(null));
                bool redirected = false;
                try
                {
                    await instance.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
                    redirected = true;
                }
                catch (Exception ex)
                {
                    Helpers.CrashLog.Note("RedirectActivation", ex.ToString());
                }
                if (redirected)
                {
                    using (System.Diagnostics.Process self = System.Diagnostics.Process.GetCurrentProcess())
                        self.Kill();
                    return;
                }
                // 转发失败：不静默丢弃文件，回退为本实例正常启动，保证用户双击的 .seat 被打开。
            }

            instance.Activated += OnInstanceActivated;
            _window = new MainWindow(args.Arguments);
            List<string> pending;
            lock (_activationLock)
            {
                _windowReady = true;
                pending = [.. _pendingActivations];
                _pendingActivations.Clear();
            }
            MainWindow readyWindow = _window as MainWindow;
            if (pending.Count > 0 && readyWindow != null)
            {
                readyWindow.DispatcherQueue.TryEnqueue(() =>
                {
                    foreach (string path in pending) readyWindow.HandleActivation(path);
                });
            }
            _window.Activate();
        }

        private void OnInstanceActivated(object sender, AppActivationArguments args)
        {
            string arguments = "";
            if (args != null && args.Kind == ExtendedActivationKind.Launch)
            {
                Windows.ApplicationModel.Activation.LaunchActivatedEventArgs launch =
                    args.Data as Windows.ApplicationModel.Activation.LaunchActivatedEventArgs;
                if (launch != null) arguments = launch.Arguments;
            }
            // 窗口尚未创建完成时不能消费并丢弃交接文件：先暂存，待窗口就绪后补处理。
            List<string> targets = Helpers.ActivationHandoff.TryConsumeAll();
            if (targets.Count == 0 && !string.IsNullOrEmpty(arguments)) targets.Add(arguments);
            if (targets.Count == 0) return;

            MainWindow window = _window as MainWindow;
            if (window == null)
            {
                lock (_activationLock)
                {
                    if (!_windowReady)
                    {
                        _pendingActivations.AddRange(targets);
                        return;
                    }
                }
                // 窗口已就绪但类型异常：忽略，避免崩溃。
                return;
            }
            // Activated 回调不在 UI 线程，切回 UI 线程后再操作窗口与文件。
            window.DispatcherQueue.TryEnqueue(() =>
            {
                foreach (string path in targets) window.HandleActivation(path);
            });
        }
    }
}
