using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public sealed class CopyDiffBadgeControl : PluginUserControl
    {
        private static readonly SolidColorBrush NormalBg = Freeze(new SolidColorBrush(Color.FromArgb(46, 56, 189, 248))); // translucent sky blue
        private static readonly SolidColorBrush NormalBorder = Freeze(new SolidColorBrush(Color.FromArgb(128, 125, 211, 252)));
        private static readonly SolidColorBrush NormalText = Freeze(new SolidColorBrush(Color.FromRgb(186, 230, 253)));

        private static readonly SolidColorBrush DemoBg = Freeze(new SolidColorBrush(Color.FromArgb(56, 245, 158, 11))); // amber highlight for hidden [DEMO] SKU
        private static readonly SolidColorBrush DemoBorder = Freeze(new SolidColorBrush(Color.FromArgb(160, 251, 191, 36)));
        private static readonly SolidColorBrush DemoText = Freeze(new SolidColorBrush(Color.FromRgb(253, 230, 138)));

        private readonly CopyDiffService _service;
        private readonly Func<bool> _isEnabledFunc;
        private readonly Border _pill;
        private readonly TextBlock _text;
        private bool _subscribed;

        private static SolidColorBrush Freeze(SolidColorBrush b)
        {
            b.Freeze();
            return b;
        }

        public CopyDiffBadgeControl(CopyDiffService service, Func<bool> isEnabledFunc)
        {
            _service = service;
            _isEnabledFunc = isEnabledFunc;

            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Center;
            Visibility = Visibility.Collapsed;

            _text = new TextBlock
            {
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = NormalText,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            _pill = new Border
            {
                Background = NormalBg,
                BorderBrush = NormalBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 2, 7, 2),
                SnapsToDevicePixels = true,
                Child = _text
            };

            Content = _pill;
            Loaded += OnControlLoaded;
            Unloaded += OnControlUnloaded;
        }

        private void OnControlLoaded(object sender, RoutedEventArgs e)
        {
            if (_service != null && !_subscribed)
            {
                _service.MetadataUpdated += OnMetadataUpdated;
                _subscribed = true;
            }
            UpdateVisual(GameContext);
        }

        private void OnControlUnloaded(object sender, RoutedEventArgs e)
        {
            if (_service != null && _subscribed)
            {
                _service.MetadataUpdated -= OnMetadataUpdated;
                _subscribed = false;
            }
        }

        private void OnMetadataUpdated(object sender, EventArgs e)
        {
            if (Dispatcher != null && !Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(delegate { UpdateVisual(GameContext); }));
            }
            else
            {
                UpdateVisual(GameContext);
            }
        }

        public override void GameContextChanged(Game oldContext, Game newContext)
        {
            base.GameContextChanged(oldContext, newContext);
            UpdateVisual(newContext);
        }

        internal void UpdateVisual(Game game)
        {
            if ((_isEnabledFunc != null && !_isEnabledFunc()) || game == null || _service == null)
            {
                Visibility = Visibility.Collapsed;
                _text.Text = string.Empty;
                _pill.ToolTip = null;
                return;
            }

            CopyDiffSummary summary = _service.EvaluateForGame(game);
            if (summary == null || !summary.HasSamePlatformDuplicates || string.IsNullOrEmpty(summary.InlineText))
            {
                Visibility = Visibility.Collapsed;
                _text.Text = string.Empty;
                _pill.ToolTip = null;
                return;
            }

            _text.Text = summary.InlineText;
            _pill.ToolTip = summary.TooltipText;
            if (summary.IsDemoWarning)
            {
                _pill.Background = DemoBg;
                _pill.BorderBrush = DemoBorder;
                _text.Foreground = DemoText;
            }
            else
            {
                _pill.Background = NormalBg;
                _pill.BorderBrush = NormalBorder;
                _text.Foreground = NormalText;
            }
            Visibility = Visibility.Visible;
        }
    }
}
