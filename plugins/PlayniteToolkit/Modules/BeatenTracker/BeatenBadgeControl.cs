using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public sealed class BeatenBadgeControl : PluginUserControl
    {
        private const string DefaultFlagPathData = "M4,2 L6,2 L6,3.2 L20,8.2 L6,13.2 L6,22 L4,22 Z";

        private readonly AutoBeatenEngine _engine;
        private readonly Func<bool> _isEnabledFunc;
        private readonly Border _pillBorder;
        private readonly Path _iconPath;
        private bool _subscribed;

        public BeatenBadgeControl(AutoBeatenEngine engine)
            : this(engine, null)
        {
        }

        public BeatenBadgeControl(AutoBeatenEngine engine, Func<bool> isEnabledFunc)
        {
            _engine = engine;
            _isEnabledFunc = isEnabledFunc;
            VerticalAlignment = VerticalAlignment.Center;
            HorizontalAlignment = HorizontalAlignment.Left;
            Visibility = Visibility.Collapsed;

            _iconPath = new Path
            {
                Width = 11,
                Height = 11,
                Stretch = Stretch.Uniform,
                Fill = new SolidColorBrush(Color.FromRgb(52, 211, 153)), // #FF34D399
                Margin = new Thickness(0, 0, 3.5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                SnapsToDevicePixels = true
            };

            Geometry geom = TryResolveThemeGeometry() ?? Geometry.Parse(DefaultFlagPathData);
            _iconPath.Data = geom;

            var label = new TextBlock
            {
                Text = Loc.Get("LOCPlayniteToolkit_Beaten_BadgeLabel", "Beaten"),
                Foreground = new SolidColorBrush(Color.FromRgb(167, 243, 208)), // #FFA7F3D0
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            row.Children.Add(_iconPath);
            row.Children.Add(label);

            _pillBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(46, 16, 185, 129)), // #2E10B981
                BorderBrush = new SolidColorBrush(Color.FromArgb(153, 52, 211, 153)), // #9934D399
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                SnapsToDevicePixels = true,
                Child = row
            };

            Content = _pillBorder;

            Loaded += OnControlLoaded;
            Unloaded += OnControlUnloaded;
        }

        private Geometry TryResolveThemeGeometry()
        {
            try
            {
                object res = TryFindResource("AchBeatenFlagGeometry");
                Geometry g = res as Geometry;
                if (g != null)
                {
                    return g;
                }
            }
            catch
            {
                // Fallback to built-in vector geometry.
            }
            return null;
        }

        private void OnControlLoaded(object sender, RoutedEventArgs e)
        {
            Geometry themeGeom = TryResolveThemeGeometry();
            if (themeGeom != null)
            {
                _iconPath.Data = themeGeom;
            }

            if (_engine != null && !_subscribed)
            {
                _engine.HitsUpdated += OnEngineHitsUpdated;
                _subscribed = true;
            }

            UpdateVisual(GameContext);
        }

        private void OnControlUnloaded(object sender, RoutedEventArgs e)
        {
            if (_engine != null && _subscribed)
            {
                _engine.HitsUpdated -= OnEngineHitsUpdated;
                _subscribed = false;
            }
        }

        private void OnEngineHitsUpdated(object sender, EventArgs e)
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
            if (_isEnabledFunc != null && !_isEnabledFunc())
            {
                Visibility = Visibility.Collapsed;
                _pillBorder.ToolTip = null;
                return;
            }

            if (game == null || _engine == null)
            {
                Visibility = Visibility.Collapsed;
                _pillBorder.ToolTip = null;
                return;
            }

            WinConditionHit hit = _engine.GetDirectHitForGame(game.Id);
            if (hit == null)
            {
                Visibility = Visibility.Collapsed;
                _pillBorder.ToolTip = null;
                return;
            }

            Visibility = Visibility.Visible;
            _pillBorder.ToolTip = BuildTooltip(hit);
        }

        private static string BuildTooltip(WinConditionHit hit)
        {
            string title = !string.IsNullOrWhiteSpace(hit.DisplayName) ? hit.DisplayName : (hit.ApiName ?? "WinCondition");
            string header = hit.IsProgressionFallback
                ? Loc.Format("LOCPlayniteToolkit_Beaten_TooltipProgHeader", "All main-story Progression achievements unlocked ({0})", !string.IsNullOrWhiteSpace(hit.TagSource) ? hit.TagSource : "Progression")
                : Loc.Get("LOCPlayniteToolkit_Beaten_TooltipWinHeader", "WinCondition achievement unlocked");
            string text = header + "\n" + title;

            if (!string.IsNullOrWhiteSpace(hit.Description))
            {
                text += "\n" + hit.Description.Trim();
            }

            string meta = string.Empty;
            if (!string.IsNullOrWhiteSpace(hit.ProviderKey))
            {
                string src = hit.ProviderKey + (!string.IsNullOrWhiteSpace(hit.TagSource) ? (" / " + hit.TagSource) : string.Empty);
                meta += Loc.Format("LOCPlayniteToolkit_Beaten_TooltipSource", "Source: {0}", src);
            }

            if (!string.IsNullOrWhiteSpace(hit.UnlockTimeUtc))
            {
                DateTime dt;
                if (DateTime.TryParse(hit.UnlockTimeUtc, out dt))
                {
                    string dateStr = dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                    meta += (meta.Length > 0 ? "  ·  " : string.Empty) + Loc.Format("LOCPlayniteToolkit_Beaten_TooltipUnlocked", "Unlocked: {0}", dateStr);
                }
            }

            if (!string.IsNullOrWhiteSpace(hit.SyncedFromGameName))
            {
                meta += (meta.Length > 0 ? "\n" : string.Empty) + Loc.Format("LOCPlayniteToolkit_Beaten_TooltipSyncedFrom", "Synced from copy: {0}", hit.SyncedFromGameName);
            }

            if (meta.Length > 0)
            {
                text += "\n" + meta;
            }

            return text;
        }
    }
}
