using System;
using System.Threading.Tasks;
using ClassSeating.Models;
using ClassSeating.WinUI.Controls;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Printing;
using Windows.Graphics.Printing;
using WinRT.Interop;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// WinUI 3 系统打印：按排/列自动分页预览当前座位图并交给 Windows 打印对话框。
    /// 若系统打印不可用，调用方可以回退到导出可打印网页。
    /// </summary>
    public sealed class SeatingPrintHelper(Window window, AppState state)
    {
        private const double PageWidth = 760;
        private const double PageHeight = 560;
        // 每页最多 10 排（转置方向为 10 列），超过时自动分页，避免大班级被裁切或缩得过小。
        private const int RowsPerPage = 10;

        private readonly Window _window = window;
        private readonly AppState _state = state;
        private PrintManager _printManager;
        private PrintDocument _printDocument;
        private IPrintDocumentSource _documentSource;

        /// <summary>最近一次打印失败的用户可读原因（成功为 null；完整异常写入诊断日志）。</summary>
        public string LastError { get; private set; }

        public async Task<bool> ShowPrintUIAsync()
        {
            LastError = null;
            try
            {
                IntPtr hwnd = WindowNative.GetWindowHandle(_window);
                if (_printManager == null)
                {
                    _printManager = PrintManagerInterop.GetForWindow(hwnd);
                    _printManager.PrintTaskRequested += OnPrintTaskRequested;
                }
                if (_printDocument == null)
                {
                    _printDocument = new PrintDocument();
                    _printDocument.Paginate += OnPaginate;
                    _printDocument.GetPreviewPage += OnGetPreviewPage;
                    _printDocument.AddPages += OnAddPages;
                    _documentSource = _printDocument.DocumentSource;
                }
                await PrintManagerInterop.ShowPrintUIForWindowAsync(hwnd);
                return true;
            }
            catch (Exception ex)
            {
                CrashLog.Note("SeatingPrint.ShowPrintUI", ex.ToString());
                LastError = UserErrorText.Describe(ex, "打开系统打印");
                return false;
            }
        }

        private void OnPrintTaskRequested(PrintManager sender, PrintTaskRequestedEventArgs args)
        {
            if (_documentSource == null) return;
            args.Request.CreatePrintTask("座位表", (PrintTaskSourceRequestedArgs e) =>
            {
                e.SetSource(_documentSource);
            });
        }

        private void OnPaginate(object sender, PaginateEventArgs e)
        {
            _printDocument.SetPreviewPageCount(GetPageCount(), PreviewPageCountType.Final);
        }

        private void OnGetPreviewPage(object sender, GetPreviewPageEventArgs e)
        {
            int pageIndex = Math.Max(0, e.PageNumber - 1);
            try
            {
                _printDocument.SetPreviewPage(e.PageNumber, BuildPage(pageIndex));
            }
            catch (Exception ex)
            {
                CrashLog.Note("SeatingPrint.PreviewPage", ex.ToString());
                string message = UserErrorText.Describe(ex, "生成打印预览");
                LastError = message;
                _printDocument.SetPreviewPage(e.PageNumber, BuildErrorPage(message));
            }
        }

        private void OnAddPages(object sender, AddPagesEventArgs e)
        {
            int pageCount = GetPageCount();
            for (int i = 0; i < pageCount; i++)
            {
                try
                {
                    _printDocument.AddPage(BuildPage(i));
                }
                catch (Exception ex)
                {
                    CrashLog.Note("SeatingPrint.AddPage", ex.ToString());
                    string message = UserErrorText.Describe(ex, "生成打印页面");
                    LastError = message;
                    _printDocument.AddPage(BuildErrorPage(message));
                }
            }
            _printDocument.AddPagesComplete();
        }

        private UIElement BuildErrorPage(string message)
        {
            TextBlock block = new()
            {
                Text = "座位表渲染失败：" + (message ?? "未知原因"),
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 160, 30, 30)),
                Width = PageWidth,
                Height = PageHeight,
                Padding = new Thickness(24)
            };
            return block;
        }

        private int GetOrthoTotal()
        {
            if (_state.Class == null || _state.Class.Classroom == null) return 0;
            Classroom room = _state.Class.Classroom;
            bool transposed = room.Direction == ClassroomDirection.East
                || room.Direction == ClassroomDirection.West;
            return transposed ? room.Columns : room.Rows;
        }

        private int GetPageCount()
        {
            int total = GetOrthoTotal();
            return Math.Max(1, (total + RowsPerPage - 1) / RowsPerPage);
        }

        private UIElement BuildPage(int pageIndex)
        {
            int pageCount = GetPageCount();
            int total = GetOrthoTotal();
            int start = pageIndex * RowsPerPage;
            int count = Math.Max(0, Math.Min(RowsPerPage, total - start));

            StackPanel root = new()
            {
                RequestedTheme = ElementTheme.Light,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 255, 255)),
                Padding = new Thickness(24),
                Spacing = 8,
                Width = PageWidth,
                Height = PageHeight
            };

            string className = (_state.Class == null || string.IsNullOrEmpty(_state.Class.Name)) ? "班级" : _state.Class.Name;
            TextBlock title = new()
            {
                Text = className + " · 座位表",
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 32, 32, 32))
            };
            root.Children.Add(title);
            if (total == 0)
            {
                root.Children.Add(new TextBlock
                {
                    Text = "没有可打印的座位。",
                    FontSize = 14,
                    Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 110, 110, 110)),
                    Margin = new Thickness(0, 12, 0, 0)
                });
                return root;
            }

            string direction = _state.Class == null || _state.Class.Classroom == null
                ? "" : Visuals.DirectionName(_state.Class.Classroom.Direction);
            TextBlock subtitle = new()
            {
                Text = className + (string.IsNullOrEmpty(direction) ? "" : " · 讲台在" + direction)
                    + " · " + DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                FontSize = 12,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 110, 110, 110))
            };
            root.Children.Add(subtitle);

            SeatingChartView chart = new()
            {
                State = _state
            };
            chart.SetPrintSlice(total == 0 ? 0 : start, count);
            chart.Width = PageWidth - 48;
            // 高度按本页实际排数估算，超出页面的部分交给 Viewbox 等比缩小；
            // 绝不能限制 MaxHeight，否则 ScrollViewer 会把后半部分裁掉。
            chart.Height = EstimateChartHeight(count);

            Viewbox view = new()
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Width = PageWidth - 48,
                Height = PageHeight - 132,
                Child = chart
            };
            root.Children.Add(view);

            TextBlock footer = new()
            {
                Text = "第 " + (pageIndex + 1) + " / " + pageCount + " 页 · 导出时间 "
                    + DateTime.Now.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Right,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 130, 130, 130))
            };
            root.Children.Add(footer);

            // 先完成一次布局，AutoZoom 才能拿到有效宽度，否则会按默认 84×48 绘制。
            root.Measure(new Windows.Foundation.Size(PageWidth, PageHeight));
            root.Arrange(new Windows.Foundation.Rect(0, 0, PageWidth, PageHeight));
            root.UpdateLayout();

            chart.Rebuild();

            root.Measure(new Windows.Foundation.Size(PageWidth, PageHeight));
            root.Arrange(new Windows.Foundation.Rect(0, 0, PageWidth, PageHeight));
            root.UpdateLayout();
            return root;
        }

        private double EstimateChartHeight(int rowCount)
        {
            if (_state.Class == null || _state.Class.Classroom == null) return PageHeight - 80;
            Classroom room = _state.Class.Classroom;
            double gridH = rowCount * 56 + Math.Max(0, rowCount - 1) * 8;
            double extra = room.Direction == ClassroomDirection.North ? 84 : 118;
            return Math.Max(240, gridH + extra);
        }
    }
}
