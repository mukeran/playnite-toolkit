using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace PlayniteToolkit
{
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
    /// Shared WPF styling helpers that dynamically bind to Playnite's active theme
    /// (Default, Harmony, third-party Dark/Light themes) while keeping native Playnite
    /// control templates intact and degrading gracefully outside Playnite (e.g. unit tests).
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

        private static SolidColorBrush Freeze(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public static bool TryFindResourceKey(out object foundKey, params string[] candidateKeys)
        {
            foundKey = null;
            if (Application.Current == null || candidateKeys == null)
            {
                return false;
            }
            for (int i = 0; i < candidateKeys.Length; i++)
            {
                string key = candidateKeys[i];
                if (string.IsNullOrEmpty(key)) continue;
                try
                {
                    object val = Application.Current.TryFindResource(key);
                    if (val != null)
                    {
                        foundKey = key;
                        return true;
                    }
                }
                catch
                {
                }
            }
            return false;
        }

        public static bool IsLightTheme()
        {
            if (Application.Current == null) return false;
            try
            {
                var textBrush = Application.Current.TryFindResource("TextBrush") as SolidColorBrush;
                if (textBrush != null)
                {
                    Color c = textBrush.Color;
                    double luma = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
                    return luma < 128.0;
                }
            }
            catch
            {
            }
            return false;
        }

        public static void BindBrush(FrameworkElement element, DependencyProperty property, Brush fallback, params string[] resourceKeys)
        {
            if (element == null || property == null) return;
            object key;
            if (TryFindResourceKey(out key, resourceKeys))
            {
                element.SetResourceReference(property, key);
            }
            else if (fallback != null)
            {
                element.SetValue(property, fallback);
            }
        }

        public static void BindTextPrimary(FrameworkElement element)
        {
            DependencyProperty prop = (element is Control) ? Control.ForegroundProperty : TextElement.ForegroundProperty;
            BindBrush(element, prop, FallbackTextPrimary, "TextBrush");
        }

        public static void BindTextMuted(FrameworkElement element)
        {
            DependencyProperty prop = (element is Control) ? Control.ForegroundProperty : TextElement.ForegroundProperty;
            BindBrush(element, prop, FallbackTextMuted, "TextBrushDarker");
        }

        public static void BindAccentForeground(FrameworkElement element)
        {
            DependencyProperty prop = (element is Control) ? Control.ForegroundProperty : TextElement.ForegroundProperty;
            BindBrush(element, prop, FallbackAccent, "GlyphBrush");
        }

        public static void BindToneForeground(FrameworkElement element, ToolkitPillTone tone)
        {
            DependencyProperty prop = (element is Control) ? Control.ForegroundProperty : TextElement.ForegroundProperty;
            switch (tone)
            {
                case ToolkitPillTone.Accent:
                    BindBrush(element, prop, FallbackAccent, "GlyphBrush");
                    break;
                case ToolkitPillTone.Success:
                    BindBrush(element, prop, FallbackSuccess, "PositiveRatingBrush");
                    break;
                case ToolkitPillTone.Warning:
                    BindBrush(element, prop, FallbackWarning, "MixedRatingBrush", "DataChangeNotifBrush");
                    break;
                case ToolkitPillTone.Danger:
                    BindBrush(element, prop, FallbackDanger, "NegativeRatingBrush", "WarningBrush");
                    break;
                default:
                    BindBrush(element, prop, FallbackTextMuted, "TextBrushDarker", "TextBrush");
                    break;
            }
        }

        public static Brush GetSurfaceBrush()
        {
            return IsLightTheme() ? LightSurfaceBg : DarkSurfaceBg;
        }

        public static Brush GetRowBrush()
        {
            return IsLightTheme() ? LightRowBg : DarkRowBg;
        }

        public static Brush GetSubtleBorderBrush()
        {
            return IsLightTheme() ? LightBorder : DarkBorder;
        }

        public static Brush GetDividerBrush()
        {
            return IsLightTheme() ? LightDivider : DarkDivider;
        }

        public static Brush GetPillBackground(ToolkitPillTone tone)
        {
            bool light = IsLightTheme();
            switch (tone)
            {
                case ToolkitPillTone.Accent:
                    return GetAccentTintBrush(light ? (byte)0x20 : (byte)0x24);
                case ToolkitPillTone.Success:
                    return light ? LightPillSuccess : DarkPillSuccess;
                case ToolkitPillTone.Warning:
                    return light ? LightPillWarning : DarkPillWarning;
                case ToolkitPillTone.Danger:
                    return light ? LightPillDanger : DarkPillDanger;
                default:
                    return light ? LightPillNeutral : DarkPillNeutral;
            }
        }

        private static Brush GetAccentTintBrush(byte alpha)
        {
            Color baseColor = FallbackAccent.Color;
            if (Application.Current != null)
            {
                try
                {
                    var glyph = Application.Current.TryFindResource("GlyphBrush") as SolidColorBrush;
                    if (glyph != null)
                    {
                        baseColor = glyph.Color;
                    }
                }
                catch
                {
                }
            }
            return Freeze(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));
        }

        public static void ApplyNativeWindowStyle(Window window)
        {
            if (window == null) return;
            BindBrush(window, Control.BackgroundProperty, FallbackWindowBg, "WindowBackgroundBrush", "WindowBackgourndBrush", "PopupBackgroundBrush");
            BindTextPrimary(window);
        }

        public static TextBlock CreateTitle(string text, double fontSize)
        {
            var tb = new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = fontSize,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            BindTextPrimary(tb);
            return tb;
        }

        public static TextBlock CreateLabel(string text, bool muted)
        {
            var tb = new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (muted) BindTextMuted(tb);
            else BindTextPrimary(tb);
            return tb;
        }

        public static TextBlock CreateMutedHint(string text)
        {
            var tb = new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 4)
            };
            BindTextMuted(tb);
            return tb;
        }

        public static UIElement CreateSectionHeading(string title, string subtitle)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var accentBar = new Border
            {
                Width = 3,
                Height = 14,
                CornerRadius = new CornerRadius(1.5),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            BindBrush(accentBar, Border.BackgroundProperty, FallbackAccent, "GlyphBrush");
            row.Children.Add(accentBar);

            var tb = new TextBlock
            {
                Text = title ?? string.Empty,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindTextPrimary(tb);
            row.Children.Add(tb);
            stack.Children.Add(row);

            if (!string.IsNullOrWhiteSpace(subtitle))
            {
                var sub = new TextBlock
                {
                    Text = subtitle,
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(11, 2, 0, 0)
                };
                BindTextMuted(sub);
                stack.Children.Add(sub);
            }

            return stack;
        }

        public static Border CreateCard(UIElement child, Thickness padding, Thickness margin)
        {
            return new Border
            {
                Background = GetSurfaceBrush(),
                BorderBrush = GetSubtleBorderBrush(),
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
            return new Border
            {
                Background = GetRowBrush(),
                BorderBrush = GetSubtleBorderBrush(),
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
                Background = GetDividerBrush(),
                Margin = margin,
                SnapsToDevicePixels = true
            };
        }

        public static Border CreateBadge(string text, ToolkitPillTone tone, FontWeight weight, Thickness margin)
        {
            var tb = new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = 11,
                FontWeight = weight,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindToneForeground(tb, tone);

            return new Border
            {
                Background = GetPillBackground(tone),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = margin,
                VerticalAlignment = VerticalAlignment.Center,
                Child = tb
            };
        }

        public static Border CreateBadge(string text, ToolkitPillTone tone)
        {
            return CreateBadge(text, tone, FontWeights.Normal, new Thickness(0));
        }

        public static Border CreateStatusPill(out TextBlock textBlock)
        {
            textBlock = new TextBlock
            {
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindTextMuted(textBlock);

            return new Border
            {
                Background = GetPillBackground(ToolkitPillTone.Neutral),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(9, 4, 9, 4),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = textBlock
            };
        }

        public static void UpdateStatusPill(Border pill, TextBlock textBlock, string text, ToolkitPillTone tone)
        {
            if (pill != null)
            {
                pill.Background = GetPillBackground(tone);
            }
            if (textBlock != null)
            {
                textBlock.Text = text ?? string.Empty;
                BindToneForeground(textBlock, tone);
            }
        }

        /// <summary>
        /// Creates a Playnite-native Button (preserving theme templates, hover states, and corner radii).
        /// </summary>
        public static Button CreateButton(string text, ToolkitButtonTone tone, bool compact)
        {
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
                BindBrush(btn, Control.BorderBrushProperty, FallbackAccent, "GlyphBrush");
            }
            else if (tone == ToolkitButtonTone.Danger)
            {
                btn.BorderThickness = new Thickness(1);
                btn.BorderBrush = DangerBorderBrush;
                BindBrush(btn, Control.ForegroundProperty, FallbackDanger, "NegativeRatingBrush", "WarningBrush");
            }

            return btn;
        }

        public static Button CreateButton(string text)
        {
            return CreateButton(text, ToolkitButtonTone.Default, false);
        }

        public static CheckBox CreateCheckBox(string text, string toolTip, bool isBold)
        {
            var tb = new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = 12.5,
                FontWeight = isBold ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap
            };
            BindTextPrimary(tb);

            var cb = new CheckBox
            {
                Content = tb,
                Margin = new Thickness(0, 2, 0, 4),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            if (!string.IsNullOrWhiteSpace(toolTip))
            {
                cb.ToolTip = toolTip;
            }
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
                Margin = new Thickness(10, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Opacity = 0.65
            };
            BindTextMuted(placeholder);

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
            var tb = new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = 12.5,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            BindTextMuted(tb);

            return new Border
            {
                Background = GetRowBrush(),
                BorderBrush = GetSubtleBorderBrush(),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(20, 26, 20, 26),
                Margin = new Thickness(0, 4, 0, 0),
                Child = tb
            };
        }
    }
}
