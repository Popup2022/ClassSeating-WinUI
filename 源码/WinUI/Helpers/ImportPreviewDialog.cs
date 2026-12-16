using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ClassSeating.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>导入预览：逐行显示冲突状态，并选择跳过 / 覆盖 / 改名策略。</summary>
    public static class ImportPreviewDialog
    {
        public static async Task<StudentImportPlan> ShowAsync(XamlRoot root, List<StudentImportRow> rows,
            List<Student> existing)
        {
            if (rows == null || rows.Count == 0) return null;

            Style quietStyle = Application.Current.Resources["QuietTextStyle"] as Style;
            ComboBox strategy = new()
            {
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            strategy.Items.Add("跳过重复（保留现有名单）");
            strategy.Items.Add("覆盖同学生（按学号或同名匹配，保留座位）");
            strategy.Items.Add("追加并改名（姓名自动加序号）");
            strategy.SelectedIndex = 0;

            TextBlock summary = new()
            {
                Style = quietStyle,
                TextWrapping = TextWrapping.Wrap
            };

            ListView list = new()
            {
                SelectionMode = ListViewSelectionMode.None,
                Height = 300,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6)
            };

            StackPanel panel = new()
            {
                Spacing = 10,
                Width = 520
            };
            panel.Children.Add(new TextBlock
            {
                Text = "来自名单的 " + rows.Count + " 行数据。若出现重复，请选择处理方式：",
                TextWrapping = TextWrapping.Wrap
            });
            panel.Children.Add(strategy);
            panel.Children.Add(list);
            panel.Children.Add(summary);

            StudentImportPlan current = null;

            Action refresh = () =>
            {
                ImportConflictStrategy chosen = (ImportConflictStrategy)Math.Max(0, strategy.SelectedIndex);
                current = StudentImportPlanner.Build(rows, existing, chosen);
                list.Items.Clear();
                int shown = 0;
                foreach (ImportAction action in current.Actions)
                {
                    if (shown >= 300) break;
                    TextBlock line = new()
                    {
                        Text = "第 " + action.Row.LineNumber + " 行 · " + action.Status
                            + (action.Row.Student == null || action.Row.Error != null
                                ? "" : " · " + action.Row.Student.Name)
                            + (action.Row.Warnings != null && action.Row.Warnings.Count > 0
                                ? "（警告：" + string.Join("；", action.Row.Warnings.ToArray()) + "）" : ""),
                        FontSize = 12,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    };
                    list.Items.Add(line);
                    shown++;
                }
                int warningRows = 0;
                foreach (ImportAction action in current.Actions)
                    if (action.Row.Warnings != null && action.Row.Warnings.Count > 0) warningRows++;
                summary.Text = "新增 " + current.AddedCount + " 人 · 覆盖 " + current.OverwrittenCount
                    + " 人 · 跳过/无法导入 " + current.SkippedCount + " 行"
                    + (warningRows > 0 ? " · " + warningRows + " 行有警告" : "");
            };
            strategy.SelectionChanged += (_, _) => { refresh(); };
            refresh();

            ContentDialog dialog = new()
            {
                XamlRoot = root,
                Title = "导入预览",
                Content = panel,
                PrimaryButtonText = "导入",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            };
            ContentDialogResult result = await DialogHelper.ShowAsync(dialog);
            if (result != ContentDialogResult.Primary) return null;
            return current;
        }
    }
}
