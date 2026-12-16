using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using ClassSeating.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>学生信息编辑对话框（新增/编辑共用）。</summary>
    public static class StudentEditorDialog
    {
        /// <summary>
        /// 编辑学生在副本上进行：返回 null 表示取消（原对象保持不变）；
        /// 返回新对象表示已通过校验，调用方可先记录撤销点，再用 <see cref="CopyEditableFields"/> 写回原对象。
        /// </summary>
        public static Task<Student> ShowAsync(XamlRoot root, Student student)
        {
            return ShowAsync(root, student, null);
        }

        /// <summary>
        /// 带同学名单校验的编辑：重复学号直接拒绝；同名不同学号需再次点击“保存”确认。
        /// </summary>
        public static async Task<Student> ShowAsync(XamlRoot root, Student student, IEnumerable<Student> peers)
        {
            if (student == null) return null;

            Student draft = Clone(student);
            SeatPalette palette = Visuals.Palette(root.Content as FrameworkElement);
            Style sectionStyle = Application.Current.Resources["SubsectionTitleStyle"] as Style;

            TextBox name = new() { Text = draft.Name ?? "", MaxLength = 20 };
            name.Header = BuildRequiredHeader("姓名");
            TextBox number = new() { Text = draft.StudentNumber ?? "", MaxLength = 20 };
            number.Header = BuildOptionalHeader("学号");

            ComboBox gender = new() { MinWidth = 160 };
            gender.Header = BuildOptionalHeader("性别");
            gender.Items.Add("未填写");
            gender.Items.Add("男");
            gender.Items.Add("女");
            gender.Items.Add("其他");
            gender.SelectedIndex = draft.Gender switch
            {
                Gender.Male => 1,
                Gender.Female => 2,
                Gender.Other => 3,
                _ => 0
            };

            NumberBox height = new()
            {
                Minimum = 80,
                Maximum = 250,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                ValidationMode = NumberBoxValidationMode.Disabled,
                // 未填写时留空（NaN），不要预填身高。
                Value = draft.HasHeight ? draft.Height : double.NaN
            };
            height.Header = BuildOptionalHeader("身高（厘米）");

            TextBox vision = new()
            {
                // 未填写时留空，不要预填视力。
                Text = draft.HasVision ? VisionHelper.Format(draft.Vision) : "",
                PlaceholderText = "可不填"
            };
            vision.Header = BuildOptionalHeader("视力（标准对数视力，如 5.0 / 4.9）");
            TextBlock visionHint = new()
            {
                Text = "可填 3.0–5.3（或 0.1–2.0 小数记录）。数值越大视力越好：5.0 正常，4.9 轻度，4.6 中度，4.3 以下重度。",
                FontSize = 12,
                Foreground = Visuals.Brush(palette.SeatSubText),
                TextWrapping = TextWrapping.Wrap
            };

            TextBox group = new() { Text = draft.Group ?? "", MaxLength = 20 };
            group.Header = BuildOptionalHeader("小组");

            ToggleSwitch leader = new()
            {
                OnContent = "是",
                OffContent = "否",
                IsOn = draft.IsLeader
            };
            leader.Header = BuildOptionalHeader("班干部");

            NumberBox grade = new()
            {
                Minimum = 0,
                Maximum = 100,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                ValidationMode = NumberBoxValidationMode.Disabled,
                // 未填写时留空（NaN），不要预填成绩。
                Value = draft.HasGrade ? draft.Grade : double.NaN
            };
            grade.Header = BuildOptionalHeader("成绩（0-100）");

            TextBox notes = new()
            {
                Text = draft.Notes ?? "",
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 70
            };
            notes.Header = BuildOptionalHeader("备注");

            TextBlock error = new()
            {
                Foreground = Visuals.Brush(palette.VisionAlert),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };

            Func<string, TextBlock> makeSection = text => new TextBlock
            {
                Text = text,
                Style = sectionStyle,
                Margin = new Thickness(0, 4, 0, 0)
            };

            StackPanel panel = new() { Spacing = 10, Width = 380 };
            panel.Children.Add(makeSection("基本信息"));
            panel.Children.Add(name);
            panel.Children.Add(number);
            panel.Children.Add(gender);
            panel.Children.Add(makeSection("身体与视力"));
            panel.Children.Add(height);
            panel.Children.Add(vision);
            panel.Children.Add(visionHint);
            panel.Children.Add(makeSection("学习与评优"));
            panel.Children.Add(group);
            panel.Children.Add(leader);
            panel.Children.Add(grade);
            panel.Children.Add(makeSection("备注"));
            panel.Children.Add(notes);
            panel.Children.Add(error);

            ScrollViewer scroll = new()
            {
                Content = panel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = 420
            };

            ContentDialog dialog = new()
            {
                XamlRoot = root,
                Title = string.IsNullOrEmpty(draft.Name) ? "添加学生" : "编辑学生",
                Content = scroll,
                PrimaryButtonText = "保存",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            };

            Button primaryButton = null;
            void UpdatePrimaryEnabled()
            {
                if (primaryButton != null)
                    primaryButton.IsEnabled = !string.IsNullOrWhiteSpace(name.Text);
            }

            dialog.Opened += (_, _) =>
            {
                primaryButton = FindPrimaryButton(dialog);
                UpdatePrimaryEnabled();
                name.Focus(FocusState.Programmatic);
                name.Select((name.Text ?? "").Length, 0);
            };
            name.TextChanged += (_, _) => { UpdatePrimaryEnabled(); };

            string duplicateNameConfirmed = null;

            dialog.PrimaryButtonClick += (ContentDialog sender, ContentDialogButtonClickEventArgs args) =>
            {
                error.Visibility = Visibility.Collapsed;

                string n = (name.Text ?? "").Trim();
                if (n.Length == 0)
                {
                    ShowError("请填写姓名。", name);
                    args.Cancel = true;
                    return;
                }

                // NumberBox 对无法解析的文本给出 NaN；必须区分“留空”与“输入了非法文本”，
                // 否则输入 17O 之类的笔误会把身高静默清空。
                if (HasInvalidNumberInput(height))
                {
                    ShowError("身高请填写 80–250 之间的数字，或留空表示未填写。", height);
                    args.Cancel = true;
                    return;
                }
                double heightValue = height.Value;
                if (!double.IsNaN(heightValue) && (heightValue < 80 || heightValue > 250))
                {
                    ShowError("身高请填写 80–250 厘米，或留空表示未填写。", height);
                    args.Cancel = true;
                    return;
                }

                string visionText = (vision.Text ?? "").Trim();
                double visionValue = double.NaN;
                if (visionText.Length > 0 && !TryParseVision(visionText, out visionValue))
                {
                    ShowError("视力请填写 3.0–5.3（或 0.1–2.0 小数记录）之间的数值，例如 5.0、4.9；留空表示未填写。", vision);
                    args.Cancel = true;
                    return;
                }

                if (HasInvalidNumberInput(grade))
                {
                    ShowError("成绩请填写 0–100 之间的数字，或留空表示未填写。", grade);
                    args.Cancel = true;
                    return;
                }
                double gradeValue = grade.Value;
                if (!double.IsNaN(gradeValue) && (gradeValue < 0 || gradeValue > 100))
                {
                    ShowError("成绩需在 0–100 之间，或留空表示未填写。", grade);
                    args.Cancel = true;
                    return;
                }

                // 全部校验通过后再写入副本，取消或校验失败时原对象保持不变。
                string numberText = (number.Text ?? "").Trim();
                if (peers != null && numberText.Length > 0)
                {
                    foreach (Student peer in peers)
                    {
                        if (peer == null || peer.Id == draft.Id) continue;
                        if (string.Equals((peer.StudentNumber ?? "").Trim(), numberText,
                            StringComparison.OrdinalIgnoreCase))
                        {
                            ShowError("学号 " + numberText + " 已被“" + peer.Name + "”使用，请修改学号。", number);
                            args.Cancel = true;
                            return;
                        }
                    }
                }
                if (peers != null)
                {
                    Student sameName = null;
                    foreach (Student peer in peers)
                    {
                        if (peer == null || peer.Id == draft.Id) continue;
                        if (string.Equals((peer.Name ?? "").Trim(), n, StringComparison.OrdinalIgnoreCase))
                        {
                            sameName = peer;
                            break;
                        }
                    }
                    if (sameName != null && duplicateNameConfirmed != n)
                    {
                        duplicateNameConfirmed = n;
                        ShowError("已存在同名学生“" + sameName.Name
                            + "”。如确需保留两个同名同学，请再次点击“保存”确认。", name);
                        args.Cancel = true;
                        return;
                    }
                }

                draft.Name = n;
                draft.StudentNumber = numberText;
                draft.Gender = gender.SelectedIndex switch
                {
                    1 => Gender.Male,
                    2 => Gender.Female,
                    3 => Gender.Other,
                    _ => Gender.Unspecified
                };
                draft.Height = double.IsNaN(heightValue) ? 0 : (int)Math.Round(heightValue);
                draft.Vision = double.IsNaN(visionValue) ? double.NaN : VisionHelper.Parse(visionValue);
                draft.Group = (group.Text ?? "").Trim();
                draft.IsLeader = leader.IsOn;
                draft.Grade = double.IsNaN(gradeValue) ? -1 : (int)Math.Round(gradeValue);
                draft.Notes = notes.Text ?? "";
            };

            ContentDialogResult result = await DialogHelper.ShowAsync(dialog);
            return result == ContentDialogResult.Primary ? draft : null;

            void ShowError(string message, Control focusTarget)
            {
                // 提示紧跟在出错字段下方，确保提示与字段同时可见。
                int current = panel.Children.IndexOf(error);
                if (current >= 0) panel.Children.RemoveAt(current);
                int target = panel.Children.IndexOf(focusTarget);
                if (target >= 0) panel.Children.Insert(target + 1, error);
                error.Text = message;
                error.Visibility = Visibility.Visible;
                scroll.UpdateLayout();
                focusTarget.Focus(FocusState.Programmatic);
                error.StartBringIntoView();
            }
        }

        private static bool HasInvalidNumberInput(NumberBox box)
        {
            if (box == null || !double.IsNaN(box.Value)) return false;
            return !string.IsNullOrWhiteSpace(box.Text);
        }

        /// <summary>把编辑结果写回原对象（保留 Id 与自定义属性）。</summary>
        public static void CopyEditableFields(Student source, Student target)
        {
            StudentFieldCopier.CopyEditableFields(source, target, StudentImportFields.All);
        }

        /// <summary>只把指定字段写回原对象；导入覆盖时使用实际提供的字段，避免默认值清空数据。</summary>
        public static void CopyEditableFields(Student source, Student target, StudentImportFields fields)
        {
            StudentFieldCopier.CopyEditableFields(source, target, fields);
        }

        private static Student Clone(Student source)
        {
            Student copy = new()
            {
                Id = source.Id
            };
            CopyEditableFields(source, copy);
            return copy;
        }

        private static bool TryParseVision(string text, out double value)
        {
            return VisionHelper.TryParse(text, out value);
        }

        /// <summary>构建带红色 * 的必填字段 Header。</summary>
        private static object BuildRequiredHeader(string label)
        {
            StackPanel sp = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
            sp.Children.Add(new TextBlock { Text = label });
            sp.Children.Add(new TextBlock
            {
                Text = "*",
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red)
            });
            return sp;
        }

        /// <summary>构建带灰色"选填"提示的非必填字段 Header。</summary>
        private static object BuildOptionalHeader(string label)
        {
            StackPanel sp = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
            sp.Children.Add(new TextBlock { Text = label });
            sp.Children.Add(new TextBlock
            {
                Text = "（选填）",
                FontSize = 11,
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.Gray),
                Opacity = 0.8
            });
            return sp;
        }

        /// <summary>遍历可视树找到 ContentDialog 的主按钮。</summary>
        private static Button FindPrimaryButton(DependencyObject root)
        {
            if (root == null) return null;
            int count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
                if (child is Button b && b.Name == "PrimaryButton") return b;
                Button found = FindPrimaryButton(child);
                if (found != null) return found;
            }
            return null;
        }
    }
}
