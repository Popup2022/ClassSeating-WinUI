using System;
using System.Globalization;
using System.Threading.Tasks;
using ClassSeating.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>批量修改学生属性（一次撤销）。</summary>
    public static class BulkEditDialog
    {
        /// <summary>批量修改学生属性（一次撤销）。<paramref name="onShowError"/> 区分“取消”与“对话框没显示”。</summary>
        public static async Task<BulkEditValues> ShowAsync(XamlRoot root, int count,
            Action<string> onShowError = null)
        {
            if (count <= 0) return null;
            Style sectionStyle = Application.Current.Resources["SubsectionTitleStyle"] as Style;

            CheckBox genderCheck = new() { Content = "性别", IsChecked = false, MinWidth = 96 };
            ComboBox gender = new() { IsEnabled = false, MinWidth = 150 };
            AutomationProperties.SetName(gender, "性别");
            gender.Items.Add("未填写（清空）");
            gender.Items.Add("男");
            gender.Items.Add("女");
            gender.Items.Add("其他");
            gender.SelectedIndex = 0;
            genderCheck.Checked += (_, _) => { gender.IsEnabled = true; };
            genderCheck.Unchecked += (_, _) => { gender.IsEnabled = false; };

            CheckBox heightCheck = new() { Content = "身高", IsChecked = false, MinWidth = 96 };
            NumberBox height = new()
            {
                Minimum = 80,
                Maximum = 250,
                // 不预填数值，避免把默认值误写入学生信息。
                Value = double.NaN,
                PlaceholderText = "如 160；留空清空",
                ValidationMode = NumberBoxValidationMode.Disabled,
                IsEnabled = false,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                MinWidth = 150
            };
            AutomationProperties.SetName(height, "身高（厘米）");
            heightCheck.Checked += (_, _) => { height.IsEnabled = true; };
            heightCheck.Unchecked += (_, _) => { height.IsEnabled = false; };

            CheckBox visionCheck = new() { Content = "视力", IsChecked = false, MinWidth = 96 };
            TextBox vision = new() { Text = "", PlaceholderText = "如 5.0", IsEnabled = false, MinWidth = 150 };
            AutomationProperties.SetName(vision, "视力");
            visionCheck.Checked += (_, _) => { vision.IsEnabled = true; };
            visionCheck.Unchecked += (_, _) => { vision.IsEnabled = false; };

            CheckBox gradeCheck = new() { Content = "成绩", IsChecked = false, MinWidth = 96 };
            NumberBox grade = new()
            {
                Minimum = 0,
                Maximum = 100,
                // 不预填数值，避免把默认值误写入学生信息。
                Value = double.NaN,
                PlaceholderText = "如 80；留空清空",
                ValidationMode = NumberBoxValidationMode.Disabled,
                IsEnabled = false,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                MinWidth = 150
            };
            AutomationProperties.SetName(grade, "成绩");
            gradeCheck.Checked += (_, _) => { grade.IsEnabled = true; };
            gradeCheck.Unchecked += (_, _) => { grade.IsEnabled = false; };

            CheckBox groupCheck = new() { Content = "小组", IsChecked = false, MinWidth = 96 };
            // 与学生编辑框同口径：MaxLength 会截断超长输入，把上限写在占位提示里而不是让它静默消失。
            TextBox group = new()
            {
                IsEnabled = false,
                MinWidth = 150,
                MaxLength = RosterEditFeedback.TextFieldLimit,
                PlaceholderText = "如 一组；" + RosterEditFeedback.FieldLimitNote()
            };
            AutomationProperties.SetName(group, "小组");
            groupCheck.Checked += (_, _) => { group.IsEnabled = true; };
            groupCheck.Unchecked += (_, _) => { group.IsEnabled = false; };

            CheckBox leaderCheck = new() { Content = "班干部", IsChecked = false, MinWidth = 96 };
            ComboBox leader = new() { IsEnabled = false, MinWidth = 150 };
            AutomationProperties.SetName(leader, "班干部");
            leader.Items.Add("是");
            leader.Items.Add("否");
            leader.SelectedIndex = 0;
            leaderCheck.Checked += (_, _) => { leader.IsEnabled = true; };
            leaderCheck.Unchecked += (_, _) => { leader.IsEnabled = false; };

            TextBlock error = new()
            {
                Foreground = Visuals.Brush(Visuals.Palette(root.Content as FrameworkElement).VisionAlert),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };
            AutomationProperties.SetLiveSetting(error, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);

            Grid grid = new()
            {
                ColumnSpacing = 10,
                RowSpacing = 8
            };
            for (int i = 0; i < 7; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            AddRow(grid, 0, genderCheck, gender);
            AddRow(grid, 1, heightCheck, height);
            AddRow(grid, 2, visionCheck, vision);
            AddRow(grid, 3, gradeCheck, grade);
            AddRow(grid, 4, groupCheck, group);
            AddRow(grid, 5, leaderCheck, leader);

            StackPanel panel = new()
            {
                Spacing = 10,
                Width = 420
            };
            panel.Children.Add(new TextBlock { Text = "批量修改选中的 " + count + " 名学生。只应用已勾选的字段。", TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new TextBlock { Text = "字段", Style = sectionStyle });
            panel.Children.Add(grid);
            panel.Children.Add(error);
            panel.Children.Add(new TextBlock
            {
                Text = "提示：勾选后留空身高/视力/成绩表示清空为“未填写”；同桌与规则中的学生引用不会改变；修改后可用 Ctrl+Z 一次撤销。",
                Style = Application.Current.Resources["CaptionTextStyle"] as Style,
                TextWrapping = TextWrapping.Wrap
            });

            ContentDialog dialog = new()
            {
                XamlRoot = root,
                Title = ClassActions.Name(ClassAction.BulkEditStudents),
                Content = panel,
                PrimaryButtonText = "应用",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            };
            dialog.Opened += (_, _) => { genderCheck.Focus(FocusState.Programmatic); };

            void ShowError(string message, Control focusTarget)
            {
                error.Text = message;
                error.Visibility = Visibility.Visible;
                panel.UpdateLayout();
                focusTarget?.Focus(FocusState.Programmatic);
                error.StartBringIntoView();
            }

            BulkEditValues values = null;
            dialog.PrimaryButtonClick += (ContentDialog sender, ContentDialogButtonClickEventArgs args) =>
            {
                error.Visibility = Visibility.Collapsed;
                BulkEditValues result = new()
                {
                    SetGender = genderCheck.IsChecked == true,
                    Gender = gender.SelectedIndex switch
                    {
                        1 => Gender.Male,
                        2 => Gender.Female,
                        3 => Gender.Other,
                        _ => Gender.Unspecified
                    },
                    SetHeight = heightCheck.IsChecked == true,
                    SetGrade = gradeCheck.IsChecked == true,
                    SetGroup = groupCheck.IsChecked == true,
                    Group = (group.Text ?? "").Trim(),
                    SetLeader = leaderCheck.IsChecked == true,
                    Leader = leader.SelectedIndex == 0,
                    SetVision = visionCheck.IsChecked == true
                };
                if (result.SetHeight)
                {
                    if (double.IsNaN(height.Value))
                    {
                        if (!string.IsNullOrWhiteSpace(height.Text))
                        {
                            ShowError("身高请填写 80–250cm 之间的数字，或留空清空。", height);
                            args.Cancel = true;
                            return;
                        }
                        // 勾选但留空 = 清空身高（未填写），与“非必填项不填默认值”的约定一致。
                        result.Height = 0;
                    }
                    else
                    {
                        result.Height = (int)Math.Round(height.Value);
                        if (result.Height < 80 || result.Height > 250)
                        {
                            ShowError("身高请填写 80–250cm 之间的数值，或留空清空。", height);
                            args.Cancel = true;
                            return;
                        }
                    }
                }
                if (result.SetGrade)
                {
                    if (double.IsNaN(grade.Value))
                    {
                        if (!string.IsNullOrWhiteSpace(grade.Text))
                        {
                            ShowError("成绩请填写 0–100 之间的数字，或留空清空。", grade);
                            args.Cancel = true;
                            return;
                        }
                        result.Grade = -1;
                    }
                    else
                    {
                        result.Grade = (int)Math.Round(grade.Value);
                        if (result.Grade < 0 || result.Grade > 100)
                        {
                            ShowError("成绩请填写 0–100 之间的数值，或留空清空。", grade);
                            args.Cancel = true;
                            return;
                        }
                    }
                }
                if (result.SetVision && (vision.Text ?? "").Trim().Length > 0
                    && !VisionHelper.TryParse(vision.Text, out result.Vision))
                {
                    ShowError("视力请填写 3.0–5.3（或 0.1–2.0）之间的数值，例如 5.0；留空表示清空。", vision);
                    args.Cancel = true;
                    return;
                }
                if (result.SetVision && (vision.Text ?? "").Trim().Length == 0)
                    result.Vision = double.NaN;
                if (!result.SetGender && !result.SetHeight && !result.SetVision && !result.SetGrade
                    && !result.SetGroup && !result.SetLeader)
                {
                    ShowError("请至少勾选一个要修改的字段。", genderCheck);
                    args.Cancel = true;
                    return;
                }
                values = result;
            };

            ContentDialogResult dialogResult = await DialogHelper.ShowAsync(dialog, onShowError);
            return dialogResult == ContentDialogResult.Primary ? values : null;
        }

        public static bool Apply(Student student, BulkEditValues values)
        {
            return values != null && values.Apply(student);
        }

        private static void AddRow(Grid grid, int row, CheckBox check, FrameworkElement field)
        {
            Grid.SetRow(check, row);
            Grid.SetColumn(check, 0);
            grid.Children.Add(check);
            Grid.SetRow(field, row);
            Grid.SetColumn(field, 1);
            grid.Children.Add(field);
        }

        private static bool TryParseVision(string text, out double value)
        {
            return VisionHelper.TryParse(text, out value);
        }
    }
}
