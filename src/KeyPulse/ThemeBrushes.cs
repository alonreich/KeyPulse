using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;

namespace KeyPulse
{
    /// <summary>
    /// UX audit #2: theme brushes for UI built in code. Windows built in C# used to copy a theme brush
    /// once, so switching Light / Dark (in Settings or in Windows) left old backgrounds under new text,
    /// e.g. dark text on a dark card. Every key now maps to ONE shared brush whose colour is updated
    /// when the theme changes, so every control that holds it repaints without being rebuilt.
    /// </summary>
    internal static class ThemeBrushes
    {
        private static readonly Dictionary<string, SolidColorBrush> Live = new(StringComparer.Ordinal);
        private static bool _subscribed;

        /// <summary>
        /// The live brush for <paramref name="resourceKey"/> in the current theme, or null when the key
        /// is unknown. Off the UI thread it returns the plain resource (brushes are UI-thread objects).
        /// </summary>
        public static IBrush? Get(string resourceKey)
        {
            var app = Application.Current;
            if (app == null) return null;
            if (!app.TryGetResource(resourceKey, app.ActualThemeVariant, out var res) || res is not IBrush brush) return null;
            if (brush is not ISolidColorBrush solid || !Dispatcher.UIThread.CheckAccess()) return brush;

            if (!_subscribed)
            {
                _subscribed = true;
                app.ActualThemeVariantChanged += (_, _) => Refresh();
            }

            if (!Live.TryGetValue(resourceKey, out var live))
            {
                live = new SolidColorBrush(solid.Color, solid.Opacity);
                Live[resourceKey] = live;
            }
            return live;
        }

        /// <summary>The theme's own expander colours are plain black / grey; give it the app's panel colours.</summary>
        public static T StyleExpander<T>(T expander) where T : Avalonia.Controls.Expander
        {
            foreach (var key in new[] { "ExpanderHeaderBackground", "ExpanderHeaderBackgroundPointerOver", "ExpanderHeaderBackgroundPressed", "ExpanderContentBackground" })
                if (Get("AppPanelRaisedBrush") is { } back) expander.Resources[key] = back;
            foreach (var key in new[] { "ExpanderHeaderBorderBrush", "ExpanderHeaderBorderBrushPointerOver", "ExpanderHeaderBorderBrushPressed", "ExpanderContentBorderBrush" })
                if (Get("AppBorderBrush") is { } border) expander.Resources[key] = border;
            return expander;
        }

        /// <summary>Re-reads every live brush from the active theme. Called on every theme change.</summary>
        public static void Refresh()
        {
            var app = Application.Current;
            if (app == null) return;
            foreach (var pair in Live)
            {
                if (app.TryGetResource(pair.Key, app.ActualThemeVariant, out var res) && res is ISolidColorBrush solid)
                {
                    pair.Value.Color = solid.Color;
                    pair.Value.Opacity = solid.Opacity;
                }
            }
        }
    }
}
