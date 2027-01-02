using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ProxyLauncher
{
    public sealed class ThemePalette
    {
        public bool IsDark;
        public Brush WindowBg;
        public Brush CardBg;
        public Brush InputBg;
        public Brush SubtleBg;
        public Brush RunningTileBg;
        public Brush HoverTileBg;
        public Brush BorderBrush;
        public Brush DividerBrush;
        public Brush PrimaryText;
        public Brush SecondaryText;
        public Brush Accent;
        public Brush AccentForeground;
        public Brush Green;
        public Brush Orange;
        public Brush Red;
        public Brush WarnBannerBg;
        public Brush ToastBg;
        public Brush ToggleOffBg;

        public static ThemePalette Create(bool dark)
        {
            ThemePalette p = new ThemePalette();
            p.IsDark = dark;
            if (dark)
            {
                p.WindowBg = BrushOf(0x20, 0x20, 0x23);
                p.CardBg = BrushOf(0x2B, 0x2B, 0x30);
                p.InputBg = BrushOf(0x2A, 0x2A, 0x2F);
                p.SubtleBg = BrushOf(0x14, 0xFF, 0xFF, 0xFF);
                p.RunningTileBg = BrushOf(0x12, 0xFF, 0xFF, 0xFF);
                p.HoverTileBg = BrushOf(0x1E, 0xFF, 0xFF, 0xFF);
                p.BorderBrush = BrushOf(0x28, 0xFF, 0xFF, 0xFF);
                p.DividerBrush = BrushOf(0x1A, 0xFF, 0xFF, 0xFF);
                p.PrimaryText = BrushOf(0xF3, 0xF3, 0xF5);
                p.SecondaryText = BrushOf(0x9E, 0x9E, 0xA6);
                p.Accent = BrushOf(0x4C, 0xC2, 0xFF);
                p.AccentForeground = BrushOf(0x0A, 0x18, 0x24);
                p.Green = BrushOf(0x22, 0xC5, 0x5E);
                p.Orange = BrushOf(0xF5, 0x9E, 0x0B);
                p.Red = BrushOf(0xF8, 0x71, 0x71);
                p.WarnBannerBg = BrushOf(0x24, 0xF5, 0x9E, 0x0B);
                p.ToastBg = BrushOf(0xF2, 0x32, 0x32, 0x38);
                p.ToggleOffBg = BrushOf(0x52, 0x52, 0x5A);
            }
            else
            {
                p.WindowBg = BrushOf(0xF8, 0xF9, 0xFB);
                p.CardBg = BrushOf(0xFF, 0xFF, 0xFF);
                p.InputBg = BrushOf(0xFF, 0xFF, 0xFF);
                p.SubtleBg = BrushOf(0x0B, 0x00, 0x00, 0x00);
                p.RunningTileBg = BrushOf(0x0C, 0x00, 0x00, 0x00);
                p.HoverTileBg = BrushOf(0x16, 0x00, 0x00, 0x00);
                p.BorderBrush = BrushOf(0x20, 0x00, 0x00, 0x00);
                p.DividerBrush = BrushOf(0x14, 0x00, 0x00, 0x00);
                p.PrimaryText = BrushOf(0x18, 0x18, 0x1B);
                p.SecondaryText = BrushOf(0x64, 0x67, 0x6E);
                p.Accent = BrushOf(0x00, 0x67, 0xC0);
                p.AccentForeground = BrushOf(0xFF, 0xFF, 0xFF);
                p.Green = BrushOf(0x16, 0xA3, 0x4A);
                p.Orange = BrushOf(0xD9, 0x77, 0x06);
                p.Red = BrushOf(0xDC, 0x26, 0x26);
                p.WarnBannerBg = BrushOf(0x1A, 0xF5, 0x9E, 0x0B);
                p.ToastBg = BrushOf(0xF6, 0xFF, 0xFF, 0xFF);
                p.ToggleOffBg = BrushOf(0xC6, 0xC9, 0xD0);
            }
            return p;
        }

        private static SolidColorBrush BrushOf(byte r, byte g, byte b)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private static SolidColorBrush BrushOf(byte a, byte r, byte g, byte b)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }
    }

    internal static class UIFactory
    {
        public static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");
        public static readonly FontFamily MonoFont = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");

        public static Border Divider(ThemePalette pal)
        {
            Border b = new Border();
            b.Height = 1;
            b.Background = pal.DividerBrush;
            b.SnapsToDevicePixels = true;
            return b;
        }

        public static UIElement VectorIcon(string pathData, double size, Brush strokeOrFill, bool isStroke, double strokeThickness)
        {
            Path path = new Path();
            path.Data = Geometry.Parse(pathData);
            path.Width = size;
            path.Height = size;
            path.Stretch = Stretch.Uniform;
            if (isStroke)
            {
                path.Stroke = strokeOrFill;
                path.StrokeThickness = strokeThickness;
                path.StrokeStartLineCap = PenLineCap.Round;
                path.StrokeEndLineCap = PenLineCap.Round;
                path.StrokeLineJoin = PenLineJoin.Round;
            }
            else
            {
                path.Fill = strokeOrFill;
            }
            return path;
        }

        public static UIElement GlobeGlyph(double size, Brush brush)
        {
            // Clean network globe SVG path (24x24 viewbox)
            string data = "M12,2 A10,10 0 1,0 12,22 A10,10 0 1,0 12,2 Z M2.5,12 L21.5,12 M12,2 C15.2,5.5 15.2,18.5 12,22 C8.8,18.5 8.8,5.5 12,2 Z";
            double thickness = size <= 10 ? 1.35 : 1.8;
            return VectorIcon(data, size, brush, true, thickness);
        }

        public static UIElement GearGlyph(double size, Brush brush)
        {
            string data = "M12,15.5 A3.5,3.5 0 1,1 12,8.5 A3.5,3.5 0 1,1 12,15.5 Z M19.4,15 A1.65,1.65 0 0,0 19.73,16.82 L19.79,16.88 A2,2 0 1,1 16.96,19.71 L16.9,19.65 A1.65,1.65 0 0,0 15.08,19.32 A1.65,1.65 0 0,0 14.08,20.83 L14.08,21 A2,2 0 1,1 10.08,21 L10.08,20.91 A1.65,1.65 0 0,0 9,19.4 A1.65,1.65 0 0,0 7.18,19.73 L7.12,19.79 A2,2 0 1,1 4.29,16.96 L4.35,16.9 A1.65,1.65 0 0,0 4.68,15.08 A1.65,1.65 0 0,0 3.17,14.08 L3,14.08 A2,2 0 1,1 3,10.08 L3.09,10.08 A1.65,1.65 0 0,0 4.6,9 A1.65,1.65 0 0,0 4.27,7.18 L4.21,7.12 A2,2 0 1,1 7.04,4.29 L7.1,4.35 A1.65,1.65 0 0,0 8.92,4.68 L9,4.68 A1.65,1.65 0 0,0 10,3.17 L10,3 A2,2 0 1,1 14,3 L14,3.09 A1.65,1.65 0 0,0 15,4.6 A1.65,1.65 0 0,0 16.82,4.27 L16.88,4.21 A2,2 0 1,1 19.71,7.04 L19.65,7.1 A1.65,1.65 0 0,0 19.32,8.92 L19.32,9 A1.65,1.65 0 0,0 20.83,10 L21,10 A2,2 0 1,1 21,14 L20.91,14 A1.65,1.65 0 0,0 19.4,15 Z";
            return VectorIcon(data, size, brush, true, 1.5);
        }

        public static UIElement ChevronLeftGlyph(double size, Brush brush)
        {
            return VectorIcon("M15,5 L8,12 L15,19", size, brush, true, 2.0);
        }

        public static UIElement SearchGlyph(double size, Brush brush)
        {
            return VectorIcon("M11,4 A7,7 0 1,0 11,18 A7,7 0 1,0 11,4 Z M16.2,16.2 L20.5,20.5", size, brush, true, 1.9);
        }

        public static UIElement PlusGlyph(double size, Brush brush)
        {
            return VectorIcon("M12,5 L12,19 M5,12 L19,12", size, brush, true, 1.6);
        }

        public static UIElement WarningGlyph(double size, Brush brush)
        {
            return VectorIcon("M12,3 L22,20 L2,20 Z M12,9 L12,14 M12,17 L12,17.2", size, brush, true, 1.8);
        }

        public static UIElement PauseCircleGlyph(double size, Brush brush)
        {
            return VectorIcon("M12,2 A10,10 0 1,0 12,22 A10,10 0 1,0 12,2 Z M9.5,8.5 L9.5,15.5 M14.5,8.5 L14.5,15.5", size, brush, true, 1.8);
        }

        public static UIElement ShieldCheckGlyph(double size, Brush brush)
        {
            return VectorIcon("M12,2.5 L19.5,5.5 L19.5,11.5 C19.5,16.5 16.2,20.2 12,21.5 C7.8,20.2 4.5,16.5 4.5,11.5 L4.5,5.5 Z M8.8,12.2 L11.1,14.5 L15.5,9.8", size, brush, true, 1.8);
        }

        public static UIElement RefreshGlyph(double size, Brush brush)
        {
            return VectorIcon("M20,12 A8,8 0 1,1 17.5,6.2 M20,4 L20,8.5 L15.5,8.5", size, brush, true, 1.8);
        }

        public static UIElement CloseCircleGlyph(double size, Brush brush)
        {
            return VectorIcon("M12,2 A10,10 0 1,0 12,22 A10,10 0 1,0 12,2 Z M9,9 L15,15 M15,9 L9,15", size, brush, true, 1.8);
        }

        public static UIElement PlayGlyph(double size, Brush brush)
        {
            return VectorIcon("M7,5 L19,12 L7,19 Z", size, brush, true, 1.8);
        }

        public static UIElement FolderGlyph(double size, Brush brush)
        {
            return VectorIcon("M3,6.5 C3,5.4 3.9,4.5 5,4.5 L9.5,4.5 L11.5,7 L19,7 C20.1,7 21,7.9 21,9 L21,17.5 C21,18.6 20.1,19.5 19,19.5 L5,19.5 C3.9,19.5 3,18.6 3,17.5 Z", size, brush, true, 1.7);
        }

        public static UIElement SlidersGlyph(double size, Brush brush)
        {
            return VectorIcon("M4,7 L20,7 M4,12 L20,12 M4,17 L20,17 M9,4.5 L9,9.5 M15,9.5 L15,14.5 M11,14.5 L11,19.5", size, brush, true, 1.8);
        }

        public static UIElement TrashGlyph(double size, Brush brush)
        {
            return VectorIcon("M4,6.5 L20,6.5 M9.5,6.5 L9.5,4.2 L14.5,4.2 L14.5,6.5 M6.5,6.5 L7.4,19.5 C7.5,20.3 8.1,21 9,21 L15,21 C15.9,21 16.5,20.3 16.6,19.5 L17.5,6.5 M10,10.5 L10,17 M14,10.5 L14,17", size, brush, true, 1.7);
        }

        public static StackPanel CreateMenuItemHeader(UIElement icon, string text, Brush foreground)
        {
            StackPanel sp = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid iconHost = new Grid
            {
                Width = 15,
                Height = 15,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            iconHost.Children.Add(icon);
            sp.Children.Add(iconHost);
            sp.Children.Add(new TextBlock
            {
                Text = text,
                FontFamily = UiFont,
                FontSize = 12,
                Foreground = foreground,
                VerticalAlignment = VerticalAlignment.Center
            });
            return sp;
        }

        public static Border CreateClickableButton(
            UIElement content,
            ThemePalette pal,
            Action onClick,
            string tooltip,
            bool isPrimary,
            bool isDestructive,
            bool isBordered,
            Thickness padding,
            double cornerRadius)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(cornerRadius);
            b.Padding = padding;
            b.Cursor = Cursors.Hand;
            b.SnapsToDevicePixels = true;

            Brush normalBg = isPrimary ? pal.Accent : (isBordered ? pal.CardBg : Brushes.Transparent);
            Brush hoverBg = isPrimary ? pal.Accent : pal.HoverTileBg;
            b.Background = normalBg;
            if (isBordered && !isPrimary)
            {
                b.BorderBrush = pal.BorderBrush;
                b.BorderThickness = new Thickness(1);
            }
            if (!string.IsNullOrEmpty(tooltip)) b.ToolTip = tooltip;

            TextBlock tb = content as TextBlock;
            if (tb != null)
            {
                if (isPrimary) tb.Foreground = pal.AccentForeground;
                else if (isDestructive) tb.Foreground = pal.Red;
            }
            b.Child = content;

            b.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                if (isPrimary) b.Opacity = 0.88;
                else b.Background = hoverBg;
            };
            b.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                if (isPrimary) b.Opacity = 1.0;
                else b.Background = normalBg;
            };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (onClick != null) onClick();
            };

            return b;
        }

        public static Border CreateTextButton(
            string text,
            ThemePalette pal,
            Action onClick,
            double fontSize,
            bool isPrimary,
            bool isDestructive,
            bool isBordered,
            string tooltip)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.FontFamily = UiFont;
            tb.FontSize = fontSize;
            tb.FontWeight = isPrimary ? FontWeights.SemiBold : FontWeights.Normal;
            tb.Foreground = isPrimary ? pal.AccentForeground : (isDestructive ? pal.Red : pal.PrimaryText);
            tb.VerticalAlignment = VerticalAlignment.Center;
            tb.HorizontalAlignment = HorizontalAlignment.Center;

            Thickness pad = isPrimary || isBordered ? new Thickness(10, 4, 10, 4) : new Thickness(6, 3, 6, 3);
            return CreateClickableButton(tb, pal, onClick, tooltip, isPrimary, isDestructive, isBordered, pad, 6);
        }

        public static Border CreateBackButton(string label, ThemePalette pal, Action onClick)
        {
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            UIElement chev = ChevronLeftGlyph(11, pal.PrimaryText);
            FrameworkElement chevFe = chev as FrameworkElement;
            if (chevFe != null) chevFe.Margin = new Thickness(0, 0, 3, 0);
            sp.Children.Add(chev);

            TextBlock tb = new TextBlock();
            tb.Text = label;
            tb.FontFamily = UiFont;
            tb.FontSize = 12.5;
            tb.Foreground = pal.PrimaryText;
            tb.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(tb);

            return CreateClickableButton(sp, pal, onClick, null, false, false, false, new Thickness(4, 3, 6, 3), 6);
        }

        public static Border CreateToggleSwitch(bool isOn, ThemePalette pal, Action<bool> onToggle, string tooltip)
        {
            Border track = new Border();
            track.Width = 34;
            track.Height = 18;
            track.CornerRadius = new CornerRadius(9);
            track.Background = isOn ? pal.Accent : pal.ToggleOffBg;
            track.Cursor = Cursors.Hand;
            track.VerticalAlignment = VerticalAlignment.Center;
            if (!string.IsNullOrEmpty(tooltip)) track.ToolTip = tooltip;

            Canvas c = new Canvas { Width = 34, Height = 18 };
            Ellipse knob = new Ellipse();
            knob.Width = 12;
            knob.Height = 12;
            knob.Fill = Brushes.White;
            Canvas.SetTop(knob, 3);
            Canvas.SetLeft(knob, isOn ? 19 : 3);
            c.Children.Add(knob);
            track.Child = c;

            bool current = isOn;
            track.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                current = !current;
                track.Background = current ? pal.Accent : pal.ToggleOffBg;
                Canvas.SetLeft(knob, current ? 19 : 3);
                if (onToggle != null) onToggle(current);
            };
            return track;
        }

        public static Border CreateSegmentedControl(
            string[] labels,
            int selectedIndex,
            ThemePalette pal,
            Action<int> onSelected)
        {
            Border outer = new Border();
            outer.CornerRadius = new CornerRadius(7);
            outer.Background = pal.SubtleBg;
            outer.Padding = new Thickness(2);

            UniformGrid grid = new UniformGrid { Rows = 1, Columns = labels.Length };
            Border[] tabs = new Border[labels.Length];
            TextBlock[] texts = new TextBlock[labels.Length];
            int current = selectedIndex;

            Action updateVisuals = delegate()
            {
                for (int i = 0; i < tabs.Length; i++)
                {
                    bool active = (i == current);
                    tabs[i].Background = active ? pal.CardBg : Brushes.Transparent;
                    tabs[i].BorderBrush = active ? pal.BorderBrush : Brushes.Transparent;
                    tabs[i].BorderThickness = new Thickness(active ? 1 : 0);
                    texts[i].Foreground = active ? pal.PrimaryText : pal.SecondaryText;
                    texts[i].FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                }
            };

            for (int i = 0; i < labels.Length; i++)
            {
                int idx = i;
                Border tab = new Border();
                tab.CornerRadius = new CornerRadius(5);
                tab.Padding = new Thickness(6, 4, 6, 4);
                tab.Cursor = Cursors.Hand;

                TextBlock tb = new TextBlock();
                tb.Text = labels[i];
                tb.FontFamily = UiFont;
                tb.FontSize = 11;
                tb.HorizontalAlignment = HorizontalAlignment.Center;
                tb.VerticalAlignment = VerticalAlignment.Center;
                tb.TextTrimming = TextTrimming.CharacterEllipsis;
                tab.Child = tb;

                tab.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    if (current != idx)
                    {
                        current = idx;
                        updateVisuals();
                        if (onSelected != null) onSelected(idx);
                    }
                };

                tabs[i] = tab;
                texts[i] = tb;
                grid.Children.Add(tab);
            }

            updateVisuals();
            outer.Child = grid;
            return outer;
        }

        public static Border CreateRoundedTextBox(
            string initialText,
            string placeholder,
            ThemePalette pal,
            bool monospace,
            out TextBox textBox)
        {
            Border box = new Border();
            box.CornerRadius = new CornerRadius(6);
            box.Background = pal.InputBg;
            box.BorderBrush = pal.BorderBrush;
            box.BorderThickness = new Thickness(1);
            box.Padding = new Thickness(8, 5, 8, 5);

            Grid g = new Grid();

            TextBlock ph = new TextBlock();
            ph.Text = placeholder ?? "";
            ph.FontFamily = monospace ? MonoFont : UiFont;
            ph.FontSize = 12;
            ph.Foreground = pal.SecondaryText;
            ph.Opacity = 0.65;
            ph.IsHitTestVisible = false;
            ph.VerticalAlignment = VerticalAlignment.Center;
            ph.Visibility = string.IsNullOrEmpty(initialText) ? Visibility.Visible : Visibility.Collapsed;

            TextBox tb = new TextBox();
            tb.Text = initialText ?? "";
            tb.FontFamily = monospace ? MonoFont : UiFont;
            tb.FontSize = 12;
            tb.Foreground = pal.PrimaryText;
            tb.CaretBrush = pal.PrimaryText;
            tb.Background = Brushes.Transparent;
            tb.BorderThickness = new Thickness(0);
            tb.VerticalContentAlignment = VerticalAlignment.Center;
            tb.Padding = new Thickness(0);

            tb.TextChanged += delegate(object s, TextChangedEventArgs e)
            {
                ph.Visibility = string.IsNullOrEmpty(tb.Text) ? Visibility.Visible : Visibility.Collapsed;
            };
            tb.GotFocus += delegate(object s, RoutedEventArgs e)
            {
                box.BorderBrush = pal.Accent;
            };
            tb.LostFocus += delegate(object s, RoutedEventArgs e)
            {
                box.BorderBrush = pal.BorderBrush;
            };

            g.Children.Add(ph);
            g.Children.Add(tb);
            box.Child = g;
            textBox = tb;
            return box;
        }

        public static StackPanel CreateStyledCheckbox(string label, bool isChecked, ThemePalette pal, Action<bool> onChanged)
        {
            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            sp.Cursor = Cursors.Hand;
            sp.VerticalAlignment = VerticalAlignment.Center;

            Border box = new Border();
            box.Width = 16;
            box.Height = 16;
            box.CornerRadius = new CornerRadius(4);
            box.Margin = new Thickness(0, 0, 8, 0);
            box.VerticalAlignment = VerticalAlignment.Center;

            Path check = new Path();
            check.Data = Geometry.Parse("M3,8 L6.5,11.5 L13,4.5");
            check.Stroke = pal.AccentForeground;
            check.StrokeThickness = 2;
            check.StrokeStartLineCap = PenLineCap.Round;
            check.StrokeEndLineCap = PenLineCap.Round;
            check.StrokeLineJoin = PenLineJoin.Round;
            box.Child = check;

            bool state = isChecked;
            Action refresh = delegate()
            {
                box.Background = state ? pal.Accent : pal.InputBg;
                box.BorderBrush = state ? pal.Accent : pal.BorderBrush;
                box.BorderThickness = new Thickness(1);
                check.Visibility = state ? Visibility.Visible : Visibility.Collapsed;
            };
            refresh();

            TextBlock tb = new TextBlock();
            tb.Text = label;
            tb.FontFamily = UiFont;
            tb.FontSize = 12;
            tb.Foreground = pal.PrimaryText;
            tb.VerticalAlignment = VerticalAlignment.Center;
            tb.TextWrapping = TextWrapping.Wrap;

            sp.Children.Add(box);
            sp.Children.Add(tb);

            sp.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                state = !state;
                refresh();
                if (onChanged != null) onChanged(state);
            };
            return sp;
        }

        public static ScrollViewer CreateScrollViewer(UIElement content)
        {
            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sv.PanningMode = PanningMode.VerticalOnly;
            sv.Content = content;
            return sv;
        }
    }

    public sealed class PopoverRootControl : Border
    {
        private readonly AppViewModel _vm;
        private ThemePalette _palette;
        private ActiveScreenKind _renderedScreenKind;
        private string _renderedAppDetailPath = "";
        private UIElement _currentView;
        private LogsScreenView _activeLogsView;

        public PopoverRootControl(AppViewModel vm)
        {
            _vm = vm;
            _palette = ThemePalette.Create(Win32Interop.IsAppsDarkTheme());

            CornerRadius = new CornerRadius(10);
            BorderThickness = new Thickness(1);
            SnapsToDevicePixels = true;
            ApplyThemeChrome();

            _vm.StateChanged += OnVmStateChanged;
            _vm.LogsUpdated += OnVmLogsUpdated;

            RenderScreen(true);
        }

        public bool IsDarkTheme { get { return _palette.IsDark; } }

        public void RefreshTheme()
        {
            bool dark = Win32Interop.IsAppsDarkTheme();
            if (dark != _palette.IsDark)
            {
                _palette = ThemePalette.Create(dark);
                ApplyThemeChrome();
                RenderScreen(true);
            }
        }

        private void ApplyThemeChrome()
        {
            Background = _palette.WindowBg;
            BorderBrush = _palette.BorderBrush;
            ApplyThemedControlResources();
        }

        private void ApplyThemedControlResources()
        {
            try
            {
                string thumbHex = _palette.IsDark ? "#40FFFFFF" : "#38000000";
                string thumbHoverHex = _palette.IsDark ? "#66FFFFFF" : "#58000000";
                string menuBg = _palette.IsDark ? "#2C2C30" : "#FFFFFF";
                string menuBorder = _palette.IsDark ? "#38FFFFFF" : "#22000000";
                string menuFg = _palette.IsDark ? "#F3F3F5" : "#18181B";
                string menuHover = _palette.IsDark ? "#1CFFFFFF" : "#10000000";
                string sepColor = _palette.IsDark ? "#1CFFFFFF" : "#16000000";

                string xaml =
                    "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">" +
                    "  <Style x:Key=\"SlimScrollBarStyle\" TargetType=\"{x:Type ScrollBar}\">" +
                    "    <Setter Property=\"Width\" Value=\"8\"/>" +
                    "    <Setter Property=\"MinWidth\" Value=\"8\"/>" +
                    "    <Setter Property=\"Background\" Value=\"Transparent\"/>" +
                    "    <Setter Property=\"Template\">" +
                    "      <Setter.Value>" +
                    "        <ControlTemplate TargetType=\"{x:Type ScrollBar}\">" +
                    "          <Grid Background=\"Transparent\" Margin=\"0,4,2,4\">" +
                    "            <Track x:Name=\"PART_Track\" IsDirectionReversed=\"True\">" +
                    "              <Track.Thumb>" +
                    "                <Thumb>" +
                    "                  <Thumb.Template>" +
                    "                    <ControlTemplate TargetType=\"{x:Type Thumb}\">" +
                    "                      <Border x:Name=\"Pill\" CornerRadius=\"3\" Background=\"" + thumbHex + "\" Margin=\"1,0\"/>" +
                    "                      <ControlTemplate.Triggers>" +
                    "                        <Trigger Property=\"IsMouseOver\" Value=\"True\">" +
                    "                          <Setter TargetName=\"Pill\" Property=\"Background\" Value=\"" + thumbHoverHex + "\"/>" +
                    "                        </Trigger>" +
                    "                      </ControlTemplate.Triggers>" +
                    "                    </ControlTemplate>" +
                    "                  </Thumb.Template>" +
                    "                </Thumb>" +
                    "              </Track.Thumb>" +
                    "            </Track>" +
                    "          </Grid>" +
                    "        </ControlTemplate>" +
                    "      </Setter.Value>" +
                    "    </Setter>" +
                    "  </Style>" +
                    "  <Style TargetType=\"{x:Type ScrollViewer}\">" +
                    "    <Setter Property=\"Template\">" +
                    "      <Setter.Value>" +
                    "        <ControlTemplate TargetType=\"{x:Type ScrollViewer}\">" +
                    "          <Grid>" +
                    "            <ScrollContentPresenter CanContentScroll=\"{TemplateBinding CanContentScroll}\"/>" +
                    "            <ScrollBar x:Name=\"PART_VerticalScrollBar\" Orientation=\"Vertical\" HorizontalAlignment=\"Right\" " +
                    "              Style=\"{StaticResource SlimScrollBarStyle}\" " +
                    "              Value=\"{TemplateBinding VerticalOffset}\" Maximum=\"{TemplateBinding ScrollableHeight}\" " +
                    "              ViewportSize=\"{TemplateBinding ViewportHeight}\" Visibility=\"{TemplateBinding ComputedVerticalScrollBarVisibility}\"/>" +
                    "          </Grid>" +
                    "        </ControlTemplate>" +
                    "      </Setter.Value>" +
                    "    </Setter>" +
                    "  </Style>" +
                    "  <Style TargetType=\"{x:Type ContextMenu}\">" +
                    "    <Setter Property=\"Background\" Value=\"" + menuBg + "\"/>" +
                    "    <Setter Property=\"BorderBrush\" Value=\"" + menuBorder + "\"/>" +
                    "    <Setter Property=\"BorderThickness\" Value=\"1\"/>" +
                    "    <Setter Property=\"Foreground\" Value=\"" + menuFg + "\"/>" +
                    "    <Setter Property=\"Padding\" Value=\"4\"/>" +
                    "    <Setter Property=\"Template\">" +
                    "      <Setter.Value>" +
                    "        <ControlTemplate TargetType=\"{x:Type ContextMenu}\">" +
                    "          <Border Background=\"{TemplateBinding Background}\" BorderBrush=\"{TemplateBinding BorderBrush}\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"4\">" +
                    "            <StackPanel IsItemsHost=\"True\" KeyboardNavigation.DirectionalNavigation=\"Cycle\"/>" +
                    "          </Border>" +
                    "        </ControlTemplate>" +
                    "      </Setter.Value>" +
                    "    </Setter>" +
                    "  </Style>" +
                    "  <Style TargetType=\"{x:Type MenuItem}\">" +
                    "    <Setter Property=\"Foreground\" Value=\"" + menuFg + "\"/>" +
                    "    <Setter Property=\"Padding\" Value=\"10,6\"/>" +
                    "    <Setter Property=\"Template\">" +
                    "      <Setter.Value>" +
                    "        <ControlTemplate TargetType=\"{x:Type MenuItem}\">" +
                    "          <Border x:Name=\"ItemBg\" Background=\"Transparent\" CornerRadius=\"5\" Padding=\"{TemplateBinding Padding}\" Margin=\"0,1\">" +
                    "            <ContentPresenter ContentSource=\"Header\" RecognizesAccessKey=\"True\" VerticalAlignment=\"Center\"/>" +
                    "          </Border>" +
                    "          <ControlTemplate.Triggers>" +
                    "            <Trigger Property=\"IsHighlighted\" Value=\"True\">" +
                    "              <Setter TargetName=\"ItemBg\" Property=\"Background\" Value=\"" + menuHover + "\"/>" +
                    "            </Trigger>" +
                    "          </ControlTemplate.Triggers>" +
                    "        </ControlTemplate>" +
                    "      </Setter.Value>" +
                    "    </Setter>" +
                    "  </Style>" +
                    "  <Style TargetType=\"{x:Type Separator}\">" +
                    "    <Setter Property=\"Margin\" Value=\"6,4\"/>" +
                    "    <Setter Property=\"Template\">" +
                    "      <Setter.Value>" +
                    "        <ControlTemplate TargetType=\"{x:Type Separator}\">" +
                    "          <Border Height=\"1\" Background=\"" + sepColor + "\"/>" +
                    "        </ControlTemplate>" +
                    "      </Setter.Value>" +
                    "    </Setter>" +
                    "  </Style>" +
                    "  <Style TargetType=\"{x:Type ToolTip}\">" +
                    "    <Setter Property=\"Background\" Value=\"" + menuBg + "\"/>" +
                    "    <Setter Property=\"BorderBrush\" Value=\"" + menuBorder + "\"/>" +
                    "    <Setter Property=\"BorderThickness\" Value=\"1\"/>" +
                    "    <Setter Property=\"Foreground\" Value=\"" + menuFg + "\"/>" +
                    "    <Setter Property=\"Padding\" Value=\"8,5\"/>" +
                    "    <Setter Property=\"FontSize\" Value=\"11\"/>" +
                    "  </Style>" +
                    "</ResourceDictionary>";

                ResourceDictionary rd = (ResourceDictionary)XamlReader.Parse(xaml);
                Resources.MergedDictionaries.Clear();
                Resources.MergedDictionaries.Add(rd);
                if (Application.Current != null)
                {
                    Application.Current.Resources.MergedDictionaries.Clear();
                    Application.Current.Resources.MergedDictionaries.Add(rd);
                }
            }
            catch { }
        }

        private void OnVmStateChanged()
        {
            bool screenSwitched = (_vm.ActiveScreen.Kind != _renderedScreenKind)
                || (_vm.ActiveScreen.Kind == ActiveScreenKind.AppDetail
                    && !string.Equals(_vm.ActiveScreen.AppPath, _renderedAppDetailPath, StringComparison.OrdinalIgnoreCase));

            if (screenSwitched)
            {
                RenderScreen(true);
                return;
            }

            // On Home screen, refresh full grid/header/toast live.
            // On AddApps/Settings/AppDetail, avoid recreating TextBoxes so typing/IME is never interrupted!
            if (_vm.ActiveScreen.Kind == ActiveScreenKind.Apps)
            {
                RenderScreen(false);
            }
            else if (_vm.ActiveScreen.Kind == ActiveScreenKind.AddApps)
            {
                AddAppsScreenView addView = _currentView as AddAppsScreenView;
                if (addView != null) addView.RefreshCandidates();
            }
            else if (_vm.ActiveScreen.Kind == ActiveScreenKind.Settings)
            {
                GlobalSettingsScreenView settingsView = _currentView as GlobalSettingsScreenView;
                if (settingsView != null)
                {
                    settingsView.RefreshLaunchAtLoginUi();
                    settingsView.RefreshUpdateUi();
                }
            }
            else if (_vm.ActiveScreen.Kind == ActiveScreenKind.AppDetail)
            {
                AppDetailScreenView detailView = _currentView as AppDetailScreenView;
                if (detailView != null)
                {
                    detailView.RefreshAutoPatternsUi();
                }
            }
        }

        private void OnVmLogsUpdated()
        {
            if (_vm.ActiveScreen.Kind == ActiveScreenKind.Logs && _activeLogsView != null)
            {
                _activeLogsView.ScheduleRefreshLogs();
            }
        }

        private void RenderScreen(bool forceRecreate)
        {
            _renderedScreenKind = _vm.ActiveScreen.Kind;
            _renderedAppDetailPath = _vm.ActiveScreen.AppPath;
            if (_activeLogsView != null)
            {
                _activeLogsView.StopRefreshTimer();
                _activeLogsView = null;
            }

            switch (_vm.ActiveScreen.Kind)
            {
                case ActiveScreenKind.Apps:
                    _currentView = BuildMinimalHomeView();
                    break;
                case ActiveScreenKind.AddApps:
                    _currentView = new AddAppsScreenView(_vm, _palette);
                    break;
                case ActiveScreenKind.Settings:
                    _currentView = new GlobalSettingsScreenView(_vm, _palette);
                    break;
                case ActiveScreenKind.Logs:
                    _activeLogsView = new LogsScreenView(_vm, _palette);
                    _currentView = _activeLogsView;
                    break;
                case ActiveScreenKind.AppDetail:
                    AppEntry entry = _vm.FindAppByPath(_vm.ActiveScreen.AppPath);
                    if (entry != null)
                    {
                        _currentView = new AppDetailScreenView(_vm, entry, _palette);
                    }
                    else
                    {
                        _renderedScreenKind = ActiveScreenKind.Apps;
                        _currentView = BuildMinimalHomeView();
                    }
                    break;
            }

            Child = _currentView;
        }

        // ── Screen 1: Minimal Home View (4-column icon grid) ─────────────────

        private UIElement BuildMinimalHomeView()
        {
            DockPanel root = new DockPanel { LastChildFill = true };

            // Top Header
            UIElement header = BuildHeaderBar();
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            Border d1 = UIFactory.Divider(_palette);
            DockPanel.SetDock(d1, Dock.Top);
            root.Children.Add(d1);

            // Pending Alert Banner
            if (_vm.PendingAlert != null)
            {
                UIElement alertBanner = BuildPendingAlertBanner(_vm.PendingAlert);
                DockPanel.SetDock(alertBanner, Dock.Top);
                root.Children.Add(alertBanner);
                Border d2 = UIFactory.Divider(_palette);
                DockPanel.SetDock(d2, Dock.Top);
                root.Children.Add(d2);
            }

            // Software Update Banner
            if (_vm.ShowUpdateBanner)
            {
                UIElement updBanner = BuildUpdateBanner();
                DockPanel.SetDock(updBanner, Dock.Top);
                root.Children.Add(updBanner);
                Border dUpd = UIFactory.Divider(_palette);
                DockPanel.SetDock(dUpd, Dock.Top);
                root.Children.Add(dUpd);
            }

            // TUN Conflict Banner
            if (!string.IsNullOrEmpty(_vm.ActiveTunAdapterName))
            {
                UIElement tunBanner = BuildTunConflictBanner(_vm.ActiveTunAdapterName);
                DockPanel.SetDock(tunBanner, Dock.Top);
                root.Children.Add(tunBanner);
                Border dTun = UIFactory.Divider(_palette);
                DockPanel.SetDock(dTun, Dock.Top);
                root.Children.Add(dTun);
            }

            // ProxyBridge Missing Guidance Banner (dismissible per session)
            if (_vm.ShowProxyBridgeInstallBanner)
            {
                UIElement pbBanner = BuildProxyBridgeInstallBanner();
                DockPanel.SetDock(pbBanner, Dock.Top);
                root.Children.Add(pbBanner);
                Border dPb = UIFactory.Divider(_palette);
                DockPanel.SetDock(dPb, Dock.Top);
                root.Children.Add(dPb);
            }

            // ProxyBridge Outdated Warning Banner (only below minimum compatible version, dismissible per session)
            if (_vm.ShowProxyBridgeOutdatedBanner)
            {
                UIElement pbOutdatedBanner = BuildProxyBridgeOutdatedBanner();
                DockPanel.SetDock(pbOutdatedBanner, Dock.Top);
                root.Children.Add(pbOutdatedBanner);
                Border dPbOld = UIFactory.Divider(_palette);
                DockPanel.SetDock(dPbOld, Dock.Top);
                root.Children.Add(dPbOld);
            }

            // Admin Elevation Banner (Windows-specific: WinDivert needs Admin)
            if (_vm.IsProxyBridgeInstalled && _vm.Config.ProxyBridgeEnabled && !_vm.IsAdmin)
            {
                UIElement adminBanner = BuildAdminBanner();
                DockPanel.SetDock(adminBanner, Dock.Top);
                root.Children.Add(adminBanner);
                Border dAdmin = UIFactory.Divider(_palette);
                DockPanel.SetDock(dAdmin, Dock.Top);
                root.Children.Add(dAdmin);
            }

            // Engine Error Banner
            if (_vm.PbState.Kind == ProxyBridgeEngineStateKind.Error
                && _vm.IsProxyBridgeInstalled && _vm.Config.ProxyBridgeEnabled)
            {
                UIElement errBanner = BuildErrorBanner(_vm.PbState.ErrorMessage);
                DockPanel.SetDock(errBanner, Dock.Top);
                root.Children.Add(errBanner);
                Border dErr = UIFactory.Divider(_palette);
                DockPanel.SetDock(dErr, Dock.Top);
                root.Children.Add(dErr);
            }

            // Grid + Toast Overlay
            Grid bodyHost = new Grid();

            UniformGrid grid = new UniformGrid();
            grid.Columns = 4;
            grid.Margin = new Thickness(10, 10, 10, 10);
            grid.VerticalAlignment = VerticalAlignment.Top;

            List<AppEntry> managed = _vm.ManagedApps;
            for (int i = 0; i < managed.Count; i++)
            {
                grid.Children.Add(BuildAppGridTile(managed[i]));
            }
            grid.Children.Add(BuildAddAppGridTile());

            ScrollViewer sv = UIFactory.CreateScrollViewer(grid);
            bodyHost.Children.Add(sv);

            // Toast Overlay
            if (_vm.Toast != null)
            {
                Border toastPill = BuildToastPill(_vm.Toast);
                toastPill.VerticalAlignment = VerticalAlignment.Bottom;
                toastPill.HorizontalAlignment = HorizontalAlignment.Center;
                toastPill.Margin = new Thickness(10, 0, 10, 8);
                toastPill.IsHitTestVisible = false;
                bodyHost.Children.Add(toastPill);
            }

            root.Children.Add(bodyHost);
            return root;
        }

        private UIElement BuildHeaderBar()
        {
            Grid g = new Grid();
            g.Margin = new Thickness(14, 10, 12, 9);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel { Orientation = Orientation.Vertical };
            TextBlock title = new TextBlock();
            title.Text = "ProxyLauncher";
            title.FontFamily = UIFactory.UiFont;
            title.FontSize = 13.5;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = _palette.PrimaryText;
            left.Children.Add(title);

            // Clickable status line
            StackPanel statusLine = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 2, 0, 0),
                Cursor = Cursors.Hand,
                ToolTip = "点击重新检测代理端口"
            };
            Ellipse dot = new Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = GetStatusDotColor(),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 5, 0)
            };
            TextBlock statusTxt = new TextBlock
            {
                Text = GetStatusText(),
                FontFamily = UIFactory.UiFont,
                FontSize = 11,
                Foreground = _palette.SecondaryText,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            statusLine.Children.Add(dot);
            statusLine.Children.Add(statusTxt);
            statusLine.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                System.Threading.Tasks.Task.Run(async delegate() { await _vm.CheckProxyAsync(); });
            };
            left.Children.Add(statusLine);
            Grid.SetColumn(left, 0);
            g.Children.Add(left);

            // Right controls: ProxyBridge switch + Settings gear
            StackPanel right = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (_vm.IsProxyBridgeInstalled)
            {
                string tip = _vm.Config.ProxyBridgeEnabled
                    ? "点击暂停系统级分流（开 Clash TUN 前请先关闭）"
                    : "点击开启系统级分流";
                Border sw = UIFactory.CreateToggleSwitch(
                    _vm.Config.ProxyBridgeEnabled,
                    _palette,
                    delegate(bool on) { _vm.SetProxyBridgeMasterEnabled(on); },
                    tip);
                sw.Margin = new Thickness(0, 0, 8, 0);
                right.Children.Add(sw);
            }

            UIElement gear = UIFactory.GearGlyph(14, _palette.PrimaryText);
            Border gearBtn = UIFactory.CreateClickableButton(
                gear,
                _palette,
                delegate() { _vm.NavigateTo(ActiveScreen.Settings()); },
                "设置",
                false, false, false,
                new Thickness(5), 6);
            right.Children.Add(gearBtn);

            Grid.SetColumn(right, 1);
            g.Children.Add(right);
            return g;
        }

        private Brush GetStatusDotColor()
        {
            if (_vm.IsProxyBridgeInstalled && _vm.Config.ProxyBridgeEnabled)
            {
                if (_vm.PbState.Kind == ProxyBridgeEngineStateKind.NeedAdmin || _vm.PbState.Kind == ProxyBridgeEngineStateKind.Error)
                {
                    return _palette.Orange;
                }
            }
            if (!_vm.ProxyStatus.IsOnline)
            {
                return _vm.ProxyStatus.Kind == ProxyStatusKind.Checking ? _palette.SecondaryText : _palette.Orange;
            }
            if (_vm.IsProxyBridgeInstalled)
            {
                if (!_vm.Config.ProxyBridgeEnabled) return _palette.SecondaryText;
                switch (_vm.PbState.Kind)
                {
                    case ProxyBridgeEngineStateKind.Running: return _palette.Green;
                    case ProxyBridgeEngineStateKind.Starting: return _palette.Accent;
                    case ProxyBridgeEngineStateKind.NeedAdmin:
                    case ProxyBridgeEngineStateKind.Error:
                        return _palette.Orange;
                    default: return _palette.SecondaryText;
                }
            }
            return _palette.Green;
        }

        private string GetStatusText()
        {
            if (_vm.ProxyStatus.Kind == ProxyStatusKind.Offline)
            {
                return string.Format("代理未连接 {0}:{1}", _vm.ProxyStatus.Host, _vm.ProxyStatus.Port);
            }
            if (_vm.ProxyStatus.Kind == ProxyStatusKind.Invalid)
            {
                return _vm.ProxyStatus.Label;
            }
            if (_vm.IsProxyBridgeInstalled)
            {
                if (!_vm.Config.ProxyBridgeEnabled) return "已暂停";
                switch (_vm.PbState.Kind)
                {
                    case ProxyBridgeEngineStateKind.NeedAdmin:
                        return "需要管理员权限";
                    case ProxyBridgeEngineStateKind.Starting:
                        return "正在应用规则...";
                    case ProxyBridgeEngineStateKind.Running:
                        if (_vm.ProxyStatus.Kind == ProxyStatusKind.Online)
                        {
                            return string.Format("{0}:{1}", _vm.ProxyStatus.Host, _vm.ProxyStatus.Port);
                        }
                        return "运行中";
                    case ProxyBridgeEngineStateKind.Error:
                        return "引擎异常";
                    default:
                        return "已暂停";
                }
            }
            return _vm.ProxyStatus.Label;
        }

        private UIElement BuildUpdateBanner()
        {
            UpdateState state = _vm.UpdateState;
            UpdateReleaseInfo rel = state != null ? state.Release : null;
            string verTag = rel != null ? ("v" + rel.Version) : "";

            Border banner = new Border
            {
                Background = _palette.SubtleBg,
                Padding = new Thickness(12, 6, 8, 6)
            };

            if (state != null && state.Kind == UpdateStateKind.Downloading)
            {
                DockPanel dp = new DockPanel { LastChildFill = true };
                Border cancelBtn = UIFactory.CreateTextButton(
                    "取消",
                    _palette,
                    delegate() { _vm.CancelUpdateDownload(); },
                    10.5, false, false, true, "取消下载更新");
                cancelBtn.Margin = new Thickness(8, 0, 0, 0);
                cancelBtn.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(cancelBtn, Dock.Right);
                dp.Children.Add(cancelBtn);

                StackPanel left = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
                int pct = (int)Math.Round(Math.Max(0.0, Math.Min(1.0, state.Progress)) * 100.0);
                left.Children.Add(new TextBlock
                {
                    Text = string.Format("正在下载 {0} ({1}%)", verTag, pct),
                    FontFamily = UIFactory.UiFont,
                    FontSize = 11,
                    Foreground = _palette.PrimaryText,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });

                Border track = new Border
                {
                    Height = 4,
                    CornerRadius = new CornerRadius(2),
                    Background = _palette.BorderBrush,
                    Margin = new Thickness(0, 4, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                Grid barHost = new Grid();
                barHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.01, Math.Min(1.0, state.Progress)), GridUnitType.Star) });
                barHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0, 1.0 - Math.Max(0.01, Math.Min(1.0, state.Progress))), GridUnitType.Star) });
                Border fill = new Border
                {
                    CornerRadius = new CornerRadius(2),
                    Background = _palette.Accent
                };
                Grid.SetColumn(fill, 0);
                barHost.Children.Add(fill);
                track.Child = barHost;
                left.Children.Add(track);

                dp.Children.Add(left);
                banner.Child = dp;
                return banner;
            }

            if (state != null && (state.Kind == UpdateStateKind.Verifying || state.Kind == UpdateStateKind.Installing))
            {
                StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                Ellipse dot = new Ellipse
                {
                    Width = 6,
                    Height = 6,
                    Fill = _palette.Accent,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 1, 6, 0)
                };
                sp.Children.Add(dot);
                sp.Children.Add(new TextBlock
                {
                    Text = state.Kind == UpdateStateKind.Verifying
                        ? string.Format("正在校验 {0} (SHA-256)...", verTag)
                        : string.Format("正在安装 {0} 并重启...", verTag),
                    FontFamily = UIFactory.UiFont,
                    FontSize = 11,
                    Foreground = _palette.PrimaryText,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                banner.Child = sp;
                return banner;
            }

            // Available or Error (with available release)
            bool isErr = state != null && state.Kind == UpdateStateKind.Error;
            if (isErr) banner.Background = _palette.WarnBannerBg;

            DockPanel availDp = new DockPanel { LastChildFill = true };
            StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            Border updateBtn = UIFactory.CreateTextButton(
                isErr ? "重试" : "立即更新",
                _palette,
                delegate() { _vm.StartDownloadAndInstallUpdate(); },
                10.5, true, false, false, "自动下载、校验 SHA-256 并热替换重启");
            updateBtn.Margin = new Thickness(6, 0, 4, 0);
            actions.Children.Add(updateBtn);

            Border notesBtn = UIFactory.CreateTextButton(
                "说明",
                _palette,
                delegate() { _vm.OpenUpdateReleaseNotes(); },
                10.5, false, false, false, "在浏览器查看 GitHub Release 更新说明");
            notesBtn.Margin = new Thickness(0, 0, 2, 0);
            actions.Children.Add(notesBtn);

            Border skipBtn = UIFactory.CreateTextButton(
                "×",
                _palette,
                delegate() { _vm.SkipAvailableUpdate(); },
                11, false, false, false, "跳过此版本");
            actions.Children.Add(skipBtn);

            DockPanel.SetDock(actions, Dock.Right);
            availDp.Children.Add(actions);

            StackPanel availLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Ellipse availDot = new Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = isErr ? _palette.Orange : _palette.Accent,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 6, 0)
            };
            availLeft.Children.Add(availDot);
            availLeft.Children.Add(new TextBlock
            {
                Text = isErr ? string.Format("{0} 更新失败", verTag) : string.Format("发现新版本 {0}", verTag),
                FontFamily = UIFactory.UiFont,
                FontSize = 11,
                Foreground = _palette.PrimaryText,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            availDp.Children.Add(availLeft);

            banner.Child = availDp;
            return banner;
        }

        private UIElement BuildTunConflictBanner(string adapterName)
        {
            Border banner = new Border
            {
                Background = _palette.WarnBannerBg,
                Padding = new Thickness(12, 6, 12, 6)
            };
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            UIElement warn = UIFactory.WarningGlyph(12, _palette.Orange);
            FrameworkElement warnFe = warn as FrameworkElement;
            if (warnFe != null) warnFe.Margin = new Thickness(0, 0, 6, 0);
            sp.Children.Add(warn);

            string text = _vm.Config.ProxyBridgeEnabled
                ? string.Format("检测到 TUN（{0}）运行中，可能与分流冲突", adapterName)
                : string.Format("检测到 TUN（{0}），已自动暂停分流", adapterName);

            sp.Children.Add(new TextBlock
            {
                Text = text,
                FontFamily = UIFactory.UiFont,
                FontSize = 11,
                Foreground = _palette.PrimaryText,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            banner.Child = sp;
            return banner;
        }

        private UIElement BuildProxyBridgeInstallBanner()
        {
            Border banner = new Border
            {
                Background = _palette.SubtleBg,
                Padding = new Thickness(12, 6, 8, 6)
            };
            DockPanel dp = new DockPanel { LastChildFill = true };

            StackPanel actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Border guideBtn = UIFactory.CreateTextButton(
                "去安装",
                _palette,
                delegate() { _vm.NavigateTo(ActiveScreen.Settings()); },
                11, true, false, false, "查看 ProxyBridge 安装与路径配置");
            guideBtn.Margin = new Thickness(6, 0, 4, 0);
            actions.Children.Add(guideBtn);

            Border closeBtn = UIFactory.CreateTextButton(
                "×",
                _palette,
                delegate() { _vm.DismissProxyBridgeBanner(); },
                11, false, false, false, "本次隐藏提示");
            actions.Children.Add(closeBtn);

            DockPanel.SetDock(actions, Dock.Right);
            dp.Children.Add(actions);

            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Ellipse dot = new Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = _palette.Accent,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 6, 0)
            };
            left.Children.Add(dot);
            left.Children.Add(new TextBlock
            {
                Text = "未装 ProxyBridge（仅环境变量模式）",
                FontFamily = UIFactory.UiFont,
                FontSize = 11,
                Foreground = _palette.PrimaryText,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            dp.Children.Add(left);

            banner.Child = dp;
            return banner;
        }

        private UIElement BuildProxyBridgeOutdatedBanner()
        {
            Border banner = new Border
            {
                Background = _palette.WarnBannerBg,
                Padding = new Thickness(12, 6, 8, 6)
            };
            DockPanel dp = new DockPanel { LastChildFill = true };

            StackPanel actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Border dlBtn = UIFactory.CreateTextButton(
                "前往下载",
                _palette,
                delegate() { _vm.OpenProxyBridgeDownloadPage(); },
                11, true, false, false, "打开 ProxyBridge 官方 Releases 页面下载新版");
            dlBtn.Margin = new Thickness(6, 0, 4, 0);
            actions.Children.Add(dlBtn);

            Border closeBtn = UIFactory.CreateTextButton(
                "×",
                _palette,
                delegate() { _vm.DismissProxyBridgeOutdatedBanner(); },
                11, false, false, false, "本次隐藏提示");
            actions.Children.Add(closeBtn);

            DockPanel.SetDock(actions, Dock.Right);
            dp.Children.Add(actions);

            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            UIElement warn = UIFactory.WarningGlyph(12, _palette.Orange);
            FrameworkElement warnFe = warn as FrameworkElement;
            if (warnFe != null) warnFe.Margin = new Thickness(0, 0, 6, 0);
            left.Children.Add(warn);
            left.Children.Add(new TextBlock
            {
                Text = string.Format("ProxyBridge v{0} 过旧（需 v{1}+）", _vm.ProxyBridgeVersion, ProxyBridgeUpdater.MinSupportedVersion),
                FontFamily = UIFactory.UiFont,
                FontSize = 11,
                Foreground = _palette.PrimaryText,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            dp.Children.Add(left);

            banner.Child = dp;
            return banner;
        }

        private UIElement BuildAdminBanner()
        {
            Border banner = new Border
            {
                Background = _palette.WarnBannerBg,
                Padding = new Thickness(12, 6, 12, 6)
            };
            DockPanel dp = new DockPanel { LastChildFill = true };

            Border btn = UIFactory.CreateTextButton(
                "以管理员重启",
                _palette,
                delegate() { _vm.TriggerRestartAsAdmin(); },
                11, true, false, false, "以管理员权限重启以驱动 ProxyBridge WinDivert");
            DockPanel.SetDock(btn, Dock.Right);
            dp.Children.Add(btn);

            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            UIElement warn = UIFactory.WarningGlyph(12, _palette.Orange);
            FrameworkElement warnFe = warn as FrameworkElement;
            if (warnFe != null) warnFe.Margin = new Thickness(0, 0, 6, 0);
            left.Children.Add(warn);
            left.Children.Add(new TextBlock
            {
                Text = "系统级分流需管理员权限",
                FontFamily = UIFactory.UiFont,
                FontSize = 11,
                Foreground = _palette.PrimaryText,
                VerticalAlignment = VerticalAlignment.Center
            });
            dp.Children.Add(left);

            banner.Child = dp;
            return banner;
        }

        private UIElement BuildErrorBanner(string msg)
        {
            Border banner = new Border
            {
                Background = _palette.WarnBannerBg,
                Padding = new Thickness(12, 6, 12, 6)
            };
            DockPanel dp = new DockPanel { LastChildFill = true };

            Border retryBtn = UIFactory.CreateTextButton(
                "重试",
                _palette,
                delegate() { System.Threading.Tasks.Task.Run(async delegate() { await _vm.ApplyProxyBridgeNowAsync(); }); },
                11, false, false, true, null);
            retryBtn.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(retryBtn, Dock.Right);
            dp.Children.Add(retryBtn);

            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            UIElement warn = UIFactory.WarningGlyph(12, _palette.Orange);
            FrameworkElement warnFe = warn as FrameworkElement;
            if (warnFe != null) warnFe.Margin = new Thickness(0, 0, 6, 0);
            left.Children.Add(warn);
            left.Children.Add(new TextBlock
            {
                Text = msg,
                FontFamily = UIFactory.UiFont,
                FontSize = 11,
                Foreground = _palette.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 32,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            dp.Children.Add(left);

            banner.Child = dp;
            return banner;
        }

        private UIElement BuildPendingAlertBanner(PendingActionAlert alert)
        {
            Border banner = new Border
            {
                Background = _palette.WarnBannerBg,
                Padding = new Thickness(12, 8, 12, 8)
            };
            StackPanel sp = new StackPanel { Orientation = Orientation.Vertical };

            if (alert.Reason == PendingAlertReasonKind.ProxyOffline)
            {
                sp.Children.Add(new TextBlock
                {
                    Text = string.Format("代理端口未连接，仍要启动「{0}」吗？", alert.Entry.Name),
                    FontFamily = UIFactory.UiFont,
                    FontSize = 11.5,
                    Foreground = _palette.PrimaryText,
                    Margin = new Thickness(0, 0, 0, 6)
                });
                DockPanel actions = new DockPanel();
                Border cancelBtn = UIFactory.CreateTextButton("取消", _palette, delegate() { _vm.DismissPendingAlert(); }, 11, false, false, false, null);
                DockPanel.SetDock(cancelBtn, Dock.Right);
                actions.Children.Add(cancelBtn);

                StackPanel leftBtns = new StackPanel { Orientation = Orientation.Horizontal };
                Border proxyBtn = UIFactory.CreateTextButton("仍走代理", _palette, delegate()
                {
                    _vm.DismissPendingAlert();
                    System.Threading.Tasks.Task.Run(async delegate() { await _vm.ExecuteLaunchAsync(alert.Entry, true, alert.RestartIfRunning, false); });
                }, 11, false, false, true, null);
                proxyBtn.Margin = new Thickness(0, 0, 6, 0);
                leftBtns.Children.Add(proxyBtn);

                Border directBtn = UIFactory.CreateTextButton("直连", _palette, delegate()
                {
                    _vm.DismissPendingAlert();
                    System.Threading.Tasks.Task.Run(async delegate() { await _vm.ExecuteLaunchAsync(alert.Entry, false, alert.RestartIfRunning, false); });
                }, 11, false, false, true, null);
                leftBtns.Children.Add(directBtn);
                actions.Children.Add(leftBtns);
                sp.Children.Add(actions);
            }
            else if (alert.Reason == PendingAlertReasonKind.QuitOnlyTimedOut)
            {
                sp.Children.Add(new TextBlock
                {
                    Text = string.Format("「{0}」窗口未关闭，可能有未保存内容。", alert.Entry.Name),
                    FontFamily = UIFactory.UiFont,
                    FontSize = 11.5,
                    Foreground = _palette.PrimaryText,
                    Margin = new Thickness(0, 0, 0, 6)
                });
                DockPanel actions = new DockPanel();
                Border cancelBtn = UIFactory.CreateTextButton("取消", _palette, delegate() { _vm.DismissPendingAlert(); }, 11, false, false, false, null);
                DockPanel.SetDock(cancelBtn, Dock.Right);
                actions.Children.Add(cancelBtn);

                Border forceBtn = UIFactory.CreateTextButton("强制退出", _palette, delegate()
                {
                    _vm.DismissPendingAlert();
                    _vm.QuitOnly(alert.Entry, true);
                }, 11, false, true, true, null);
                actions.Children.Add(forceBtn);
                sp.Children.Add(actions);
            }
            else
            {
                sp.Children.Add(new TextBlock
                {
                    Text = string.Format("「{0}」窗口未关闭，可能有未保存内容。", alert.Entry.Name),
                    FontFamily = UIFactory.UiFont,
                    FontSize = 11.5,
                    Foreground = _palette.PrimaryText,
                    Margin = new Thickness(0, 0, 0, 6)
                });
                DockPanel actions = new DockPanel();
                Border cancelBtn = UIFactory.CreateTextButton("取消", _palette, delegate() { _vm.DismissPendingAlert(); }, 11, false, false, false, null);
                DockPanel.SetDock(cancelBtn, Dock.Right);
                actions.Children.Add(cancelBtn);

                Border forceBtn = UIFactory.CreateTextButton("强制重启", _palette, delegate()
                {
                    _vm.DismissPendingAlert();
                    System.Threading.Tasks.Task.Run(async delegate() { await _vm.ExecuteLaunchAsync(alert.Entry, alert.UseProxy, true, true); });
                }, 11, false, true, true, null);
                actions.Children.Add(forceBtn);
                sp.Children.Add(actions);
            }

            banner.Child = sp;
            return banner;
        }

        private UIElement BuildAppGridTile(AppEntry entry)
        {
            bool isProxyOn = _vm.IsProxyBridgeInstalled && entry.IsProxyBridgeSelected;
            bool isProxyActive = isProxyOn && _vm.Config.ProxyBridgeEnabled && _vm.IsAdmin;
            bool colorIcon = isProxyOn || !_vm.IsProxyBridgeInstalled;

            Border tile = new Border();
            tile.Height = 78;
            tile.Margin = new Thickness(3);
            tile.CornerRadius = new CornerRadius(10);
            tile.Padding = new Thickness(4, 6, 4, 4);
            tile.Cursor = Cursors.Hand;
            Brush baseBg = entry.IsRunning ? _palette.RunningTileBg : Brushes.Transparent;
            tile.Background = baseBg;

            string runText = entry.IsRunning ? "运行中" : "未运行";
            string stateText = isProxyActive ? "已走代理" : (isProxyOn ? (_vm.IsAdmin ? "引擎已暂停" : "需管理员权限") : "当前直连");
            tile.ToolTip = string.Format("{0}（{1} · {2}）\n左键启动/切换，右键管理代理", entry.Name, runText, stateText);

            StackPanel stack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            Grid iconHost = new Grid { Width = 48, Height = 48 };
            BitmapSource iconSrc = IconCache.Shared.GetIcon(entry.GetIconSourcePath(_palette.IsDark), !colorIcon);
            Image img = new Image();
            img.Source = iconSrc;
            img.Width = 44;
            img.Height = 44;
            img.Opacity = colorIcon ? 1.0 : 0.45;
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            iconHost.Children.Add(img);

            if (isProxyOn)
            {
                Brush badgeColor = !isProxyActive ? _palette.SecondaryText : (entry.IsRunning ? _palette.Green : _palette.Accent);
                Border badge = new Border
                {
                    Width = 16,
                    Height = 16,
                    CornerRadius = new CornerRadius(8),
                    Background = badgeColor,
                    BorderBrush = _palette.WindowBg,
                    BorderThickness = new Thickness(1.5),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, -1, -1)
                };
                badge.Child = UIFactory.GlobeGlyph(9, Brushes.White);
                iconHost.Children.Add(badge);
            }

            stack.Children.Add(iconHost);

            TextBlock nameTxt = new TextBlock();
            nameTxt.Text = entry.Name;
            nameTxt.FontFamily = UIFactory.UiFont;
            nameTxt.FontSize = 11;
            nameTxt.FontWeight = entry.IsRunning ? FontWeights.SemiBold : FontWeights.Normal;
            nameTxt.Foreground = colorIcon ? _palette.PrimaryText : _palette.SecondaryText;
            nameTxt.TextTrimming = TextTrimming.CharacterEllipsis;
            nameTxt.HorizontalAlignment = HorizontalAlignment.Center;
            nameTxt.Margin = new Thickness(0, 3, 0, 0);
            stack.Children.Add(nameTxt);

            tile.Child = stack;

            tile.MouseEnter += delegate(object s, MouseEventArgs e) { tile.Background = _palette.HoverTileBg; };
            tile.MouseLeave += delegate(object s, MouseEventArgs e) { tile.Background = baseBg; };
            tile.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _vm.ActivateOrOpenApp(entry);
            };
            tile.ContextMenu = BuildTileContextMenu(entry);
            return tile;
        }

        private ContextMenu BuildTileContextMenu(AppEntry entry)
        {
            ContextMenu menu = new ContextMenu();
            menu.FontFamily = UIFactory.UiFont;
            menu.FontSize = 12;

            if (_vm.IsProxyBridgeInstalled)
            {
                UIElement pbIcon = entry.IsProxyBridgeSelected
                    ? UIFactory.PauseCircleGlyph(13, _palette.PrimaryText)
                    : UIFactory.ShieldCheckGlyph(13, _palette.PrimaryText);
                MenuItem togglePb = new MenuItem
                {
                    Header = UIFactory.CreateMenuItemHeader(pbIcon, entry.IsProxyBridgeSelected ? "暂停代理" : "开启代理", _palette.PrimaryText)
                };
                togglePb.Click += delegate(object s, RoutedEventArgs e) { _vm.SetProxyBridgeSelected(!entry.IsProxyBridgeSelected, entry); };
                menu.Items.Add(togglePb);
            }

            if (!_vm.IsProxyBridgeInstalled || !_vm.Config.ProxyBridgeEnabled || !_vm.IsAdmin)
            {
                MenuItem envLaunch = new MenuItem
                {
                    Header = UIFactory.CreateMenuItemHeader(UIFactory.GlobeGlyph(13, _palette.PrimaryText), "环境变量代理启动", _palette.PrimaryText)
                };
                envLaunch.Click += delegate(object s, RoutedEventArgs e) { _vm.RequestProxyLaunch(entry, entry.IsRunning); };
                menu.Items.Add(envLaunch);
            }

            menu.Items.Add(new Separator());

            if (entry.IsRunning)
            {
                MenuItem restart = new MenuItem
                {
                    Header = UIFactory.CreateMenuItemHeader(UIFactory.RefreshGlyph(13, _palette.PrimaryText), "重启应用", _palette.PrimaryText)
                };
                restart.Click += delegate(object s, RoutedEventArgs e) { _vm.OpenOrRestartApp(entry); };
                menu.Items.Add(restart);

                MenuItem quit = new MenuItem
                {
                    Header = UIFactory.CreateMenuItemHeader(UIFactory.CloseCircleGlyph(13, _palette.PrimaryText), "退出应用", _palette.PrimaryText)
                };
                quit.Click += delegate(object s, RoutedEventArgs e) { _vm.QuitOnly(entry); };
                menu.Items.Add(quit);
            }
            else
            {
                MenuItem open = new MenuItem
                {
                    Header = UIFactory.CreateMenuItemHeader(UIFactory.PlayGlyph(12, _palette.PrimaryText), "打开应用", _palette.PrimaryText)
                };
                open.Click += delegate(object s, RoutedEventArgs e) { _vm.ActivateOrOpenApp(entry); };
                menu.Items.Add(open);
            }

            MenuItem reveal = new MenuItem
            {
                Header = UIFactory.CreateMenuItemHeader(UIFactory.FolderGlyph(13, _palette.PrimaryText), "打开所在文件夹", _palette.PrimaryText)
            };
            reveal.Click += delegate(object s, RoutedEventArgs e) { _vm.RevealInExplorer(entry); };
            menu.Items.Add(reveal);

            MenuItem detail = new MenuItem
            {
                Header = UIFactory.CreateMenuItemHeader(UIFactory.SlidersGlyph(13, _palette.PrimaryText), "配置规则...", _palette.PrimaryText)
            };
            detail.Click += delegate(object s, RoutedEventArgs e) { _vm.NavigateTo(ActiveScreen.AppDetail(entry.Path)); };
            menu.Items.Add(detail);

            menu.Items.Add(new Separator());

            MenuItem remove = new MenuItem
            {
                Header = UIFactory.CreateMenuItemHeader(UIFactory.TrashGlyph(13, _palette.Red), "移出列表", _palette.Red),
                Foreground = _palette.Red
            };
            remove.Click += delegate(object s, RoutedEventArgs e) { _vm.RemoveManagedApp(entry); };
            menu.Items.Add(remove);

            return menu;
        }

        private UIElement BuildAddAppGridTile()
        {
            Border tile = new Border();
            tile.Height = 78;
            tile.Margin = new Thickness(3);
            tile.CornerRadius = new CornerRadius(10);
            tile.Padding = new Thickness(4, 6, 4, 4);
            tile.Cursor = Cursors.Hand;
            tile.Background = Brushes.Transparent;
            tile.ToolTip = "添加需要走代理的应用";

            StackPanel stack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            Grid box = new Grid { Width = 48, Height = 48 };
            Rectangle dashed = new Rectangle
            {
                Width = 42,
                Height = 42,
                RadiusX = 11,
                RadiusY = 11,
                Stroke = _palette.SecondaryText,
                StrokeThickness = 1.2,
                StrokeDashArray = new DoubleCollection(new double[] { 3.5, 2.5 }),
                Opacity = 0.45,
                Fill = _palette.SubtleBg
            };
            box.Children.Add(dashed);
            box.Children.Add(UIFactory.PlusGlyph(17, _palette.SecondaryText));
            stack.Children.Add(box);

            TextBlock lbl = new TextBlock
            {
                Text = "添加",
                FontFamily = UIFactory.UiFont,
                FontSize = 11,
                Foreground = _palette.SecondaryText,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 3, 0, 0)
            };
            stack.Children.Add(lbl);
            tile.Child = stack;

            tile.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                tile.Background = _palette.SubtleBg;
                dashed.Opacity = 0.75;
            };
            tile.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                tile.Background = Brushes.Transparent;
                dashed.Opacity = 0.45;
            };
            tile.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _vm.NavigateTo(ActiveScreen.AddApps());
            };
            return tile;
        }

        private Border BuildToastPill(ToastMessage toast)
        {
            bool isErr = (toast.Kind == ToastKind.Error);
            Border pill = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 5, 12, 5),
                Background = isErr ? _palette.Red : _palette.ToastBg,
                BorderBrush = isErr ? Brushes.Transparent : _palette.BorderBrush,
                BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    Opacity = 0.18,
                    BlurRadius = 8,
                    ShadowDepth = 1
                }
            };
            pill.Child = new TextBlock
            {
                Text = toast.Text,
                FontFamily = UIFactory.UiFont,
                FontSize = 11,
                Foreground = isErr ? Brushes.White : _palette.PrimaryText,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 290
            };
            return pill;
        }
    }

    // ── Screen 2: Add Apps View ──────────────────────────────────────────────

    internal sealed class AddAppsScreenView : DockPanel
    {
        private readonly AppViewModel _vm;
        private readonly ThemePalette _palette;
        private readonly TextBox _searchBox;
        private readonly Border _clearBtn;
        private readonly Border _listHost;
        private string _lastRenderedSignature;

        public AddAppsScreenView(AppViewModel vm, ThemePalette pal)
        {
            _vm = vm;
            _palette = pal;
            LastChildFill = true;

            // Header
            Grid header = new Grid { Margin = new Thickness(12, 10, 12, 9) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border back = UIFactory.CreateBackButton("返回", pal, delegate() { _vm.NavigateTo(ActiveScreen.Apps()); });
            Grid.SetColumn(back, 0);
            header.Children.Add(back);

            TextBlock title = new TextBlock
            {
                Text = "添加应用",
                FontFamily = UIFactory.UiFont,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.PrimaryText,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(title, 1);
            header.Children.Add(title);

            StackPanel rightActions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Border refreshBtn = UIFactory.CreateClickableButton(
                UIFactory.RefreshGlyph(12, pal.PrimaryText),
                pal,
                delegate() { _vm.RefreshAppsAsync(true); },
                "重新扫描本机应用",
                false, false, false,
                new Thickness(5), 6);
            refreshBtn.Margin = new Thickness(0, 0, 4, 0);
            rightActions.Children.Add(refreshBtn);

            Border browse = UIFactory.CreateTextButton("浏览...", pal, delegate() { _vm.PickCustomApp(); }, 12, false, false, false, "从任意文件夹选择 .exe 或 .lnk");
            rightActions.Children.Add(browse);

            Grid.SetColumn(rightActions, 2);
            header.Children.Add(rightActions);

            DockPanel.SetDock(header, Dock.Top);
            Children.Add(header);

            Border d1 = UIFactory.Divider(pal);
            DockPanel.SetDock(d1, Dock.Top);
            Children.Add(d1);

            // Search Bar
            Border searchWrap = new Border
            {
                CornerRadius = new CornerRadius(7),
                Background = pal.InputBg,
                BorderBrush = pal.BorderBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(12, 8, 12, 8)
            };
            DockPanel searchRow = new DockPanel { LastChildFill = true };

            UIElement mag = UIFactory.SearchGlyph(12, pal.SecondaryText);
            FrameworkElement magFe = mag as FrameworkElement;
            if (magFe != null)
            {
                magFe.Margin = new Thickness(0, 0, 6, 0);
                magFe.VerticalAlignment = VerticalAlignment.Center;
            }
            DockPanel.SetDock(mag, Dock.Left);
            searchRow.Children.Add(mag);

            _clearBtn = UIFactory.CreateTextButton("×", pal, delegate() { _searchBox.Text = ""; _searchBox.Focus(); }, 13, false, false, false, null);
            _clearBtn.Padding = new Thickness(4, 0, 4, 0);
            _clearBtn.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(_clearBtn, Dock.Right);
            searchRow.Children.Add(_clearBtn);

            Grid tbGrid = new Grid();
            TextBlock ph = new TextBlock
            {
                Text = "搜索本机应用，点击图标即添加...",
                FontFamily = UIFactory.UiFont,
                FontSize = 12,
                Foreground = pal.SecondaryText,
                Opacity = 0.65,
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            _searchBox = new TextBox
            {
                FontFamily = UIFactory.UiFont,
                FontSize = 12,
                Foreground = pal.PrimaryText,
                CaretBrush = pal.PrimaryText,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0)
            };
            _searchBox.TextChanged += delegate(object s, TextChangedEventArgs e)
            {
                bool empty = string.IsNullOrEmpty(_searchBox.Text);
                ph.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
                _clearBtn.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
                RefreshCandidates();
            };
            tbGrid.Children.Add(ph);
            tbGrid.Children.Add(_searchBox);
            searchRow.Children.Add(tbGrid);
            searchWrap.Child = searchRow;

            DockPanel.SetDock(searchWrap, Dock.Top);
            Children.Add(searchWrap);

            Border d2 = UIFactory.Divider(pal);
            DockPanel.SetDock(d2, Dock.Top);
            Children.Add(d2);

            _listHost = new Border();
            Children.Add(_listHost);

            RefreshCandidates();
        }

        public void RefreshCandidates()
        {
            string q = _searchBox.Text ?? "";
            List<AppEntry> candidates = _vm.GetAllUnmanagedApps(q);
            if (candidates.Count == 0)
            {
                string emptyText = "未找到可添加的应用，可点右上角「浏览...」手动选择 .exe";
                List<AppEntry> managedHits = _vm.FindMatchingManagedApps(q);
                if (managedHits.Count > 0)
                {
                    List<string> names = new List<string>();
                    int limit = Math.Min(managedHits.Count, 3);
                    for (int i = 0; i < limit; i++)
                    {
                        names.Add("「" + managedHits[i].Name + "」");
                    }
                    string joined = string.Join("、", names.ToArray());
                    if (managedHits.Count > limit) joined += " 等";
                    emptyText = joined + " 已在主页列表中，无需重复添加";
                }

                string emptySig = "EMPTY:" + emptyText;
                if (string.Equals(_lastRenderedSignature, emptySig, StringComparison.Ordinal)) return;
                _lastRenderedSignature = emptySig;

                _listHost.Child = new TextBlock
                {
                    Text = emptyText,
                    FontFamily = UIFactory.UiFont,
                    FontSize = 12,
                    Foreground = _palette.SecondaryText,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(24)
                };
                return;
            }

            System.Text.StringBuilder sig = new System.Text.StringBuilder(candidates.Count * 48);
            for (int i = 0; i < candidates.Count; i++)
            {
                sig.Append(candidates[i].Path);
                sig.Append('|');
                sig.Append(candidates[i].Name);
                sig.Append('\n');
            }
            string sigText = sig.ToString();
            if (string.Equals(_lastRenderedSignature, sigText, StringComparison.Ordinal)) return;
            _lastRenderedSignature = sigText;

            UniformGrid grid = new UniformGrid
            {
                Columns = 4,
                Margin = new Thickness(10),
                VerticalAlignment = VerticalAlignment.Top
            };

            for (int i = 0; i < candidates.Count; i++)
            {
                AppEntry entry = candidates[i];
                grid.Children.Add(BuildCandidateTile(entry));
            }
            _listHost.Child = UIFactory.CreateScrollViewer(grid);
        }

        private UIElement BuildCandidateTile(AppEntry entry)
        {
            Border tile = new Border
            {
                Height = 74,
                Margin = new Thickness(3),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(4, 6, 4, 4),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                ToolTip = string.Format("点击添加「{0}」\n{1}", entry.Name, entry.Path)
            };

            StackPanel sp = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            Grid iconHost = new Grid { Width = 46, Height = 46 };
            Image img = new Image
            {
                Source = IconCache.Shared.GetIcon(entry.GetIconSourcePath(_palette.IsDark), false),
                Width = 40,
                Height = 40
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            iconHost.Children.Add(img);

            Border plusBadge = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(8),
                Background = _palette.Accent,
                BorderBrush = _palette.WindowBg,
                BorderThickness = new Thickness(1.5),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed
            };
            plusBadge.Child = UIFactory.PlusGlyph(9, _palette.AccentForeground);
            iconHost.Children.Add(plusBadge);

            sp.Children.Add(iconHost);
            sp.Children.Add(new TextBlock
            {
                Text = entry.Name,
                FontFamily = UIFactory.UiFont,
                FontSize = 10.5,
                Foreground = _palette.PrimaryText,
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 3, 0, 0)
            });

            tile.Child = sp;

            tile.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                tile.Background = _palette.HoverTileBg;
                plusBadge.Visibility = Visibility.Visible;
            };
            tile.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                tile.Background = Brushes.Transparent;
                plusBadge.Visibility = Visibility.Collapsed;
            };
            tile.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _vm.AddManagedApp(entry, true);
            };
            return tile;
        }
    }

    // ── Screen 3: Global Settings View ───────────────────────────────────────

    internal sealed class GlobalSettingsScreenView : DockPanel
    {
        private readonly AppViewModel _vm;
        private readonly ThemePalette _palette;
        private readonly TextBox _proxyBox;
        private readonly Border _loginBox;
        private readonly Path _loginCheckGlyph;
        private readonly TextBlock _loginHintText;
        private readonly Border _autoUpdateBox;
        private readonly Path _autoUpdateCheckGlyph;
        private readonly TextBlock _updateStatusText;
        private readonly Border _updateProgressHost;
        private readonly StackPanel _updateButtonsPanel;
        private readonly StackPanel _pbUpdateSection;
        private readonly TextBlock _pbVersionLabel;
        private readonly TextBlock _pbUpdateStatusText;
        private readonly StackPanel _pbUpdateButtonsPanel;
        private ProxyBridgeProxyType _pbProxyType;
        private bool _pbEnableDNS;
        private bool _autoResumeAfterTun;

        public GlobalSettingsScreenView(AppViewModel vm, ThemePalette pal)
        {
            _vm = vm;
            _palette = pal;
            _pbProxyType = vm.Config.ProxyBridgeProxyType;
            _pbEnableDNS = vm.Config.ProxyBridgeEnableDNS;
            _autoResumeAfterTun = vm.Config.AutoResumeAfterTun;
            LastChildFill = true;

            // Header
            Grid header = new Grid { Margin = new Thickness(12, 10, 12, 9) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border back = UIFactory.CreateBackButton("返回", pal, SaveAndClose);
            Grid.SetColumn(back, 0);
            header.Children.Add(back);

            TextBlock title = new TextBlock
            {
                Text = "设置",
                FontFamily = UIFactory.UiFont,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.PrimaryText,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(title, 1);
            header.Children.Add(title);

            // Right spacer to keep title centered (all settings auto-save immediately / on Back)
            FrameworkElement rightSpacer = new Border { Width = 46 };
            Grid.SetColumn(rightSpacer, 2);
            header.Children.Add(rightSpacer);

            DockPanel.SetDock(header, Dock.Top);
            Children.Add(header);

            Border d1 = UIFactory.Divider(pal);
            DockPanel.SetDock(d1, Dock.Top);
            Children.Add(d1);

            StackPanel body = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(14) };

            // Proxy Address
            body.Children.Add(new TextBlock
            {
                Text = "代理地址",
                FontFamily = UIFactory.UiFont,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.PrimaryText,
                Margin = new Thickness(0, 0, 0, 6)
            });

            Border proxyInput = UIFactory.CreateRoundedTextBox(vm.Config.ProxyURL, "http://127.0.0.1:7897", pal, true, out _proxyBox);
            _proxyBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    SaveAndClose();
                }
            };
            body.Children.Add(proxyInput);

            StackPanel presets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 14) };
            Border p1 = UIFactory.CreateTextButton("Clash Verge :7897", pal, delegate()
            {
                _proxyBox.Text = "http://127.0.0.1:7897";
                SaveOnly();
            }, 10.5, false, false, true, null);
            p1.Margin = new Thickness(0, 0, 6, 0);
            presets.Children.Add(p1);
            Border p2 = UIFactory.CreateTextButton("Clash :7890", pal, delegate()
            {
                _proxyBox.Text = "http://127.0.0.1:7890";
                SaveOnly();
            }, 10.5, false, false, true, null);
            presets.Children.Add(p2);
            body.Children.Add(presets);

            // ProxyBridge Section
            if (vm.IsProxyBridgeInstalled)
            {
                // Current privilege pill so user always knows Admin vs Standard mode clearly
                DockPanel permRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                Border permBadge = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(8, 2, 8, 2),
                    Background = vm.IsAdmin ? new SolidColorBrush(Color.FromArgb(0x28, 0x22, 0xC5, 0x5E)) : pal.WarnBannerBg,
                    VerticalAlignment = VerticalAlignment.Center
                };
                permBadge.Child = new TextBlock
                {
                    Text = vm.IsAdmin ? "管理员模式" : "普通权限",
                    FontFamily = UIFactory.UiFont,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = vm.IsAdmin ? pal.Green : pal.Orange
                };
                DockPanel.SetDock(permBadge, Dock.Right);
                permRow.Children.Add(permBadge);
                permRow.Children.Add(new TextBlock
                {
                    Text = "运行权限",
                    FontFamily = UIFactory.UiFont,
                    FontSize = 12,
                    FontWeight = FontWeights.Medium,
                    Foreground = pal.PrimaryText,
                    VerticalAlignment = VerticalAlignment.Center
                });
                body.Children.Add(permRow);

                DockPanel protoRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                Border seg = UIFactory.CreateSegmentedControl(
                    new string[] { "SOCKS5", "HTTP" },
                    _pbProxyType == ProxyBridgeProxyType.Http ? 1 : 0,
                    pal,
                    delegate(int idx)
                    {
                        _pbProxyType = (idx == 1) ? ProxyBridgeProxyType.Http : ProxyBridgeProxyType.Socks5;
                        SaveOnly();
                    });
                seg.Width = 140;
                DockPanel.SetDock(seg, Dock.Right);
                protoRow.Children.Add(seg);
                protoRow.Children.Add(new TextBlock
                {
                    Text = "转发协议",
                    FontFamily = UIFactory.UiFont,
                    FontSize = 12,
                    FontWeight = FontWeights.Medium,
                    Foreground = pal.PrimaryText,
                    VerticalAlignment = VerticalAlignment.Center
                });
                body.Children.Add(protoRow);

                StackPanel dnsCheck = UIFactory.CreateStyledCheckbox(
                    "远程 DNS 解析（遇公司 VPN 冲突可关）",
                    _pbEnableDNS,
                    pal,
                    delegate(bool v)
                    {
                        _pbEnableDNS = v;
                        SaveOnly();
                    });
                dnsCheck.Margin = new Thickness(0, 0, 0, 8);
                body.Children.Add(dnsCheck);

                StackPanel autoResumeCheck = UIFactory.CreateStyledCheckbox(
                    "TUN 关闭后自动恢复分流",
                    _autoResumeAfterTun,
                    pal,
                    delegate(bool v)
                    {
                        _autoResumeAfterTun = v;
                        SaveOnly();
                    });
                autoResumeCheck.Margin = new Thickness(0, 0, 0, 12);
                body.Children.Add(autoResumeCheck);
            }
            else
            {
                Border pbCard = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Background = pal.SubtleBg,
                    BorderBrush = pal.BorderBrush,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10),
                    Margin = new Thickness(0, 0, 0, 14)
                };
                StackPanel pbStack = new StackPanel();
                pbStack.Children.Add(new TextBlock
                {
                    Text = "未检测到 ProxyBridge（当前使用环境变量模式）",
                    FontFamily = UIFactory.UiFont,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = pal.PrimaryText,
                    Margin = new Thickness(0, 0, 0, 4)
                });
                pbStack.Children.Add(new TextBlock
                {
                    Text = "推荐安装 Windows 版 ProxyBridge v4.0+（Setup 安装包）以按进程透明接管流量、免开 Clash TUN；装完点「重新检测」即可生效。",
                    FontFamily = UIFactory.UiFont,
                    FontSize = 11,
                    Foreground = pal.SecondaryText,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 8)
                });
                StackPanel pbActions = new StackPanel { Orientation = Orientation.Horizontal };
                Border dl = UIFactory.CreateTextButton("下载 ProxyBridge", pal, delegate() { _vm.OpenProxyBridgeDownloadPage(); }, 11, true, false, false, null);
                dl.Margin = new Thickness(0, 0, 6, 0);
                pbActions.Children.Add(dl);
                Border pick = UIFactory.CreateTextButton("指定路径...", pal, delegate() { _vm.PickProxyBridgeDir(); }, 11, false, false, true, null);
                pick.Margin = new Thickness(0, 0, 6, 0);
                pbActions.Children.Add(pick);
                Border recheck = UIFactory.CreateTextButton("重新检测", pal, delegate() { _vm.RecheckProxyBridgeInstallation(); }, 11, false, false, true, null);
                pbActions.Children.Add(recheck);
                pbStack.Children.Add(pbActions);
                pbCard.Child = pbStack;
                body.Children.Add(pbCard);
            }

            // Launch at Login (with explicit Admin/UAC explanation)
            StackPanel loginSection = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 0, 0, 12) };
            StackPanel loginRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };
            _loginBox = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _loginCheckGlyph = new Path
            {
                Data = Geometry.Parse("M3,8 L6.5,11.5 L13,4.5"),
                Stroke = pal.AccentForeground,
                StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            };
            _loginBox.Child = _loginCheckGlyph;
            loginRow.Children.Add(_loginBox);
            loginRow.Children.Add(new TextBlock
            {
                Text = "开机自动启动",
                FontFamily = UIFactory.UiFont,
                FontSize = 12,
                Foreground = pal.PrimaryText,
                VerticalAlignment = VerticalAlignment.Center
            });
            loginRow.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _vm.UpdateLaunchAtLogin(!_vm.LaunchAtLogin);
            };
            loginSection.Children.Add(loginRow);

            _loginHintText = new TextBlock
            {
                FontFamily = UIFactory.UiFont,
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(24, 3, 0, 0)
            };
            loginSection.Children.Add(_loginHintText);
            RefreshLaunchAtLoginUi();
            body.Children.Add(loginSection);

            if (vm.IsProxyBridgeInstalled)
            {
                Border div = UIFactory.Divider(pal);
                div.Margin = new Thickness(0, 2, 0, 10);
                body.Children.Add(div);

                StackPanel tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
                Border logsBtn = UIFactory.CreateTextButton("查看连接日志", pal, delegate()
                {
                    SaveOnly();
                    _vm.NavigateTo(ActiveScreen.Logs());
                }, 11.5, false, false, true, null);
                logsBtn.Margin = new Thickness(0, 0, 8, 0);
                tools.Children.Add(logsBtn);

                Border expBtn = UIFactory.CreateTextButton("导出 .pbprofile", pal, delegate()
                {
                    SaveOnly();
                    _vm.ExportPBProfile();
                }, 11.5, false, false, true, null);
                tools.Children.Add(expBtn);
                body.Children.Add(tools);

                if (!vm.IsAdmin)
                {
                    Border adminBtn = UIFactory.CreateTextButton("以管理员权限重启", pal, delegate() { _vm.TriggerRestartAsAdmin(); }, 11.5, true, false, false, null);
                    adminBtn.HorizontalAlignment = HorizontalAlignment.Left;
                    adminBtn.Margin = new Thickness(0, 2, 0, 4);
                    body.Children.Add(adminBtn);
                }
            }

            if (!vm.IsRunningFromInstallDir)
            {
                Border installCard = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Background = pal.SubtleBg,
                    BorderBrush = pal.BorderBrush,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10),
                    Margin = new Thickness(0, 2, 0, 10)
                };
                DockPanel idp = new DockPanel { LastChildFill = true };
                Border instBtn = UIFactory.CreateTextButton(
                    "安装到本机",
                    pal,
                    delegate() { _vm.TriggerInstallToLocal(); },
                    11, true, false, false,
                    "复制到用户程序目录、创建开始菜单快捷方式并支持系统应用列表卸载");
                instBtn.VerticalAlignment = VerticalAlignment.Center;
                instBtn.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(instBtn, Dock.Right);
                idp.Children.Add(instBtn);

                StackPanel itext = new StackPanel { Orientation = Orientation.Vertical };
                itext.Children.Add(new TextBlock
                {
                    Text = "当前以便携模式运行",
                    FontFamily = UIFactory.UiFont,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = pal.PrimaryText
                });
                itext.Children.Add(new TextBlock
                {
                    Text = "可一键安装到开始菜单与系统应用列表",
                    FontFamily = UIFactory.UiFont,
                    FontSize = 10.5,
                    Foreground = pal.SecondaryText,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                idp.Children.Add(itext);
                installCard.Child = idp;
                body.Children.Add(installCard);
            }

            // Software Updates Section
            Border updDiv = UIFactory.Divider(pal);
            updDiv.Margin = new Thickness(0, 4, 0, 10);
            body.Children.Add(updDiv);

            Border updCard = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = pal.SubtleBg,
                BorderBrush = pal.BorderBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 10)
            };
            StackPanel updStack = new StackPanel { Orientation = Orientation.Vertical };

            DockPanel updHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            TextBlock verLabel = new TextBlock
            {
                Text = "v" + vm.CurrentVersion,
                FontFamily = UIFactory.MonoFont,
                FontSize = 11,
                Foreground = pal.SecondaryText,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(verLabel, Dock.Right);
            updHeader.Children.Add(verLabel);
            updHeader.Children.Add(new TextBlock
            {
                Text = "软件更新",
                FontFamily = UIFactory.UiFont,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.PrimaryText,
                VerticalAlignment = VerticalAlignment.Center
            });
            updStack.Children.Add(updHeader);

            StackPanel autoUpdRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 6)
            };
            _autoUpdateBox = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _autoUpdateCheckGlyph = new Path
            {
                Data = Geometry.Parse("M3,8 L6.5,11.5 L13,4.5"),
                Stroke = pal.AccentForeground,
                StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            };
            _autoUpdateBox.Child = _autoUpdateCheckGlyph;
            autoUpdRow.Children.Add(_autoUpdateBox);
            autoUpdRow.Children.Add(new TextBlock
            {
                Text = "自动检查更新",
                FontFamily = UIFactory.UiFont,
                FontSize = 11.5,
                Foreground = pal.PrimaryText,
                VerticalAlignment = VerticalAlignment.Center
            });
            autoUpdRow.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _vm.SetAutoCheckUpdates(!_vm.Config.AutoCheckUpdates);
            };
            updStack.Children.Add(autoUpdRow);

            _updateStatusText = new TextBlock
            {
                FontFamily = UIFactory.UiFont,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            };
            updStack.Children.Add(_updateStatusText);

            _updateProgressHost = new Border
            {
                Height = 4,
                CornerRadius = new CornerRadius(2),
                Background = pal.BorderBrush,
                Margin = new Thickness(0, 0, 0, 8),
                Visibility = Visibility.Collapsed
            };
            updStack.Children.Add(_updateProgressHost);

            _updateButtonsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal
            };
            updStack.Children.Add(_updateButtonsPanel);

            // ProxyBridge Engine Version & Update Sub-section (inside the same Software Updates card)
            _pbUpdateSection = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(0, 8, 0, 0)
            };
            Border pbUpdDiv = UIFactory.Divider(pal);
            pbUpdDiv.Margin = new Thickness(0, 0, 0, 8);
            _pbUpdateSection.Children.Add(pbUpdDiv);

            DockPanel pbUpdHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            _pbVersionLabel = new TextBlock
            {
                FontFamily = UIFactory.MonoFont,
                FontSize = 11,
                Foreground = pal.SecondaryText,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(_pbVersionLabel, Dock.Right);
            pbUpdHeader.Children.Add(_pbVersionLabel);
            pbUpdHeader.Children.Add(new TextBlock
            {
                Text = "ProxyBridge 引擎",
                FontFamily = UIFactory.UiFont,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.PrimaryText,
                VerticalAlignment = VerticalAlignment.Center
            });
            _pbUpdateSection.Children.Add(pbUpdHeader);

            _pbUpdateStatusText = new TextBlock
            {
                FontFamily = UIFactory.UiFont,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            };
            _pbUpdateSection.Children.Add(_pbUpdateStatusText);

            _pbUpdateButtonsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal
            };
            _pbUpdateSection.Children.Add(_pbUpdateButtonsPanel);
            updStack.Children.Add(_pbUpdateSection);

            updCard.Child = updStack;
            body.Children.Add(updCard);
            RefreshUpdateUi();

            Border div2 = UIFactory.Divider(pal);
            div2.Margin = new Thickness(0, 2, 0, 10);
            body.Children.Add(div2);

            StackPanel footerRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            Border quitBtn = UIFactory.CreateTextButton("退出 ProxyLauncher", pal, delegate() { _vm.TriggerQuit(); }, 11.5, false, true, false, null);
            footerRow.Children.Add(quitBtn);

            if (vm.IsRunningFromInstallDir)
            {
                Border uninstBtn = UIFactory.CreateTextButton("卸载...", pal, delegate() { _vm.TriggerUninstall(); }, 11.5, false, false, true, "卸载 ProxyLauncher 并清理自启动项");
                uninstBtn.Margin = new Thickness(8, 0, 0, 0);
                footerRow.Children.Add(uninstBtn);
            }
            body.Children.Add(footerRow);

            Children.Add(UIFactory.CreateScrollViewer(body));
        }

        public void RefreshLaunchAtLoginUi()
        {
            bool on = _vm.LaunchAtLogin;
            _loginBox.Background = on ? _palette.Accent : _palette.InputBg;
            _loginBox.BorderBrush = on ? _palette.Accent : _palette.BorderBrush;
            _loginBox.BorderThickness = new Thickness(1);
            _loginCheckGlyph.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

            if (_vm.IsProxyBridgeInstalled)
            {
                if (on && _vm.IsLaunchAtLoginElevatedTask)
                {
                    _loginHintText.Text = "已配置管理员计划任务：开机静默进托盘，无需手动点 UAC";
                    _loginHintText.Foreground = _palette.Green;
                }
                else if (on)
                {
                    _loginHintText.Text = "当前为普通权限自启，开机仍会弹 UAC（提权重启后将自动升级）";
                    _loginHintText.Foreground = _palette.Orange;
                }
                else if (_vm.IsAdmin)
                {
                    _loginHintText.Text = "勾选后将注册管理员计划任务，下次开机静默运行、不再弹 UAC";
                    _loginHintText.Foreground = _palette.SecondaryText;
                }
                else
                {
                    _loginHintText.Text = "勾选时将自动弹出 UAC，授权后注册开机免 UAC 的管理员任务";
                    _loginHintText.Foreground = _palette.SecondaryText;
                }
            }
            else
            {
                _loginHintText.Text = "开机静默启动并驻留系统托盘";
                _loginHintText.Foreground = _palette.SecondaryText;
            }
        }

        public void RefreshUpdateUi()
        {
            bool autoOn = _vm.Config.AutoCheckUpdates;
            _autoUpdateBox.Background = autoOn ? _palette.Accent : _palette.InputBg;
            _autoUpdateBox.BorderBrush = autoOn ? _palette.Accent : _palette.BorderBrush;
            _autoUpdateBox.BorderThickness = new Thickness(1);
            _autoUpdateCheckGlyph.Visibility = autoOn ? Visibility.Visible : Visibility.Collapsed;

            UpdateState st = _vm.UpdateState ?? UpdateState.Idle();
            UpdateReleaseInfo rel = st.Release;
            _updateButtonsPanel.Children.Clear();
            _updateProgressHost.Visibility = Visibility.Collapsed;
            _updateProgressHost.Child = null;

            switch (st.Kind)
            {
                case UpdateStateKind.Checking:
                    _updateStatusText.Text = "正在检查 GitHub Releases 最新版本...";
                    _updateStatusText.Foreground = _palette.SecondaryText;
                    break;

                case UpdateStateKind.UpToDate:
                    _updateStatusText.Text = "当前已是最新版本";
                    _updateStatusText.Foreground = _palette.Green;
                    break;

                case UpdateStateKind.Available:
                    string skipHint = (rel != null && string.Equals(rel.Version, _vm.Config.SkippedUpdateVersion, StringComparison.OrdinalIgnoreCase))
                        ? "（已在主界面跳过）"
                        : "";
                    _updateStatusText.Text = string.Format("发现新版本 v{0}{1}", rel != null ? rel.Version : "", skipHint);
                    _updateStatusText.Foreground = _palette.Accent;
                    break;

                case UpdateStateKind.Downloading:
                    int pct = (int)Math.Round(Math.Max(0.0, Math.Min(1.0, st.Progress)) * 100.0);
                    _updateStatusText.Text = string.Format("正在下载 v{0}（{1}%）...", rel != null ? rel.Version : "", pct);
                    _updateStatusText.Foreground = _palette.PrimaryText;
                    _updateProgressHost.Visibility = Visibility.Visible;
                    Grid barHost = new Grid();
                    double clamped = Math.Max(0.01, Math.Min(1.0, st.Progress));
                    barHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(clamped, GridUnitType.Star) });
                    barHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0, 1.0 - clamped), GridUnitType.Star) });
                    Border fill = new Border { CornerRadius = new CornerRadius(2), Background = _palette.Accent };
                    Grid.SetColumn(fill, 0);
                    barHost.Children.Add(fill);
                    _updateProgressHost.Child = barHost;
                    break;

                case UpdateStateKind.Verifying:
                    _updateStatusText.Text = "正在校验安装包 SHA-256 完整性...";
                    _updateStatusText.Foreground = _palette.PrimaryText;
                    break;

                case UpdateStateKind.Installing:
                    _updateStatusText.Text = "校验通过，正在替换程序并重启...";
                    _updateStatusText.Foreground = _palette.Green;
                    break;

                case UpdateStateKind.Error:
                    _updateStatusText.Text = st.Message;
                    _updateStatusText.Foreground = _palette.Orange;
                    break;

                default:
                    _updateStatusText.Text = "点击「检查更新」获取最新正式版本";
                    _updateStatusText.Foreground = _palette.SecondaryText;
                    break;
            }

            if (st.Kind == UpdateStateKind.Downloading)
            {
                Border cancelBtn = UIFactory.CreateTextButton("取消下载", _palette, delegate() { _vm.CancelUpdateDownload(); }, 11, false, false, true, null);
                _updateButtonsPanel.Children.Add(cancelBtn);
                RefreshProxyBridgeUpdateUi();
                return;
            }

            if (st.Kind == UpdateStateKind.Checking || st.Kind == UpdateStateKind.Verifying || st.Kind == UpdateStateKind.Installing)
            {
                RefreshProxyBridgeUpdateUi();
                return;
            }

            if (rel != null)
            {
                Border updBtn = UIFactory.CreateTextButton(
                    st.Kind == UpdateStateKind.Error ? "重试更新" : "立即更新",
                    _palette,
                    delegate() { _vm.StartDownloadAndInstallUpdate(); },
                    11, true, false, false, "下载并验证 SHA-256 后自动热替换重启");
                updBtn.Margin = new Thickness(0, 0, 6, 0);
                _updateButtonsPanel.Children.Add(updBtn);
            }

            Border checkBtn = UIFactory.CreateTextButton(
                "检查更新",
                _palette,
                delegate() { _vm.CheckForUpdatesAsync(true); },
                11, false, false, true, null);
            checkBtn.Margin = new Thickness(0, 0, 6, 0);
            _updateButtonsPanel.Children.Add(checkBtn);

            Border notesBtn = UIFactory.CreateTextButton(
                "更新说明",
                _palette,
                delegate() { _vm.OpenUpdateReleaseNotes(); },
                11, false, false, false, "在浏览器查看 GitHub Releases 更新日志");
            _updateButtonsPanel.Children.Add(notesBtn);

            RefreshProxyBridgeUpdateUi();
        }

        private void RefreshProxyBridgeUpdateUi()
        {
            if (!_vm.IsProxyBridgeInstalled)
            {
                _pbUpdateSection.Visibility = Visibility.Collapsed;
                return;
            }
            _pbUpdateSection.Visibility = Visibility.Visible;

            string ver = _vm.ProxyBridgeVersion;
            _pbVersionLabel.Text = string.IsNullOrEmpty(ver) ? "版本未知" : ("v" + ver);

            ProxyBridgeUpdateState st = _vm.ProxyBridgeUpdateState ?? ProxyBridgeUpdateState.Idle();
            ProxyBridgeReleaseInfo rel = st.Release;
            _pbUpdateButtonsPanel.Children.Clear();
            _pbUpdateButtonsPanel.Visibility = Visibility.Collapsed;

            bool tooOld = _vm.IsProxyBridgeVersionTooOld;
            bool showDownload = false;
            bool isMajorNotice = false;

            if (tooOld)
            {
                if (st.Kind == ProxyBridgeUpdateStateKind.Available && rel != null)
                {
                    _pbUpdateStatusText.Text = string.Format("当前版本过旧（需 v{0}+），建议升级至 v{1}", ProxyBridgeUpdater.MinSupportedVersion, rel.Version);
                }
                else
                {
                    _pbUpdateStatusText.Text = string.Format("当前版本过旧（需 v{0}+），部分分流规则可能失效", ProxyBridgeUpdater.MinSupportedVersion);
                }
                _pbUpdateStatusText.Foreground = _palette.Orange;
                showDownload = true;
            }
            else
            {
                switch (st.Kind)
                {
                    case ProxyBridgeUpdateStateKind.Checking:
                        _pbUpdateStatusText.Text = "正在检查 ProxyBridge 最新版本...";
                        _pbUpdateStatusText.Foreground = _palette.SecondaryText;
                        break;

                    case ProxyBridgeUpdateStateKind.UpToDate:
                        _pbUpdateStatusText.Text = "当前已是最新版本";
                        _pbUpdateStatusText.Foreground = _palette.Green;
                        break;

                    case ProxyBridgeUpdateStateKind.Available:
                        string noteSuffix = (rel != null && !string.IsNullOrEmpty(rel.Note)) ? ("（" + rel.Note + "）") : "";
                        _pbUpdateStatusText.Text = string.Format("发现新版本 v{0}{1}", rel != null ? rel.Version : "", noteSuffix);
                        _pbUpdateStatusText.Foreground = _palette.Accent;
                        showDownload = true;
                        break;

                    case ProxyBridgeUpdateStateKind.MajorVersionNotice:
                        _pbUpdateStatusText.Text = string.Format("上游有大版本 v{0}（请先确认兼容性）", rel != null ? rel.Version : "");
                        _pbUpdateStatusText.Foreground = _palette.SecondaryText;
                        showDownload = true;
                        isMajorNotice = true;
                        break;

                    case ProxyBridgeUpdateStateKind.Error:
                        _pbUpdateStatusText.Text = st.Message;
                        _pbUpdateStatusText.Foreground = _palette.Orange;
                        break;

                    default:
                        _pbUpdateStatusText.Text = "将随软件更新自动检测新版本";
                        _pbUpdateStatusText.Foreground = _palette.SecondaryText;
                        break;
                }
            }

            if (showDownload)
            {
                _pbUpdateButtonsPanel.Visibility = Visibility.Visible;
                _pbUpdateStatusText.Margin = new Thickness(0, 0, 0, 6);

                Border dlBtn = UIFactory.CreateTextButton(
                    isMajorNotice ? "查看说明" : "前往下载",
                    _palette,
                    delegate() { _vm.OpenProxyBridgeDownloadPage(); },
                    11,
                    !isMajorNotice,
                    false,
                    isMajorNotice,
                    "在浏览器打开 ProxyBridge 官方 Releases 页面");
                dlBtn.Margin = new Thickness(0, 0, 6, 0);
                _pbUpdateButtonsPanel.Children.Add(dlBtn);

                Border recheckBtn = UIFactory.CreateTextButton(
                    "重新检测",
                    _palette,
                    delegate() { _vm.RecheckProxyBridgeInstallation(); },
                    11,
                    false,
                    false,
                    true,
                    "升级完成后点击刷新本机 ProxyBridge 版本与引擎状态");
                _pbUpdateButtonsPanel.Children.Add(recheckBtn);
            }
            else
            {
                _pbUpdateStatusText.Margin = new Thickness(0);
            }
        }

        private void SaveOnly()
        {
            _vm.UpdateGlobalSettings(_proxyBox.Text, _pbProxyType, _pbEnableDNS, _autoResumeAfterTun);
        }

        private void SaveAndClose()
        {
            string prevURL = _vm.Config.ProxyURL;
            SaveOnly();
            _vm.NavigateTo(ActiveScreen.Apps());
            if (!string.Equals(prevURL, _vm.Config.ProxyURL, StringComparison.OrdinalIgnoreCase))
            {
                _vm.ShowToast(ToastKind.Success, "代理地址已更新");
            }
            System.Threading.Tasks.Task.Run(async delegate() { await _vm.CheckProxyAsync(); });
        }
    }

    // ── Screen 4: Real-Time Logs View ────────────────────────────────────────

    internal sealed class LogsScreenView : DockPanel
    {
        private const int MaxVisibleLogs = 200;

        private sealed class LogRowItem
        {
            public ProxyBridgeLogLine Source { get; set; }
            public string Timestamp { get; set; }
            public string DisplayText { get; set; }
            public Brush TextBrush { get; set; }
        }

        private readonly AppViewModel _vm;
        private readonly ThemePalette _palette;
        private readonly TextBlock _countText;
        private readonly ListBox _listBox;
        private readonly TextBlock _emptyState;
        private readonly ObservableCollection<LogRowItem> _items = new ObservableCollection<LogRowItem>();
        private readonly DispatcherTimer _refreshTimer;
        private bool _onlyProxied = true;
        private bool _lastFilterOnlyProxied = true;
        private ProxyBridgeLogLine _lastTopSource;
        private int _lastFilteredCount = -1;

        public LogsScreenView(AppViewModel vm, ThemePalette pal)
        {
            _vm = vm;
            _palette = pal;
            LastChildFill = true;

            _refreshTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
            _refreshTimer.Interval = TimeSpan.FromMilliseconds(200);
            _refreshTimer.Tick += delegate(object s, EventArgs e)
            {
                _refreshTimer.Stop();
                RefreshLogsNow(false);
            };
            Unloaded += delegate(object s, RoutedEventArgs e)
            {
                StopRefreshTimer();
            };

            Grid header = new Grid { Margin = new Thickness(12, 10, 12, 9) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border back = UIFactory.CreateBackButton("设置", pal, delegate() { _vm.NavigateTo(ActiveScreen.Settings()); });
            Grid.SetColumn(back, 0);
            header.Children.Add(back);

            TextBlock title = new TextBlock
            {
                Text = "连接日志",
                FontFamily = UIFactory.UiFont,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.PrimaryText,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(title, 1);
            header.Children.Add(title);

            Border clearBtn = UIFactory.CreateTextButton("清空", pal, delegate()
            {
                _vm.ClearPBLogs();
                RefreshLogsNow(true);
            }, 11.5, false, false, false, null);
            Grid.SetColumn(clearBtn, 2);
            header.Children.Add(clearBtn);

            DockPanel.SetDock(header, Dock.Top);
            Children.Add(header);

            Border d1 = UIFactory.Divider(pal);
            DockPanel.SetDock(d1, Dock.Top);
            Children.Add(d1);

            DockPanel sub = new DockPanel { Margin = new Thickness(14, 6, 14, 6) };
            _countText = new TextBlock
            {
                FontFamily = UIFactory.UiFont,
                FontSize = 10.5,
                Foreground = pal.SecondaryText,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(_countText, Dock.Right);
            sub.Children.Add(_countText);

            StackPanel onlyCheck = UIFactory.CreateStyledCheckbox("仅看代理", _onlyProxied, pal, delegate(bool v)
            {
                _onlyProxied = v;
                RefreshLogsNow(true);
            });
            sub.Children.Add(onlyCheck);

            DockPanel.SetDock(sub, Dock.Top);
            Children.Add(sub);

            Border d2 = UIFactory.Divider(pal);
            DockPanel.SetDock(d2, Dock.Top);
            Children.Add(d2);

            _listBox = CreateVirtualizedListBox(pal);
            _listBox.ItemsSource = _items;

            _emptyState = new TextBlock
            {
                Text = "暂无代理连接记录",
                FontFamily = UIFactory.UiFont,
                FontSize = 12,
                Foreground = pal.SecondaryText,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };

            Grid contentGrid = new Grid();
            contentGrid.Children.Add(_listBox);
            contentGrid.Children.Add(_emptyState);
            Children.Add(contentGrid);

            RefreshLogsNow(true);
        }

        private ListBox CreateVirtualizedListBox(ThemePalette pal)
        {
            ListBox lb = new ListBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(12, 6, 12, 6),
                SelectionMode = SelectionMode.Single,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };

            ScrollViewer.SetHorizontalScrollBarVisibility(lb, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(lb, ScrollBarVisibility.Auto);
            ScrollViewer.SetCanContentScroll(lb, true);
            VirtualizingStackPanel.SetIsVirtualizing(lb, true);
            VirtualizingStackPanel.SetVirtualizationMode(lb, VirtualizationMode.Recycling);

            // Lightweight row template using TextBlock (instead of heavy TextBox per row)
            FrameworkElementFactory rootStack = new FrameworkElementFactory(typeof(StackPanel));
            rootStack.SetValue(StackPanel.OrientationProperty, Orientation.Vertical);
            rootStack.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 2, 0, 2));

            FrameworkElementFactory tsFactory = new FrameworkElementFactory(typeof(TextBlock));
            tsFactory.SetBinding(TextBlock.TextProperty, new Binding("Timestamp"));
            tsFactory.SetValue(TextBlock.FontFamilyProperty, UIFactory.MonoFont);
            tsFactory.SetValue(TextBlock.FontSizeProperty, 9.5);
            tsFactory.SetValue(TextBlock.ForegroundProperty, pal.SecondaryText);
            rootStack.AppendChild(tsFactory);

            FrameworkElementFactory msgFactory = new FrameworkElementFactory(typeof(TextBlock));
            msgFactory.SetBinding(TextBlock.TextProperty, new Binding("DisplayText"));
            msgFactory.SetBinding(TextBlock.ForegroundProperty, new Binding("TextBrush"));
            msgFactory.SetValue(TextBlock.FontFamilyProperty, UIFactory.MonoFont);
            msgFactory.SetValue(TextBlock.FontSizeProperty, 10.5);
            msgFactory.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            msgFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 1, 0, 3));
            rootStack.AppendChild(msgFactory);

            FrameworkElementFactory divFactory = new FrameworkElementFactory(typeof(Border));
            divFactory.SetValue(FrameworkElement.HeightProperty, 1.0);
            divFactory.SetValue(Border.BackgroundProperty, pal.DividerBrush);
            divFactory.SetValue(UIElement.OpacityProperty, 0.5);
            divFactory.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
            rootStack.AppendChild(divFactory);

            DataTemplate itemTpl = new DataTemplate { VisualTree = rootStack };
            lb.ItemTemplate = itemTpl;

            // Clean container style without classic blue selection box
            Style itemStyle = new Style(typeof(ListBoxItem));
            itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(4, 2, 4, 2)));
            itemStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0)));
            itemStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            itemStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            itemStyle.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));

            FrameworkElementFactory bdFactory = new FrameworkElementFactory(typeof(Border));
            bdFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            bdFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bdFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            FrameworkElementFactory cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            bdFactory.AppendChild(cpFactory);
            ControlTemplate containerTpl = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = bdFactory };
            itemStyle.Setters.Add(new Setter(Control.TemplateProperty, containerTpl));

            Trigger hoverTrig = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrig.Setters.Add(new Setter(Control.BackgroundProperty, pal.SubtleBg));
            itemStyle.Triggers.Add(hoverTrig);

            Trigger selTrig = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
            selTrig.Setters.Add(new Setter(Control.BackgroundProperty, pal.HoverTileBg));
            itemStyle.Triggers.Add(selTrig);

            lb.ItemContainerStyle = itemStyle;

            // Support Ctrl+C and right-click copy on selected log row
            lb.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                {
                    CopySelectedLog(lb);
                    e.Handled = true;
                }
            };

            ContextMenu ctx = new ContextMenu();
            MenuItem copySelectedItem = new MenuItem { Header = "复制选中日志 (Ctrl+C)" };
            copySelectedItem.Click += delegate(object s, RoutedEventArgs e) { CopySelectedLog(lb); };
            ctx.Items.Add(copySelectedItem);

            MenuItem copyAllItem = new MenuItem { Header = "复制当前显示日志" };
            copyAllItem.Click += delegate(object s, RoutedEventArgs e) { CopyAllVisibleLogs(); };
            ctx.Items.Add(copyAllItem);
            lb.ContextMenu = ctx;

            return lb;
        }

        private void CopySelectedLog(ListBox lb)
        {
            LogRowItem row = lb.SelectedItem as LogRowItem;
            if (row == null) return;
            try
            {
                Clipboard.SetText(row.Timestamp + " " + row.DisplayText);
            }
            catch { }
        }

        private void CopyAllVisibleLogs()
        {
            if (_items.Count == 0) return;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _items.Count; i++)
            {
                sb.Append(_items[i].Timestamp).Append(' ').AppendLine(_items[i].DisplayText);
            }
            try
            {
                Clipboard.SetText(sb.ToString());
            }
            catch { }
        }

        public void StopRefreshTimer()
        {
            if (_refreshTimer != null && _refreshTimer.IsEnabled)
            {
                _refreshTimer.Stop();
            }
        }

        public void ScheduleRefreshLogs()
        {
            if (_vm.PbLogs.Count == 0)
            {
                StopRefreshTimer();
                RefreshLogsNow(true);
                return;
            }
            if (!_refreshTimer.IsEnabled)
            {
                _refreshTimer.Start();
            }
        }

        public void RefreshLogs()
        {
            RefreshLogsNow(true);
        }

        private bool MatchesFilter(ProxyBridgeLogLine item)
        {
            if (item == null) return false;
            if (_onlyProxied && item.Text.IndexOf("via direct", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }
            return true;
        }

        private LogRowItem ToRowItem(ProxyBridgeLogLine item)
        {
            return new LogRowItem
            {
                Source = item,
                Timestamp = item.Timestamp,
                DisplayText = CleanText(item.Text),
                TextBrush = LineColor(item)
            };
        }

        private void RefreshLogsNow(bool forceRebuild)
        {
            List<ProxyBridgeLogLine> logs = _vm.PbLogs;
            bool canIncremental = !forceRebuild
                && _lastFilterOnlyProxied == _onlyProxied
                && _items.Count > 0
                && _lastTopSource != null;

            if (canIncremental)
            {
                List<LogRowItem> newlyAdded = new List<LogRowItem>();
                bool foundAnchor = false;
                int totalFiltered = 0;

                for (int i = logs.Count - 1; i >= 0; i--)
                {
                    ProxyBridgeLogLine item = logs[i];
                    if (!MatchesFilter(item)) continue;
                    totalFiltered++;

                    if (!foundAnchor)
                    {
                        if (ReferenceEquals(item, _lastTopSource))
                        {
                            foundAnchor = true;
                        }
                        else if (newlyAdded.Count < MaxVisibleLogs)
                        {
                            newlyAdded.Add(ToRowItem(item));
                        }
                    }
                }

                if (foundAnchor && newlyAdded.Count < MaxVisibleLogs)
                {
                    if (newlyAdded.Count > 0)
                    {
                        for (int i = newlyAdded.Count - 1; i >= 0; i--)
                        {
                            _items.Insert(0, newlyAdded[i]);
                        }
                        while (_items.Count > MaxVisibleLogs)
                        {
                            _items.RemoveAt(_items.Count - 1);
                        }
                        _lastTopSource = _items.Count > 0 ? _items[0].Source : null;
                    }
                    UpdateHeaderAndEmptyState(totalFiltered);
                    return;
                }
            }

            // Full sync into persistent ObservableCollection (preserves ListBox & ScrollViewer)
            List<LogRowItem> visible = new List<LogRowItem>(MaxVisibleLogs);
            int filteredCount = 0;
            for (int i = logs.Count - 1; i >= 0; i--)
            {
                ProxyBridgeLogLine item = logs[i];
                if (!MatchesFilter(item)) continue;
                filteredCount++;
                if (visible.Count < MaxVisibleLogs)
                {
                    visible.Add(ToRowItem(item));
                }
            }

            _items.Clear();
            for (int i = 0; i < visible.Count; i++)
            {
                _items.Add(visible[i]);
            }
            _lastFilterOnlyProxied = _onlyProxied;
            _lastTopSource = _items.Count > 0 ? _items[0].Source : null;
            UpdateHeaderAndEmptyState(filteredCount);
        }

        private void UpdateHeaderAndEmptyState(int filteredCount)
        {
            if (filteredCount != _lastFilteredCount)
            {
                _lastFilteredCount = filteredCount;
                _countText.Text = string.Format("最新在顶 · {0} 条", filteredCount);
            }

            bool empty = filteredCount == 0;
            _emptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            _listBox.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        }

        private static string CleanText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            if (raw.StartsWith("[CONN] ")) return raw.Substring(7);
            if (raw.StartsWith("[LOG]  ")) return raw.Substring(7);
            if (raw.StartsWith("[LOG] ")) return raw.Substring(6);
            return raw;
        }

        private Brush LineColor(ProxyBridgeLogLine item)
        {
            if (item.IsError) return _palette.Red;
            if (item.Text.IndexOf("via direct", StringComparison.OrdinalIgnoreCase) >= 0) return _palette.SecondaryText;
            if (item.Text.IndexOf(" via ", StringComparison.OrdinalIgnoreCase) >= 0) return _palette.Green;
            return _palette.PrimaryText;
        }
    }

    // ── Screen 5: Per-App Detail View ────────────────────────────────────────

    internal sealed class AppDetailScreenView : DockPanel
    {
        private readonly AppViewModel _vm;
        private readonly AppEntry _entry;
        private readonly ThemePalette _pal;
        private readonly PerAppConfig _perApp;
        private readonly TextBox _extraPatternsBox;
        private readonly TextBox _customProxyBox;
        private readonly TextBox _previewBox;
        private readonly StackPanel _autoSectionPanel;
        private readonly WrapPanel _autoChipsWrap;
        private readonly Border _resetIgnoredBtn;
        private readonly TextBlock _autoEmptyHint;

        public AppDetailScreenView(AppViewModel vm, AppEntry entry, ThemePalette pal)
        {
            _vm = vm;
            _entry = entry;
            _pal = pal;
            _perApp = vm.GetPerAppConfig(entry.Path);
            LastChildFill = true;

            Grid header = new Grid { Margin = new Thickness(12, 10, 12, 9) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border back = UIFactory.CreateBackButton("返回", pal, delegate()
            {
                Save();
                _vm.NavigateTo(ActiveScreen.Apps());
            });
            Grid.SetColumn(back, 0);
            header.Children.Add(back);

            TextBlock title = new TextBlock
            {
                Text = entry.Name,
                FontFamily = UIFactory.UiFont,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.PrimaryText,
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 6, 0)
            };
            Grid.SetColumn(title, 1);
            header.Children.Add(title);

            FrameworkElement rightSpacer = new Border { Width = 46 };
            Grid.SetColumn(rightSpacer, 2);
            header.Children.Add(rightSpacer);

            DockPanel.SetDock(header, Dock.Top);
            Children.Add(header);

            Border d1 = UIFactory.Divider(pal);
            DockPanel.SetDock(d1, Dock.Top);
            Children.Add(d1);

            StackPanel body = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(14) };

            if (vm.IsProxyBridgeInstalled)
            {
                body.Children.Add(new TextBlock
                {
                    Text = "协议",
                    FontFamily = UIFactory.UiFont,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = pal.PrimaryText,
                    Margin = new Thickness(0, 0, 0, 5)
                });

                int protoIdx = _perApp.PbProtocol == ProxyBridgeProtocol.Udp ? 1 : (_perApp.PbProtocol == ProxyBridgeProtocol.Both ? 2 : 0);
                Border seg = UIFactory.CreateSegmentedControl(
                    new string[] { "仅 TCP（推荐）", "仅 UDP", "TCP + UDP" },
                    protoIdx,
                    pal,
                    delegate(int idx)
                    {
                        _perApp.PbProtocol = idx == 1 ? ProxyBridgeProtocol.Udp : (idx == 2 ? ProxyBridgeProtocol.Both : ProxyBridgeProtocol.Tcp);
                    });
                seg.Margin = new Thickness(0, 0, 0, 12);
                body.Children.Add(seg);

                body.Children.Add(new TextBlock
                {
                    Text = "补充进程名（可选，分号分隔）",
                    FontFamily = UIFactory.UiFont,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = pal.PrimaryText,
                    Margin = new Thickness(0, 0, 0, 5)
                });

                Border extraBox = UIFactory.CreateRoundedTextBox(_perApp.PbExtraPatterns, "例如：helper.exe; worker.exe", pal, true, out _extraPatternsBox);
                extraBox.Margin = new Thickness(0, 0, 0, 10);
                body.Children.Add(extraBox);

                // Auto-discovered companion processes section (chips with one-click ignore & reset)
                _autoSectionPanel = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    Margin = new Thickness(0, 0, 0, 10)
                };

                DockPanel autoHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
                _resetIgnoredBtn = UIFactory.CreateTextButton(
                    "重置忽略",
                    pal,
                    delegate() { _vm.ResetIgnoredPatterns(_entry.Path); },
                    10.5, false, false, true, "恢复已被屏蔽的自动发现规则");
                DockPanel.SetDock(_resetIgnoredBtn, Dock.Right);
                autoHeader.Children.Add(_resetIgnoredBtn);

                autoHeader.Children.Add(new TextBlock
                {
                    Text = "自动发现的关联进程",
                    FontFamily = UIFactory.UiFont,
                    FontSize = 11.0,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = pal.PrimaryText,
                    VerticalAlignment = VerticalAlignment.Center
                });
                _autoSectionPanel.Children.Add(autoHeader);

                _autoChipsWrap = new WrapPanel
                {
                    Orientation = Orientation.Horizontal
                };
                _autoSectionPanel.Children.Add(_autoChipsWrap);

                _autoEmptyHint = new TextBlock
                {
                    Text = "部分自动发现规则已屏蔽，可点击右侧「重置忽略」恢复",
                    FontFamily = UIFactory.UiFont,
                    FontSize = 10.5,
                    Foreground = pal.SecondaryText,
                    TextWrapping = TextWrapping.Wrap
                };
                _autoSectionPanel.Children.Add(_autoEmptyHint);
                body.Children.Add(_autoSectionPanel);

                body.Children.Add(new TextBlock
                {
                    Text = "当前匹配规则",
                    FontFamily = UIFactory.UiFont,
                    FontSize = 10.5,
                    Foreground = pal.SecondaryText,
                    Margin = new Thickness(0, 0, 0, 4)
                });

                Border previewWrap = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Background = pal.SubtleBg,
                    Padding = new Thickness(7, 5, 7, 5),
                    Margin = new Thickness(0, 0, 0, 12)
                };
                _previewBox = new TextBox
                {
                    Text = ProxyBridgeController.AutoProcessPatterns(entry, _perApp),
                    FontFamily = UIFactory.MonoFont,
                    FontSize = 10.5,
                    Foreground = pal.SecondaryText,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    IsReadOnly = true,
                    TextWrapping = TextWrapping.Wrap,
                    Padding = new Thickness(0)
                };
                previewWrap.Child = _previewBox;
                body.Children.Add(previewWrap);

                RefreshAutoPatternsUi();

                _extraPatternsBox.TextChanged += delegate(object s, TextChangedEventArgs e)
                {
                    _perApp.PbExtraPatterns = _extraPatternsBox.Text;
                    _previewBox.Text = ProxyBridgeController.AutoProcessPatterns(_entry, _perApp);
                };
            }

            body.Children.Add(new TextBlock
            {
                Text = "专属代理地址（留空沿用全局）",
                FontFamily = UIFactory.UiFont,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.PrimaryText,
                Margin = new Thickness(0, 0, 0, 5)
            });

            Border customProxyWrap = UIFactory.CreateRoundedTextBox(_perApp.CustomProxyURL, vm.Config.ProxyURL, pal, true, out _customProxyBox);
            customProxyWrap.Margin = new Thickness(0, 0, 0, 14);
            body.Children.Add(customProxyWrap);

            Border div = UIFactory.Divider(pal);
            div.Margin = new Thickness(0, 0, 0, 10);
            body.Children.Add(div);

            DockPanel footer = new DockPanel();
            Border removeBtn = UIFactory.CreateTextButton("移出列表", pal, delegate() { _vm.RemoveManagedApp(_entry); }, 11.5, false, true, false, null);
            DockPanel.SetDock(removeBtn, Dock.Right);
            footer.Children.Add(removeBtn);

            Border restartBtn = UIFactory.CreateTextButton(
                entry.IsRunning ? "重启应用" : "打开应用",
                pal,
                delegate()
                {
                    Save();
                    _vm.NavigateTo(ActiveScreen.Apps());
                    _vm.OpenOrRestartApp(_entry);
                },
                11.5, false, false, true, null);
            restartBtn.HorizontalAlignment = HorizontalAlignment.Left;
            footer.Children.Add(restartBtn);
            body.Children.Add(footer);

            Children.Add(UIFactory.CreateScrollViewer(body));
        }

        public void RefreshAutoPatternsUi()
        {
            if (_autoSectionPanel == null || _autoChipsWrap == null || _previewBox == null) return;

            PerAppConfig latest = _vm.GetPerAppConfig(_entry.Path);
            _perApp.PbAutoPatterns = latest.PbAutoPatterns != null
                ? new List<string>(latest.PbAutoPatterns)
                : new List<string>();
            _perApp.PbIgnoredPatterns = latest.PbIgnoredPatterns != null
                ? new List<string>(latest.PbIgnoredPatterns)
                : new List<string>();

            bool hasAuto = _perApp.PbAutoPatterns.Count > 0;
            bool hasIgnored = _perApp.PbIgnoredPatterns.Count > 0;

            _autoSectionPanel.Visibility = (hasAuto || hasIgnored) ? Visibility.Visible : Visibility.Collapsed;
            _resetIgnoredBtn.Visibility = hasIgnored ? Visibility.Visible : Visibility.Collapsed;
            _autoEmptyHint.Visibility = (!hasAuto && hasIgnored) ? Visibility.Visible : Visibility.Collapsed;
            _autoChipsWrap.Visibility = hasAuto ? Visibility.Visible : Visibility.Collapsed;

            _autoChipsWrap.Children.Clear();
            for (int i = 0; i < _perApp.PbAutoPatterns.Count; i++)
            {
                string pat = _perApp.PbAutoPatterns[i];
                _autoChipsWrap.Children.Add(CreateAutoPatternChip(pat));
            }

            _previewBox.Text = ProxyBridgeController.AutoProcessPatterns(_entry, _perApp);
        }

        private UIElement CreateAutoPatternChip(string pattern)
        {
            Border chip = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = _pal.SubtleBg,
                BorderBrush = _pal.BorderBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 2.5, 4, 2.5),
                Margin = new Thickness(0, 0, 5, 5),
                ToolTip = pattern
            };

            StackPanel sp = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            string display = pattern;
            if (display.Length > 34)
            {
                display = "..." + display.Substring(display.Length - 31);
            }

            sp.Children.Add(new TextBlock
            {
                Text = display,
                FontFamily = UIFactory.MonoFont,
                FontSize = 10.5,
                Foreground = _pal.PrimaryText,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            });

            TextBlock closeGlyph = new TextBlock
            {
                Text = "×",
                FontFamily = UIFactory.UiFont,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.SecondaryText,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, -1, 0, 0)
            };

            Border removeBtn = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(8),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = closeGlyph,
                ToolTip = "移除并屏蔽该自动关联规则"
            };
            removeBtn.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                removeBtn.Background = _pal.HoverTileBg;
                closeGlyph.Foreground = _pal.Red;
            };
            removeBtn.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                removeBtn.Background = Brushes.Transparent;
                closeGlyph.Foreground = _pal.SecondaryText;
            };
            removeBtn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _vm.IgnoreAutoLearnedPattern(_entry.Path, pattern);
            };

            sp.Children.Add(removeBtn);
            chip.Child = sp;
            return chip;
        }

        private void Save()
        {
            _perApp.CustomProxyURL = _customProxyBox != null ? _customProxyBox.Text : "";
            if (_extraPatternsBox != null) _perApp.PbExtraPatterns = _extraPatternsBox.Text;
            _vm.UpdatePerAppConfig(_perApp, _entry.Path);
        }
    }
}
