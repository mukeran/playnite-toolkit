using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public class MultilingualSubtitleControl : PluginUserControl
    {
        private static readonly SolidColorBrush SubtitleBrush = CreateFrozenBrush(0xB8, 0xD6, 0xE4, 0xF0);

        private readonly PlayniteToolkitPlugin _plugin;
        private readonly TextBlock _textBlock;
        private bool _isSubscribed;

        private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }

        public MultilingualSubtitleControl(PlayniteToolkitPlugin plugin)
        {
            _plugin = plugin;

            _textBlock = new TextBlock();
            _textBlock.Foreground = SubtitleBrush;
            _textBlock.FontSize = 14;
            _textBlock.FontWeight = FontWeights.Normal;
            _textBlock.TextTrimming = TextTrimming.CharacterEllipsis;
            _textBlock.TextWrapping = TextWrapping.NoWrap;
            _textBlock.VerticalAlignment = VerticalAlignment.Center;

            Content = _textBlock;
            Visibility = Visibility.Collapsed;

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!_isSubscribed && _plugin != null)
            {
                _plugin.NamesUpdated += OnNamesUpdated;
                _isSubscribed = true;
            }
            RefreshDisplay(GameContext);
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (_isSubscribed && _plugin != null)
            {
                _plugin.NamesUpdated -= OnNamesUpdated;
                _isSubscribed = false;
            }
        }

        private void OnNamesUpdated(object sender, EventArgs e)
        {
            if (Dispatcher == null || Dispatcher.CheckAccess())
            {
                RefreshDisplay(GameContext);
            }
            else
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    RefreshDisplay(GameContext);
                }));
            }
        }

        public override void GameContextChanged(Game oldContext, Game newContext)
        {
            base.GameContextChanged(oldContext, newContext);
            RefreshDisplay(newContext);
        }

        internal void RefreshDisplay(Game game)
        {
            bool displayEnabled = _plugin == null || _plugin.Settings == null || _plugin.Settings.EnableMultilingualDisplay;
            if (!displayEnabled || game == null || _plugin == null || _plugin.Store == null)
            {
                _textBlock.Text = string.Empty;
                _textBlock.ToolTip = null;
                Visibility = Visibility.Collapsed;
                return;
            }

            string primaryName;
            string subtitleName;
            string tooltip;
            _plugin.Store.ResolveDisplay(game, out primaryName, out subtitleName, out tooltip);

            if (string.IsNullOrEmpty(subtitleName))
            {
                if (!string.IsNullOrEmpty(_textBlock.Text))
                {
                    _textBlock.Text = string.Empty;
                }
                if (_textBlock.ToolTip != null)
                {
                    _textBlock.ToolTip = null;
                }
                Visibility = Visibility.Collapsed;
                return;
            }

            if (!string.Equals(_textBlock.Text, subtitleName, StringComparison.Ordinal))
            {
                _textBlock.Text = subtitleName;
            }
            string currentTooltip = _textBlock.ToolTip as string;
            if (!string.Equals(currentTooltip, tooltip, StringComparison.Ordinal))
            {
                _textBlock.ToolTip = tooltip;
            }
            Visibility = Visibility.Visible;
        }
    }
}
