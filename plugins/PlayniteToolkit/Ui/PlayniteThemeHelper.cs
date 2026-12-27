using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace PlayniteToolkit
{
    public sealed class ToolkitRelayCommand : ICommand
    {
        private readonly Action _execute;
        private readonly Func<bool> _canExecute;

        public ToolkitRelayCommand(Action execute, Func<bool> canExecute = null)
        {
            _execute = execute;
            _canExecute = canExecute;
        }

        public event EventHandler CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object parameter)
        {
            return _canExecute == null || _canExecute();
        }

        public void Execute(object parameter)
        {
            if (_execute != null && CanExecute(parameter))
            {
                _execute();
            }
        }
    }

    public enum ToolkitPillTone
    {
        Neutral = 0,
        Accent = 1,
        Success = 2,
        Warning = 3,
        Danger = 4
    }

    public enum ToolkitButtonTone
    {
        Default = 0,
        Primary = 1,
        Danger = 2
    }

    /// <summary>
    /// Cached snapshot of resolved Playnite theme brushes so virtualized lists and
    /// recycled rows never trigger per-element TryFindResource overhead.
    /// </summary>
    public sealed class ToolkitThemePalette
    {
        public bool IsLight { get; set; }
        public Brush WindowBg { get; set; }
        public Brush TextPrimary { get; set; }
        public Brush TextMuted { get; set; }
        public Brush Accent { get; set; }
        public Brush Success { get; set; }
        public Brush Warning { get; set; }
        public Brush Danger { get; set; }
        public Brush Surface { get; set; }
        public Brush Row { get; set; }
        public Brush Border { get; set; }
        public Brush Divider { get; set; }
        public Brush DangerBorder { get; set; }
        public Brush PillNeutralBg { get; set; }
        public Brush PillAccentBg { get; set; }
        public Brush PillSuccessBg { get; set; }
        public Brush PillWarningBg { get; set; }
        public Brush PillDangerBg { get; set; }

        public Brush GetPillBg(ToolkitPillTone tone)
        {
            switch (tone)
            {
                case ToolkitPillTone.Accent: return PillAccentBg;
                case ToolkitPillTone.Success: return PillSuccessBg;
                case ToolkitPillTone.Warning: return PillWarningBg;
                case ToolkitPillTone.Danger: return PillDangerBg;
                default: return PillNeutralBg;
            }
        }

        public Brush GetToneFg(ToolkitPillTone tone)
        {
            switch (tone)
            {
                case ToolkitPillTone.Accent: return Accent;
                case ToolkitPillTone.Success: return Success;
                case ToolkitPillTone.Warning: return Warning;
                case ToolkitPillTone.Danger: return Danger;
                default: return TextMuted;
            }
        }
    }

    /// <summary>
    /// Shared WPF styling and virtualization helpers that bind to Playnite's active theme
    /// (Default, Harmony, third-party Dark/Light themes) with zero per-row resource churn.
    /// </summary>
    public static class ToolkitUi
    {
        private static readonly SolidColorBrush FallbackWindowBg = Freeze(Color.FromRgb(0x1F, 0x20, 0x26));
        private static readonly SolidColorBrush FallbackTextPrimary = Freeze(Color.FromRgb(0xEE, 0xF2, 0xF7));
        private static readonly SolidColorBrush FallbackTextMuted = Freeze(Color.FromRgb(0x9C, 0xA6, 0xB8));
        private static readonly SolidColorBrush FallbackAccent = Freeze(Color.FromRgb(0x55, 0xCD, 0xFF));
        private static readonly SolidColorBrush FallbackSuccess = Freeze(Color.FromRgb(0x78, 0xFF, 0xA0));
        private static readonly SolidColorBrush FallbackWarning = Freeze(Color.FromRgb(0xFF, 0xE0, 0x82));
        private static readonly SolidColorBrush FallbackDanger = Freeze(Color.FromRgb(0xFF, 0x6B, 0x6B));

        private static readonly SolidColorBrush DarkSurfaceBg = Freeze(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF));
        private static readonly SolidColorBrush DarkRowBg = Freeze(Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF));
        private static readonly SolidColorBrush DarkBorder = Freeze(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
        private static readonly SolidColorBrush DarkDivider = Freeze(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));

        private static readonly SolidColorBrush LightSurfaceBg = Freeze(Color.FromArgb(0x09, 0x00, 0x00, 0x00));
        private static readonly SolidColorBrush LightRowBg = Freeze(Color.FromArgb(0x05, 0x00, 0x00, 0x00));
        private static readonly SolidColorBrush LightBorder = Freeze(Color.FromArgb(0x20, 0x00, 0x00, 0x00));
        private static readonly SolidColorBrush LightDivider = Freeze(Color.FromArgb(0x18, 0x00, 0x00, 0x00));

        private static readonly SolidColorBrush DarkPillNeutral = Freeze(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
        private static readonly SolidColorBrush LightPillNeutral = Freeze(Color.FromArgb(0x12, 0x00, 0x00, 0x00));
        private static readonly SolidColorBrush DarkPillSuccess = Freeze(Color.FromArgb(0x24, 0x4A, 0xDE, 0x80));
        private static readonly SolidColorBrush LightPillSuccess = Freeze(Color.FromArgb(0x22, 0x16, 0xA3, 0x4A));
        private static readonly SolidColorBrush DarkPillWarning = Freeze(Color.FromArgb(0x26, 0xFB, 0xBF, 0x24));
        private static readonly SolidColorBrush LightPillWarning = Freeze(Color.FromArgb(0x24, 0xD9, 0x77, 0x06));
        private static readonly SolidColorBrush DarkPillDanger = Freeze(Color.FromArgb(0x28, 0xF8, 0x71, 0x71));
        private static readonly SolidColorBrush LightPillDanger = Freeze(Color.FromArgb(0x22, 0xDC, 0x26, 0x26));
        private static readonly SolidColorBrush DangerBorderBrush = Freeze(Color.FromArgb(0x66, 0xF8, 0x71, 0x71));

        private static ToolkitThemePalette _cachedPalette;
        private static DateTime _paletteCachedUtc = DateTime.MinValue;
        private static ControlTemplate _virtualizedItemsControlTemplate;
        private static ItemsPanelTemplate _virtualizedStackPanelTemplate;

        private static SolidColorBrush Freeze(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static Brush ResolveBrushOnce(Brush fallback, params string[] keys)
        {
            if (Application.Current != null && keys != null)
            {
                for (int i = 0; i < keys.Length; i++)
                {
                    string key = keys[i];
                    if (string.IsNullOrEmpty(key)) continue;
                    try
                    {
                        var found = Application.Current.TryFindResource(key) as Brush;
                        if (found != null) return found;
                    }
                    catch { }
                }
            }
            return fallback;
        }

        public static void InvalidatePalette()
        {
            _cachedPalette = null;
            _paletteCachedUtc = DateTime.MinValue;
        }

        public static ToolkitThemePalette GetPalette()
        {
            DateTime now = DateTime.UtcNow;
            if (_cachedPalette != null && (now - _paletteCachedUtc).TotalSeconds < 5.0)
            {
                return _cachedPalette;
            }

            Brush textPrimary = ResolveBrushOnce(FallbackTextPrimary, "TextBrush");
            bool light = false;
            var scb = textPrimary as SolidColorBrush;
            if (scb != null)
            {
                Color c = scb.Color;
                light = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) < 128.0;
            }

            Brush accent = ResolveBrushOnce(FallbackAccent, "GlyphBrush");
            Color accentColor = FallbackAccent.Color;
            var accentScb = accent as SolidColorBrush;
            if (accentScb != null) accentColor = accentScb.Color;

            var p = new ToolkitThemePalette
            {
                IsLight = light,
                WindowBg = ResolveBrushOnce(FallbackWindowBg, "WindowBackgroundBrush", "WindowBackgourndBrush", "PopupBackgroundBrush"),
                TextPrimary = textPrimary,
                TextMuted = ResolveBrushOnce(FallbackTextMuted, "TextBrushDarker"),
                Accent = accent,
                Success = ResolveBrushOnce(FallbackSuccess, "PositiveRatingBrush"),
                Warning = ResolveBrushOnce(FallbackWarning, "MixedRatingBrush", "DataChangeNotifBrush"),
                Danger = ResolveBrushOnce(FallbackDanger, "NegativeRatingBrush", "WarningBrush"),
                Surface = light ? LightSurfaceBg : DarkSurfaceBg,
                Row = light ? LightRowBg : DarkRowBg,
                Border = light ? LightBorder : DarkBorder,
                Divider = light ? LightDivider : DarkDivider,
                DangerBorder = DangerBorderBrush,
                PillNeutralBg = light ? LightPillNeutral : DarkPillNeutral,
                PillAccentBg = Freeze(Color.FromArgb(light ? (byte)0x20 : (byte)0x24, accentColor.R, accentColor.G, accentColor.B)),
                PillSuccessBg = light ? LightPillSuccess : DarkPillSuccess,
                PillWarningBg = light ? LightPillWarning : DarkPillWarning,
                PillDangerBg = light ? LightPillDanger : DarkPillDanger
            };

            _cachedPalette = p;
            _paletteCachedUtc = now;
            return p;
        }

        public static bool IsLightTheme()
        {
            return GetPalette().IsLight;
        }

        public static void BindTextPrimary(FrameworkElement element)
        {
            if (element == null) return;
            DependencyProperty prop = (element is Control) ? Control.ForegroundProperty : TextElement.ForegroundProperty;
            element.SetValue(prop, GetPalette().TextPrimary);
        }

        public static void BindTextMuted(FrameworkElement element)
        {
            if (element == null) return;
            DependencyProperty prop = (element is Control) ? Control.ForegroundProperty : TextElement.ForegroundProperty;
            element.SetValue(prop, GetPalette().TextMuted);
        }

        public static void BindAccentForeground(FrameworkElement element)
        {
            if (element == null) return;
            DependencyProperty prop = (element is Control) ? Control.ForegroundProperty : TextElement.ForegroundProperty;
            element.SetValue(prop, GetPalette().Accent);
        }

        public static void BindToneForeground(FrameworkElement element, ToolkitPillTone tone)
        {
            if (element == null) return;
            DependencyProperty prop = (element is Control) ? Control.ForegroundProperty : TextElement.ForegroundProperty;
            element.SetValue(prop, GetPalette().GetToneFg(tone));
        }

        public static void BindAccentBorder(Control ctrl)
        {
            if (ctrl == null) return;
            ctrl.BorderBrush = GetPalette().Accent;
        }

        public static Brush GetSurfaceBrush() { return GetPalette().Surface; }
        public static Brush GetRowBrush() { return GetPalette().Row; }
        public static Brush GetSubtleBorderBrush() { return GetPalette().Border; }
        public static Brush GetDividerBrush() { return GetPalette().Divider; }
        public static Brush GetPillBackground(ToolkitPillTone tone) { return GetPalette().GetPillBg(tone); }

        public static void ApplyNativeWindowStyle(Window window)
        {
            if (window == null) return;
            ToolkitThemePalette p = GetPalette();
            window.Background = p.WindowBg;
            window.Foreground = p.TextPrimary;
        }

        /// <summary>
        /// Creates a high-performance virtualized ItemsControl with smooth pixel scrolling
        /// and container recycling so lists with hundreds of cards/rows open and scroll at 60/120fps.
        /// </summary>
        public static ItemsControl CreateVirtualizedList(DataTemplate itemTemplate)
        {
            if (_virtualizedItemsControlTemplate == null)
            {
                const string tplXaml =
                    "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ItemsControl'>" +
                    "  <ScrollViewer Focusable='False' CanContentScroll='True' VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled' Padding='{TemplateBinding Padding}'>" +
                    "    <ItemsPresenter SnapsToDevicePixels='{TemplateBinding SnapsToDevicePixels}' />" +
                    "  </ScrollViewer>" +
                    "</ControlTemplate>";
                _virtualizedItemsControlTemplate = (ControlTemplate)XamlReader.Parse(tplXaml);
            }

            if (_virtualizedStackPanelTemplate == null)
            {
                const string panelXaml =
                    "<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
                    "  <VirtualizingStackPanel IsItemsHost='True' />" +
                    "</ItemsPanelTemplate>";
                _virtualizedStackPanelTemplate = (ItemsPanelTemplate)XamlReader.Parse(panelXaml);
            }

            var ic = new ItemsControl
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Focusable = false,
                SnapsToDevicePixels = true,
                Template = _virtualizedItemsControlTemplate,
                ItemsPanel = _virtualizedStackPanelTemplate,
                ItemTemplate = itemTemplate
            };

            VirtualizingPanel.SetIsVirtualizing(ic, true);
            VirtualizingPanel.SetVirtualizationMode(ic, VirtualizationMode.Recycling);
            VirtualizingPanel.SetScrollUnit(ic, ScrollUnit.Pixel);
            VirtualizingPanel.SetCacheLengthUnit(ic, VirtualizationCacheLengthUnit.Item);
            VirtualizingPanel.SetCacheLength(ic, new VirtualizationCacheLength(6, 6));
            ScrollViewer.SetCanContentScroll(ic, true);
            ScrollViewer.SetIsDeferredScrollingEnabled(ic, false);

            return ic;
        }

        public static TextBlock CreateTitle(string text, double fontSize)
        {
            return new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = fontSize,
                FontWeight = FontWeights.SemiBold,
                Foreground = GetPalette().TextPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
        }

        public static TextBlock CreateLabel(string text, bool muted)
        {
            ToolkitThemePalette p = GetPalette();
            return new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = 12.5,
                Foreground = muted ? p.TextMuted : p.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        public static TextBlock CreateMutedHint(string text)
        {
            return new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = 12,
                Foreground = GetPalette().TextMuted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 4)
            };
        }

        public static UIElement CreateSectionHeading(string title, string subtitle)
        {
            ToolkitThemePalette p = GetPalette();
            var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            row.Children.Add(new Border
            {
                Width = 3,
                Height = 14,
                CornerRadius = new CornerRadius(1.5),
                Background = p.Accent,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            });

            row.Children.Add(new TextBlock
            {
                Text = title ?? string.Empty,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = p.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            });
            stack.Children.Add(row);

            if (!string.IsNullOrWhiteSpace(subtitle))
            {
                stack.Children.Add(new TextBlock
                {
                    Text = subtitle,
                    FontSize = 11.5,
                    Foreground = p.TextMuted,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(11, 2, 0, 0)
                });
            }

            return stack;
        }

        public static Border CreateCard(UIElement child, Thickness padding, Thickness margin)
        {
            ToolkitThemePalette p = GetPalette();
            return new Border
            {
                Background = p.Surface,
                BorderBrush = p.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = padding,
                Margin = margin,
                Child = child
            };
        }

        public static Border CreateCard(UIElement child)
        {
            return CreateCard(child, new Thickness(12, 10, 12, 10), new Thickness(0, 0, 0, 10));
        }

        public static Border CreateRow(UIElement child)
        {
            ToolkitThemePalette p = GetPalette();
            return new Border
            {
                Background = p.Row,
                BorderBrush = p.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 4),
                Child = child
            };
        }

        public static Border CreateDivider(Thickness margin)
        {
            return new Border
            {
                Height = 1,
                Background = GetPalette().Divider,
                Margin = margin,
                SnapsToDevicePixels = true
            };
        }

        public static Border CreateBadge(string text, ToolkitPillTone tone, FontWeight weight, Thickness margin)
        {
            ToolkitThemePalette p = GetPalette();
            return new Border
            {
                Background = p.GetPillBg(tone),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = margin,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = text ?? string.Empty,
                    FontSize = 11,
                    FontWeight = weight,
                    Foreground = p.GetToneFg(tone),
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }

        public static Border CreateBadge(string text, ToolkitPillTone tone)
        {
            return CreateBadge(text, tone, FontWeights.Normal, new Thickness(0));
        }

        public static Border CreateStatusPill(out TextBlock textBlock)
        {
            ToolkitThemePalette p = GetPalette();
            textBlock = new TextBlock
            {
                FontSize = 11.5,
                Foreground = p.TextMuted,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };

            return new Border
            {
                Background = p.PillNeutralBg,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(9, 4, 9, 4),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = textBlock
            };
        }

        public static void UpdateStatusPill(Border pill, TextBlock textBlock, string text, ToolkitPillTone tone)
        {
            ToolkitThemePalette p = GetPalette();
            if (pill != null) pill.Background = p.GetPillBg(tone);
            if (textBlock != null)
            {
                textBlock.Text = text ?? string.Empty;
                textBlock.Foreground = p.GetToneFg(tone);
            }
        }

        public static Button CreateButton(string text, ToolkitButtonTone tone, bool compact)
        {
            ToolkitThemePalette p = GetPalette();
            var btn = new Button
            {
                Content = text ?? string.Empty,
                Padding = compact ? new Thickness(8, 3, 8, 3) : new Thickness(11, 4, 11, 4),
                FontSize = compact ? 11.5 : 12,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (tone == ToolkitButtonTone.Primary)
            {
                btn.FontWeight = FontWeights.SemiBold;
                btn.BorderThickness = new Thickness(1);
                btn.BorderBrush = p.Accent;
            }
            else if (tone == ToolkitButtonTone.Danger)
            {
                btn.BorderThickness = new Thickness(1);
                btn.BorderBrush = p.DangerBorder;
                btn.Foreground = p.Danger;
            }

            return btn;
        }

        public static Button CreateButton(string text)
        {
            return CreateButton(text, ToolkitButtonTone.Default, false);
        }

        public static CheckBox CreateCheckBox(string text, string toolTip, bool isBold)
        {
            var cb = new CheckBox
            {
                Content = new TextBlock
                {
                    Text = text ?? string.Empty,
                    FontSize = 12.5,
                    FontWeight = isBold ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = GetPalette().TextPrimary,
                    TextWrapping = TextWrapping.Wrap
                },
                Margin = new Thickness(0, 2, 0, 4),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            if (!string.IsNullOrWhiteSpace(toolTip)) cb.ToolTip = toolTip;
            return cb;
        }

        public static CheckBox CreateCheckBox(string text, string toolTip)
        {
            return CreateCheckBox(text, toolTip, false);
        }

        public static TabControl CreateTabControl()
        {
            return new TabControl
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0)
            };
        }

        public static Grid CreateSearchInput(string placeholderText, double width, out TextBox textBox)
        {
            var grid = new Grid { Width = width, VerticalAlignment = VerticalAlignment.Center };

            var tb = new TextBox
            {
                Padding = new Thickness(7, 4, 7, 4),
                FontSize = 12.5,
                VerticalContentAlignment = VerticalAlignment.Center
            };

            var placeholder = new TextBlock
            {
                Text = placeholderText ?? string.Empty,
                FontSize = 12,
                Foreground = GetPalette().TextMuted,
                Margin = new Thickness(10, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Opacity = 0.65
            };

            tb.TextChanged += delegate
            {
                placeholder.Visibility = string.IsNullOrEmpty(tb.Text) ? Visibility.Visible : Visibility.Collapsed;
            };

            grid.Children.Add(tb);
            grid.Children.Add(placeholder);
            textBox = tb;
            return grid;
        }

        public static Border CreateEmptyState(string text)
        {
            ToolkitThemePalette p = GetPalette();
            return new Border
            {
                Background = p.Row,
                BorderBrush = p.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(20, 26, 20, 26),
                Margin = new Thickness(0, 4, 0, 0),
                Child = new TextBlock
                {
                    Text = text ?? string.Empty,
                    FontSize = 12.5,
                    Foreground = p.TextMuted,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                }
            };
        }
    }
}
