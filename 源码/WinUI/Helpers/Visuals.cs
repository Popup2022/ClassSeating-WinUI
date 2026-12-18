using System;
using System.Collections.Generic;
using System.Globalization;
using ClassSeating.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>按当前主题解析的座位/图表/统计配色。</summary>
    public sealed class SeatPalette
    {
        public Color MaleSeat;
        public Color FemaleSeat;
        public Color OtherSeat;
        public Color EmptySeat;
        public Color NeutralSeat;
        public Color InactiveSeat;
        public Color SeatBorder;
        public Color SeatHoverBorder;
        public Color SeatSelectedBorder;
        public Color SeatText;
        public Color SeatSubText;
        public Color Podium;
        public Color PodiumText;
        public Color LeaderBadge;
        public Color LeaderBadgeText;
        public Color VisionAlert;
        public Color CautionText;
        public Color DeskmateBackdrop;
        public Color ChartCanvas;
        public Color SnapshotChipBg;
        public Color SnapshotChipText;
        public Color StatTrack;
        public Color StatGroup;
        public Color StatMale;
        public Color StatFemale;
        public Color StatOther;
        public Color StatEmpty;
        public Color StatOk;
        public Color StatBad;
        public Color StatVisionMild;
        public Color StatVisionModerate;
    }

    public static class Visuals
    {
        // 浅色调色板的基准颜色；深色/高对比度由 LightPalette/DarkPalette/高对比度构建。
        public static readonly Color AccentColor = Color.FromArgb(255, 0, 120, 212);
        public static readonly Color MaleColor = Color.FromArgb(255, 232, 241, 251);
        public static readonly Color FemaleColor = Color.FromArgb(255, 253, 236, 243);
        public static readonly Color OtherColor = Color.FromArgb(255, 238, 247, 236);
        public static readonly Color EmptyColor = Color.FromArgb(255, 250, 250, 250);
        public static readonly Color NeutralSeatColor = Color.FromArgb(255, 246, 248, 250);
        public static readonly Color InactiveColor = Color.FromArgb(255, 236, 236, 236);
        public static readonly Color PodiumColor = Color.FromArgb(255, 59, 110, 165);
        public static readonly Color BorderColor = Color.FromArgb(255, 210, 210, 210);
        public static readonly Color TextColor = Color.FromArgb(255, 32, 32, 32);
        public static readonly Color MutedColor = Color.FromArgb(255, 110, 110, 110);
        public static readonly Color WarningColor = Color.FromArgb(255, 196, 43, 28);
        public static readonly Color LeaderColor = Color.FromArgb(255, 255, 185, 0);

        private static readonly SeatPalette LightPalette = new()
        {
            MaleSeat = MaleColor,
            FemaleSeat = FemaleColor,
            OtherSeat = OtherColor,
            EmptySeat = EmptyColor,
            NeutralSeat = NeutralSeatColor,
            InactiveSeat = InactiveColor,
            SeatBorder = BorderColor,
            SeatHoverBorder = AccentColor,
            SeatSelectedBorder = AccentColor,
            SeatText = TextColor,
            SeatSubText = MutedColor,
            Podium = PodiumColor,
            PodiumText = Colors.White,
            LeaderBadge = LeaderColor,
            LeaderBadgeText = TextColor,
            VisionAlert = WarningColor,
            CautionText = Color.FromArgb(255, 138, 75, 0),
            DeskmateBackdrop = Color.FromArgb(36, 0, 120, 212),
            ChartCanvas = Colors.White,
            SnapshotChipBg = Color.FromArgb(255, 223, 246, 221),
            SnapshotChipText = Color.FromArgb(255, 16, 124, 16),
            StatTrack = Color.FromArgb(255, 237, 237, 237),
            StatGroup = AccentColor,
            StatMale = Color.FromArgb(255, 91, 143, 249),
            StatFemale = Color.FromArgb(255, 232, 129, 165),
            StatOther = Color.FromArgb(255, 111, 191, 115),
            StatEmpty = Color.FromArgb(255, 160, 160, 160),
            StatOk = Color.FromArgb(255, 16, 124, 16),
            StatBad = WarningColor,
            StatVisionMild = Color.FromArgb(255, 214, 168, 40),
            StatVisionModerate = Color.FromArgb(255, 226, 126, 40)
        };

        private static readonly SeatPalette DarkPalette = new()
        {
            MaleSeat = Color.FromArgb(255, 27, 44, 62),
            FemaleSeat = Color.FromArgb(255, 58, 34, 51),
            OtherSeat = Color.FromArgb(255, 30, 56, 36),
            EmptySeat = Color.FromArgb(255, 28, 28, 28),
            NeutralSeat = Color.FromArgb(255, 35, 35, 35),
            InactiveSeat = Color.FromArgb(255, 42, 42, 42),
            SeatBorder = Color.FromArgb(255, 58, 58, 58),
            SeatHoverBorder = Color.FromArgb(255, 96, 205, 255),
            SeatSelectedBorder = Color.FromArgb(255, 96, 205, 255),
            SeatText = Color.FromArgb(255, 240, 240, 240),
            SeatSubText = Color.FromArgb(255, 176, 176, 176),
            Podium = Color.FromArgb(255, 74, 124, 168),
            PodiumText = Colors.White,
            LeaderBadge = Color.FromArgb(255, 255, 185, 0),
            LeaderBadgeText = Color.FromArgb(255, 32, 32, 32),
            VisionAlert = Color.FromArgb(255, 255, 107, 107),
            CautionText = Color.FromArgb(255, 255, 210, 122),
            DeskmateBackdrop = Color.FromArgb(48, 96, 205, 255),
            ChartCanvas = Color.FromArgb(255, 30, 30, 30),
            SnapshotChipBg = Color.FromArgb(255, 30, 58, 34),
            SnapshotChipText = Color.FromArgb(255, 155, 231, 162),
            StatTrack = Color.FromArgb(255, 42, 42, 42),
            StatGroup = Color.FromArgb(255, 96, 205, 255),
            StatMale = Color.FromArgb(255, 111, 168, 255),
            StatFemale = Color.FromArgb(255, 240, 140, 181),
            StatOther = Color.FromArgb(255, 126, 216, 135),
            StatEmpty = Color.FromArgb(255, 112, 112, 112),
            StatOk = Color.FromArgb(255, 108, 203, 95),
            StatBad = Color.FromArgb(255, 255, 153, 164),
            StatVisionMild = Color.FromArgb(255, 214, 168, 40),
            StatVisionModerate = Color.FromArgb(255, 226, 126, 40)
        };

        private static bool _highContrastCached;
        private static long _highContrastStamp;
        private static bool _highContrastActive;
        private static Color _highContrastBackground;
        private static Color _highContrastForeground;
        private static Color _highContrastHighlight;
        private static Color _highContrastHighlightText;

        private static bool TryHighContrast(out Color background, out Color foreground, out Color highlight, out Color highlightText)
        {
            long now = Environment.TickCount64;
            if (_highContrastCached && now - _highContrastStamp < 2000)
            {
                background = _highContrastBackground;
                foreground = _highContrastForeground;
                highlight = _highContrastHighlight;
                highlightText = _highContrastHighlightText;
                return _highContrastActive;
            }

            background = Colors.White;
            foreground = Colors.Black;
            highlight = AccentColor;
            highlightText = Colors.White;
            bool active = false;
            try
            {
                AccessibilitySettings accessibility = new();
                if (accessibility.HighContrast)
                {
                    UISettings ui = new();
                    background = ui.GetColorValue(UIColorType.Background);
                    foreground = ui.GetColorValue(UIColorType.Foreground);
                    highlight = ui.GetColorValue(UIColorType.Accent);
                    highlightText = background;
                    active = true;
                }
            }
            catch
            {
                active = false;
            }
            _highContrastActive = active;
            _highContrastBackground = background;
            _highContrastForeground = foreground;
            _highContrastHighlight = highlight;
            _highContrastHighlightText = highlightText;
            _highContrastStamp = now;
            _highContrastCached = true;
            return active;
        }

        private static SeatPalette BuildHighContrastPalette()
        {
            if (!TryHighContrast(out Color bg, out Color fg, out Color accent, out Color accentText)) return LightPalette;
            return new SeatPalette
            {
                MaleSeat = bg,
                FemaleSeat = bg,
                OtherSeat = bg,
                EmptySeat = bg,
                NeutralSeat = bg,
                InactiveSeat = bg,
                SeatBorder = fg,
                SeatHoverBorder = accent,
                SeatSelectedBorder = accent,
                SeatText = fg,
                SeatSubText = fg,
                Podium = accent,
                PodiumText = accentText,
                LeaderBadge = accent,
                LeaderBadgeText = accentText,
                VisionAlert = fg,
                CautionText = fg,
                DeskmateBackdrop = accent,
                ChartCanvas = bg,
                SnapshotChipBg = accent,
                SnapshotChipText = accentText,
                StatTrack = bg,
                StatGroup = fg,
                StatMale = fg,
                StatFemale = fg,
                StatOther = fg,
                StatEmpty = fg,
                StatOk = fg,
                StatBad = fg,
                StatVisionMild = fg,
                StatVisionModerate = fg
            };
        }

        /// <summary>当前是否启用 Windows 高对比度主题（供自定义绘制避免透明叠加导致不可读）。</summary>
        public static bool IsHighContrastActive()
        {
            return TryHighContrast(out _, out _, out _, out _);
        }

        public static SeatPalette Palette(ElementTheme theme)
        {
            if (TryHighContrast(out _, out _, out _, out _))
                return BuildHighContrastPalette();
            bool dark = theme == ElementTheme.Dark ||
                (theme == ElementTheme.Default && Application.Current.RequestedTheme == ApplicationTheme.Dark);
            return dark ? DarkPalette : LightPalette;
        }

        public static SeatPalette Palette(FrameworkElement element)
        {
            return Palette(element == null ? ElementTheme.Default : element.ActualTheme);
        }

        // 座位卡与统计页每次刷新都会大量请求同一批颜色，按颜色缓存画笔避免临时对象。
        private static readonly Dictionary<Color, SolidColorBrush> BrushCache =
            [];
        private static readonly object BrushCacheLock = new();

        public static SolidColorBrush Brush(Color c)
        {
            lock (BrushCacheLock)
            {
                if (!BrushCache.TryGetValue(c, out SolidColorBrush brush))
                {
                    brush = new SolidColorBrush(c);
                    BrushCache[c] = brush;
                }
                return brush;
            }
        }

        public static SolidColorBrush Brush(FrameworkElement element, Func<SeatPalette, Color> pick)
        {
            return Brush(pick(Palette(element)));
        }

        /// <summary>随当前主题变化的错误/警告文字画刷，避免在深色主题下使用固定深色低对比度文字。</summary>
        public static SolidColorBrush CriticalTextBrush(FrameworkElement element)
        {
            return Brush(element, p => p.VisionAlert);
        }

        public static SolidColorBrush CautionTextBrush(FrameworkElement element)
        {
            return Brush(element, p => p.CautionText);
        }

        public static SolidColorBrush SeatBackground(Student s, bool showGender, SeatPalette palette)
        {
            if (s == null) return Brush(palette.EmptySeat);
            // 关闭“显示性别”后不再用颜色暗示性别，统一使用中性底色。
            if (!showGender) return Brush(palette.NeutralSeat);
            return s.Gender switch
            {
                Gender.Female => Brush(palette.FemaleSeat),
                Gender.Other => Brush(palette.OtherSeat),
                Gender.Unspecified => Brush(palette.NeutralSeat),
                _ => Brush(palette.MaleSeat),
            };
        }

        public static SolidColorBrush SeatBackground(Student s, bool showGender = true)
        {
            return SeatBackground(s, showGender, Palette(ElementTheme.Default));
        }

        public static string GenderText(Gender g)
        {
            return g switch
            {
                Gender.Female => "女",
                Gender.Other => "其他",
                Gender.Unspecified => "未填",
                _ => "男",
            };
        }

        public static string DirectionArrow(ClassroomDirection dir)
        {
            return dir switch
            {
                ClassroomDirection.South => "↓",
                ClassroomDirection.East => "→",
                ClassroomDirection.West => "←",
                _ => "↑",
            };
        }

        public static string DirectionName(ClassroomDirection dir)
        {
            return dir switch
            {
                ClassroomDirection.South => "下方",
                ClassroomDirection.East => "右方",
                ClassroomDirection.West => "左方",
                _ => "上方",
            };
        }

        public static string SnapshotTypeText(SnapshotType type)
        {
            return type switch
            {
                SnapshotType.Auto => "自动",
                SnapshotType.Generated => "排座",
                _ => "手动",
            };
        }

        /// <summary>座位卡片上的第二行文字，按设置组合显示。</summary>
        public static string SeatSubtitle(Student s, AppSettings settings)
        {
            if (s == null) return "";
            System.Collections.Generic.List<string> parts = [];
            if (settings.ShowGender && s.HasGender) parts.Add(GenderText(s.Gender));
            if (settings.ShowHeightOnSeat && s.HasHeight) parts.Add(s.Height.ToString(CultureInfo.InvariantCulture) + "cm");
            if (settings.ShowVision && s.HasVision) parts.Add("视力 " + s.VisionText);
            if (settings.ShowGradeOnSeat && s.HasGrade) parts.Add(s.Grade + "分");
            if (settings.ShowGroupOnSeat && !string.IsNullOrEmpty(s.Group)) parts.Add(s.Group);
            return string.Join(" · ", parts);
        }

        /// <summary>从事件源向上查找指定类型的可视父级。</summary>
        public static T FindAncestor<T>(DependencyObject node) where T : DependencyObject
        {
            while (node != null && node is not T)
                node = VisualTreeHelper.GetParent(node);
            return node as T;
        }
    }
}
