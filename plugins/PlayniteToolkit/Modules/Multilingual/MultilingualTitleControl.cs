using System;
using System.Windows;
using System.Windows.Controls;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public enum TitleDisplayMode
    {
        OverviewTitle = 0,
        ListTitle = 1,
        GridTitle = 2,
        CoverTitle = 3
    }

    public class MultilingualTitleControl : PluginUserControl
    {
        private readonly PlayniteToolkitPlugin _plugin;
        private readonly TextBlock _textBlock;
        private bool _isSubscribed;

        public MultilingualTitleControl(PlayniteToolkitPlugin plugin, TitleDisplayMode mode)
        {
            _plugin = plugin;

            _textBlock = new TextBlock();
            _textBlock.VerticalAlignment = VerticalAlignment.Center;

            switch (mode)
            {
                case TitleDisplayMode.ListTitle:
                    _textBlock.TextTrimming = TextTrimming.CharacterEllipsis;
                    _textBlock.TextWrapping = TextWrapping.NoWrap;
                    HorizontalAlignment = HorizontalAlignment.Stretch;
                    HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    break;

                case TitleDisplayMode.GridTitle:
                    _textBlock.TextTrimming = TextTrimming.CharacterEllipsis;
                    _textBlock.TextWrapping = TextWrapping.NoWrap;
                    _textBlock.TextAlignment = TextAlignment.Center;
                    HorizontalAlignment = HorizontalAlignment.Stretch;
                    HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    break;

                case TitleDisplayMode.CoverTitle:
                    _textBlock.TextTrimming = TextTrimming.CharacterEllipsis;
                    _textBlock.TextWrapping = TextWrapping.Wrap;
                    _textBlock.TextAlignment = TextAlignment.Center;
                    HorizontalAlignment = HorizontalAlignment.Center;
                    HorizontalContentAlignment = HorizontalAlignment.Center;
                    break;

                case TitleDisplayMode.OverviewTitle:
                default:
                    _textBlock.TextTrimming = TextTrimming.None;
                    _textBlock.TextWrapping = TextWrapping.Wrap;
                    break;
            }

            Content = _textBlock;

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
            if (game == null)
            {
                if (!string.IsNullOrEmpty(_textBlock.Text))
                {
                    _textBlock.Text = string.Empty;
                }
                if (_textBlock.ToolTip != null)
                {
                    _textBlock.ToolTip = null;
                }
                return;
            }

            bool displayEnabled = _plugin == null || _plugin.Settings == null || _plugin.Settings.EnableMultilingualDisplay;
            string primaryName;
            string subtitleName;
            string tooltip;

            if (displayEnabled && _plugin != null && _plugin.Store != null)
            {
                _plugin.Store.ResolveDisplay(game, out primaryName, out subtitleName, out tooltip);
            }
            else
            {
                primaryName = NameUtils.TrimOrNull(game.Name) ?? string.Empty;
                tooltip = null;
            }

            if (!string.Equals(_textBlock.Text, primaryName, StringComparison.Ordinal))
            {
                _textBlock.Text = primaryName;
            }

            string currentTooltip = _textBlock.ToolTip as string;
            if (!string.Equals(currentTooltip, tooltip, StringComparison.Ordinal))
            {
                _textBlock.ToolTip = tooltip;
            }
        }
    }
}
