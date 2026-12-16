using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace ClassSeating.WinUI.Controls
{
    /// <summary>
    /// 自动换行面板：按可用宽度把子元素从左到右排列，放不下时换到下一行。
    /// 用于窄窗口下按钮、图例、统计卡片等自适应布局。
    /// </summary>
    public sealed class WrappingPanel : Panel
    {
        public static readonly DependencyProperty HorizontalSpacingProperty =
            DependencyProperty.Register(nameof(HorizontalSpacing), typeof(double), typeof(WrappingPanel),
                new PropertyMetadata(0d, OnLayoutPropertyChanged));

        public static readonly DependencyProperty VerticalSpacingProperty =
            DependencyProperty.Register(nameof(VerticalSpacing), typeof(double), typeof(WrappingPanel),
                new PropertyMetadata(0d, OnLayoutPropertyChanged));

        public static readonly DependencyProperty AlignRightProperty =
            DependencyProperty.Register(nameof(AlignRight), typeof(bool), typeof(WrappingPanel),
                new PropertyMetadata(false, OnLayoutPropertyChanged));

        public double HorizontalSpacing
        {
            get { return (double)GetValue(HorizontalSpacingProperty); }
            set { SetValue(HorizontalSpacingProperty, value); }
        }

        public double VerticalSpacing
        {
            get { return (double)GetValue(VerticalSpacingProperty); }
            set { SetValue(VerticalSpacingProperty, value); }
        }

        /// <summary>每一行在面板内右对齐（默认左对齐）。</summary>
        public bool AlignRight
        {
            get { return (bool)GetValue(AlignRightProperty); }
            set { SetValue(AlignRightProperty, value); }
        }

        private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            ((WrappingPanel)d).InvalidateMeasure();
        }

        private sealed class Row
        {
            public readonly List<UIElement> Items = [];
            public double Width;
            public double Height;
        }

        private List<Row> BuildRows(double availableWidth)
        {
            List<Row> rows = [];
            Row row = new Row();
            double x = 0;

            foreach (UIElement child in Children)
            {
                if (child == null || child.Visibility == Visibility.Collapsed) continue;

                child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Size desired = child.DesiredSize;
                double step = row.Items.Count == 0 ? desired.Width : HorizontalSpacing + desired.Width;

                bool overflow = row.Items.Count > 0
                    && !double.IsInfinity(availableWidth)
                    && x + step > availableWidth;
                if (overflow)
                {
                    rows.Add(row);
                    row = new Row();
                    x = 0;
                    step = desired.Width;
                }

                x += step;
                row.Items.Add(child);
                row.Width = x;
                row.Height = Math.Max(row.Height, desired.Height);
            }

            if (row.Items.Count > 0) rows.Add(row);
            return rows;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            List<Row> rows = BuildRows(availableSize.Width);
            double width = 0, height = 0;
            foreach (Row row in rows)
            {
                width = Math.Max(width, row.Width);
                height += row.Height;
            }
            if (rows.Count > 1) height += VerticalSpacing * (rows.Count - 1);

            if (!double.IsInfinity(availableSize.Width)) width = Math.Min(width, availableSize.Width);
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            List<Row> rows = BuildRows(finalSize.Width);
            double y = 0;
            foreach (Row row in rows)
            {
                double x = AlignRight ? Math.Max(0, finalSize.Width - row.Width) : 0;
                bool first = true;
                foreach (UIElement child in row.Items)
                {
                    if (!first) x += HorizontalSpacing;
                    double w = child.DesiredSize.Width;
                    child.Arrange(new Rect(x, y, w, row.Height));
                    x += w;
                    first = false;
                }
                y += row.Height + VerticalSpacing;
            }
            return finalSize;
        }
    }
}
