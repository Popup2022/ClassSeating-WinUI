using System;
using System.Collections.Generic;
using ClassSeating.Models;
using ClassSeating.WinUI.Helpers;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ClassSeating.WinUI.Controls
{
    /// <summary>学生列表虚拟化行渲染所需的列定义快照（与页面表头列保持一致）。</summary>
    public sealed class StudentRowColumn
    {
        public string Key;
        public GridLength Width;
        public double MinWidth;
    }

    /// <summary>同一次列表刷新的共享渲染上下文；行控件仅在实例化时订阅行宽变化。</summary>
    public sealed class StudentRowRenderContext
    {
        private double _rowWidth;

        public StudentRowRenderContext(IReadOnlyList<StudentRowColumn> columns, SeatPalette palette, double rowWidth)
        {
            Columns = columns ?? Array.Empty<StudentRowColumn>();
            Palette = palette;
            _rowWidth = rowWidth > 0 ? rowWidth : 600;
        }

        public IReadOnlyList<StudentRowColumn> Columns { get; }
        public SeatPalette Palette { get; }
        public event Action<double> RowWidthChanged;

        public double RowWidth
        {
            get => _rowWidth;
            set
            {
                double next = value > 0 ? value : 600;
                if (Math.Abs(next - _rowWidth) <= 0.5) return;
                _rowWidth = next;
                RowWidthChanged?.Invoke(next);
            }
        }
    }

    /// <summary>
    /// 学生列表行视图：作为 ListView DataTemplate 根元素，仅在行容器实际生成/绑定时构建列与文本单元格，
    /// 配合 ListView 虚拟化避免一次性为全部学生创建 Grid/TextBlock。
    /// </summary>
    public sealed class StudentRowView : Grid
    {
        private StudentRowRenderContext _subscribedContext;
        private StudentRowData _row;
        private StudentRowRenderContext _rowContext;

        public StudentRowView()
        {
            Padding = new Thickness(10, 6, 10, 6);
            HorizontalAlignment = HorizontalAlignment.Stretch;
            DataContextChanged += (_, _) => Rebuild();
            Loaded += (_, _) =>
            {
                if (!ReferenceEquals(_row, DataContext as StudentRowData)) Rebuild();
                else ApplyWidth();
            };
        }

        private void Rebuild()
        {
            if (_subscribedContext != null)
            {
                _subscribedContext.RowWidthChanged -= OnRowWidthChanged;
                _subscribedContext = null;
            }
            _row = DataContext as StudentRowData;
            _rowContext = _row?.Context as StudentRowRenderContext;
            Children.Clear();
            ColumnDefinitions.Clear();
            if (_row?.Student == null || _rowContext == null)
            {
                MinWidth = 0;
                return;
            }

            StudentRowRenderContext context = _rowContext;
            _subscribedContext = context;
            _subscribedContext.RowWidthChanged += OnRowWidthChanged;

            Student student = _row.Student;
            SeatPalette palette = context.Palette;
            IReadOnlyList<StudentRowColumn> columns = context.Columns;
            for (int i = 0; i < columns.Count; i++)
            {
                ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = columns[i].Width,
                    MinWidth = columns[i].MinWidth
                });
            }

            for (int i = 0; i < columns.Count; i++)
            {
                string key = columns[i].Key ?? "";
                switch (key)
                {
                    case "#":
                        AddCell(i, _row.Index.ToString(), false);
                        break;
                    case "name":
                        AddCell(i, student.Name, true);
                        break;
                    case "number":
                        AddCell(i, student.StudentNumber, false);
                        break;
                    case "gender":
                        AddCell(i, student.HasGender ? Visuals.GenderText(student.Gender) : "", false);
                        break;
                    case "height":
                        AddCell(i, student.HeightText, false);
                        break;
                    case "vision":
                        {
                            TextBlock vision = AddCell(i, student.VisionText, false);
                            if (student.NeedsFrontRow)
                                vision.Foreground = Visuals.Brush(palette.VisionAlert);
                        }
                        break;
                    case "group":
                        AddCell(i, student.Group, false);
                        break;
                    case "leader":
                        AddCell(i, student.IsLeader ? "是" : "", false);
                        break;
                    case "grade":
                        AddCell(i, student.GradeText, false);
                        break;
                    case "notes":
                        {
                            TextBlock notes = AddCell(i, student.Notes, false);
                            notes.TextTrimming = TextTrimming.CharacterEllipsis;
                        }
                        break;
                    case "seat":
                        {
                            TextBlock seatText = AddCell(i, _row.HasSeat ? _row.SeatText : "未入座", false);
                            if (!_row.HasSeat)
                                seatText.Foreground = Visuals.Brush(palette.SeatSubText);
                        }
                        break;
                    default:
                        {
                            if (!key.StartsWith("custom:", StringComparison.Ordinal)) break;
                            AddCell(i, GetCustomPropertyValue(student, key[7..]), false);
                        }
                        break;
                }
            }

            ApplyWidth();
            AutomationProperties.SetName(this, student.Name ?? "");
            AutomationProperties.SetHelpText(this, WorkflowText.StudentItemHelp);
        }

        private void OnRowWidthChanged(double width)
        {
            MinWidth = width > 0 ? width : 600;
        }

        private void ApplyWidth()
        {
            if (_rowContext == null) return;
            MinWidth = _rowContext.RowWidth > 0 ? _rowContext.RowWidth : 600;
        }

        private TextBlock AddCell(int column, string text, bool bold)
        {
            TextBlock block = new()
            {
                Text = text ?? "",
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            if (bold) block.FontWeight = FontWeights.SemiBold;
            Grid.SetColumn(block, column);
            Children.Add(block);
            return block;
        }

        private static string GetCustomPropertyValue(Student student, string key)
        {
            if (student?.CustomProperties == null || string.IsNullOrWhiteSpace(key)) return "";
            foreach (KeyValuePair<string, string> property in student.CustomProperties)
            {
                if (string.Equals((property.Key ?? "").Trim(), key.Trim(), StringComparison.OrdinalIgnoreCase))
                    return property.Value ?? "";
            }
            return "";
        }
    }
}
