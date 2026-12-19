using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ClassSeating.Models;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>导入预览：逐行显示冲突状态，支持筛选/截断提示，并选择跳过 / 覆盖 / 改名策略。</summary>
    public static class ImportPreviewDialog
    {
        /// <summary>
        /// 导入预览。<paramref name="onShowError"/> 用来区分“用户取消导入”与“预览框没能显示”，
        /// 后者必须让调用方给出反馈，不能静默当成取消。
        /// </summary>
        public static async Task<StudentImportPlan> ShowAsync(XamlRoot root, List<StudentImportRow> rows,
            List<Student> existing, Action<string> onShowError = null)
        {
            if (rows == null || rows.Count == 0) return null;

            Style quietStyle = Application.Current.Resources["QuietTextStyle"] as Style;
            FrameworkElement themeRoot = root == null ? null : root.Content as FrameworkElement;
            SolidColorBrush errorBrush = Visuals.CriticalTextBrush(themeRoot);
            SolidColorBrush warningBrush = Visuals.CautionTextBrush(themeRoot);
            SolidColorBrush borderBrush = Visuals.Brush(themeRoot, p => p.SeatBorder);
            ComboBox strategy = new()
            {
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(strategy, "重复学生处理方式");
            strategy.Items.Add("跳过重复（保留现有名单）");
            strategy.Items.Add("覆盖同学生（按学号或同名匹配，保留座位）");
            strategy.Items.Add("追加并改名（姓名自动加序号）");
            strategy.SelectedIndex = 0;

            ComboBox filter = new()
            {
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(filter, "预览筛选");
            filter.Items.Add("全部行");
            filter.Items.Add("仅问题行（错误/警告）");
            filter.Items.Add("仅冲突行（跳过/覆盖）");
            filter.SelectedIndex = 0;

            TextBlock summary = new()
            {
                Style = quietStyle,
                TextWrapping = TextWrapping.Wrap
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(
                summary, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            TextBlock filterSummary = new()
            {
                Style = quietStyle,
                TextWrapping = TextWrapping.Wrap
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(
                filterSummary, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);

            ListView list = new()
            {
                SelectionMode = ListViewSelectionMode.None,
                Height = 300,
                BorderThickness = new Thickness(1),
                BorderBrush = borderBrush,
                CornerRadius = new CornerRadius(6)
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(list, "导入预览行列表");

            StackPanel panel = new()
            {
                Spacing = 10,
                Width = 500
            };
            panel.Children.Add(new TextBlock
            {
                Text = "来自名单的 " + rows.Count + " 行数据。若出现重复，请选择处理方式：",
                TextWrapping = TextWrapping.Wrap
            });
            panel.Children.Add(strategy);
            panel.Children.Add(new TextBlock
            {
                Text = "预览筛选（不影响实际导入范围）：",
                FontSize = 12
            });
            panel.Children.Add(filter);
            panel.Children.Add(list);
            panel.Children.Add(filterSummary);
            panel.Children.Add(summary);

            StudentImportPlan current = null;
            ContentDialog dialog = null;

            Action refresh = () =>
            {
                ImportConflictStrategy chosen = (ImportConflictStrategy)Math.Max(0, strategy.SelectedIndex);
                current = StudentImportPlanner.Build(rows, existing, chosen);
                ImportPreviewFilter chosenFilter = (ImportPreviewFilter)Math.Max(0, filter.SelectedIndex);
                ImportPreviewView view = ImportPreviewPresenter.Build(current, chosenFilter,
                    ImportPreviewPresenter.DefaultLimit);
                list.Items.Clear();
                foreach (ImportPreviewRow row in view.VisibleRows)
                {
                    TextBlock line = new()
                    {
                        Text = row.Text,
                        FontSize = 12,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        TextWrapping = TextWrapping.NoWrap
                    };
                    ToolTipService.SetToolTip(line, row.TooltipText);
                    if (row.HasError)
                    {
                        line.Foreground = errorBrush;
                        line.FontWeight = FontWeights.SemiBold;
                    }
                    else if (row.HasWarning)
                    {
                        line.Foreground = warningBrush;
                    }
                    list.Items.Add(line);
                }
                filterSummary.Text = view.FilterSummary;
                filterSummary.FontWeight = view.Truncated ? FontWeights.SemiBold : FontWeights.Normal;
                summary.Text = view.CountSummary;
                if (dialog != null)
                    dialog.IsPrimaryButtonEnabled = InteractionPolicy.CanApplyImportPlan(
                        view.AddedCount, view.OverwrittenCount);
            };

            dialog = new ContentDialog
            {
                XamlRoot = root,
                Title = "导入预览",
                Content = panel,
                PrimaryButtonText = "导入",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            };
            strategy.SelectionChanged += (_, _) => { refresh(); };
            filter.SelectionChanged += (_, _) => { refresh(); };
            dialog.Opened += (_, _) => { strategy.Focus(FocusState.Programmatic); };
            refresh();

            ContentDialogResult result = await DialogHelper.ShowAsync(dialog, onShowError);
            if (result != ContentDialogResult.Primary) return null;
            return current;
        }
    }
}
