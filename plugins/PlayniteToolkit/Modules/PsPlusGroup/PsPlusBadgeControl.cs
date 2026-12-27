using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public enum PsPlusBadgeMode
    {
        DetailsList = 0,
        GridCover = 1,
        OverviewHeader = 2
    }

    public sealed class PsPlusBadgeControl : PluginUserControl
    {
        private const string FallbackPsPlusPathData =
            "F0 M35.887 9.71a1.464 1.464 0 0 1 1.649 1.242l1.603 11.711 11.794-1.614a1.461 1.461 0 0 1 1.648 1.242l1.405 10.27a1.423 1.423 0 0 1-.285 1.076l-2.832 3.71a1.471 1.471 0 0 1-.97.563l-8.514 1.165 1.157 8.45a1.445 1.445 0 0 1-.286 1.076c-.068.09-.164.152-.252.224l.176-.141.076-.082-2.833 3.71a1.464 1.464 0 0 1-.968.562L28.113 54.29a1.467 1.467 0 0 1-1.085-.282 1.444 1.444 0 0 1-.564-.96l-1.603-11.71-11.794 1.613a1.465 1.465 0 0 1-1.083-.28 1.446 1.446 0 0 1-.565-.962l-1.406-10.27c-.054-.397.059-.78.286-1.076l2.832-3.71.09-.107a1.47 1.47 0 0 1 .878-.456l8.515-1.165-1.156-8.45c-.054-.398.059-.78.286-1.077l2.832-3.71a1.463 1.463 0 0 1 .969-.562zm1.909 28.908l-2.73 3.594-3.592-2.728-.932 1.227 3.593 2.728-2.727 3.594 1.227.932 2.729-3.594 3.593 2.728.932-1.227-3.593-2.728 2.728-3.594-1.228-.932zM23.736 27.25l-8.283 1.134 1.134 8.284 8.285-1.133-1.135-8.285zm-1.317 1.736l.715 5.23-5.23.716-.715-5.23 5.23-.716zm28.597-1.25a4.594 4.594 0 1 0-9.104 1.248 4.594 4.594 0 0 0 9.104-1.248zm-4.965-2.4a3.057 3.057 0 0 1 3.438 2.61 3.055 3.055 0 0 1-2.61 3.436 3.056 3.056 0 0 1-3.438-2.609 3.057 3.057 0 0 1 2.61-3.438zm-15.186-12.97l-3.756 9.438 10.142-1.389-6.386-8.049zm.448 3.044l3.05 3.845-4.845.663 1.794-4.508z";

        private static readonly SolidColorBrush OfficialGoldBrush = FreezeBrush(Color.FromRgb(0xFC, 0xC0, 0x00));
        private static readonly SolidColorBrush GridPillBg = FreezeBrush(Color.FromArgb(0xCC, 0x10, 0x14, 0x1C));
        private static readonly SolidColorBrush GridPillBorder = FreezeBrush(Color.FromArgb(0x55, 0xFC, 0xC0, 0x00));
        private static readonly Geometry FallbackGeometry = FreezeGeometry(Geometry.Parse(FallbackPsPlusPathData));

        private readonly PsPlusGroupService _service;
        private readonly Func<bool> _includeGroupFunc;
        private readonly System.Windows.Shapes.Path _iconPath;
        private readonly FrameworkElement _visualRoot;
        private bool _subscribed;

        private static SolidColorBrush FreezeBrush(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static Geometry FreezeGeometry(Geometry g)
        {
            if (g != null && g.CanFreeze) g.Freeze();
            return g;
        }

        public PsPlusBadgeControl(PsPlusGroupService service, PsPlusBadgeMode mode, Func<bool> includeGroupFunc)
        {
            _service = service;
            _includeGroupFunc = includeGroupFunc;
            Visibility = Visibility.Collapsed;

            double iconSize = mode == PsPlusBadgeMode.OverviewHeader ? 20 : (mode == PsPlusBadgeMode.GridCover ? 14 : 15);
            _iconPath = new System.Windows.Shapes.Path
            {
                Width = iconSize,
                Height = iconSize,
                Stretch = Stretch.Uniform,
                Fill = OfficialGoldBrush,
                Data = FallbackGeometry,
                SnapsToDevicePixels = true
            };

            if (mode == PsPlusBadgeMode.GridCover)
            {
                var pill = new Border
                {
                    Background = GridPillBg,
                    BorderBrush = GridPillBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(3),
                    Margin = new Thickness(6, 6, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    IsHitTestVisible = false,
                    SnapsToDevicePixels = true,
                    Child = _iconPath
                };
                _visualRoot = pill;
            }
            else if (mode == PsPlusBadgeMode.OverviewHeader)
            {
                _iconPath.VerticalAlignment = VerticalAlignment.Center;
                _iconPath.Margin = new Thickness(0, 0, 10, 0);
                _visualRoot = _iconPath;
            }
            else
            {
                _iconPath.VerticalAlignment = VerticalAlignment.Center;
                _iconPath.Margin = new Thickness(3, 0, 7, 0);
                _visualRoot = _iconPath;
            }

            Content = _visualRoot;
            Loaded += OnControlLoaded;
            Unloaded += OnControlUnloaded;
        }

        private void OnControlLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                Geometry themeGeom = TryFindResource("PsPlusOfficialGeometry") as Geometry;
                if (themeGeom != null) _iconPath.Data = themeGeom;
                Brush themeBrush = TryFindResource("PsPlusOfficialBrush") as Brush;
                if (themeBrush != null) _iconPath.Fill = themeBrush;
            }
            catch { }

            if (_service != null && !_subscribed)
            {
                _service.CacheUpdated += OnCacheUpdated;
                _subscribed = true;
            }
            UpdateVisual(GameContext);
        }

        private void OnControlUnloaded(object sender, RoutedEventArgs e)
        {
            if (_service != null && _subscribed)
            {
                _service.CacheUpdated -= OnCacheUpdated;
                _subscribed = false;
            }
        }

        private void OnCacheUpdated(object sender, EventArgs e)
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
            if (game == null || _service == null)
            {
                Visibility = Visibility.Collapsed;
                _visualRoot.ToolTip = null;
                return;
            }

            bool includeGroup = _includeGroupFunc == null || _includeGroupFunc();
            PsPlusBadgeInfo info = _service.GetInfoForGame(game, includeGroup);
            if (info == null || !info.HasGroupPsPlus)
            {
                Visibility = Visibility.Collapsed;
                _visualRoot.ToolTip = null;
                return;
            }

            _visualRoot.ToolTip = info.TooltipText;
            Visibility = Visibility.Visible;
        }
    }
}
