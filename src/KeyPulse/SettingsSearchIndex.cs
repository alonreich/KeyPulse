using System;
using System.Collections.Generic;
using System.Linq;

namespace KeyPulse
{
    /// <summary>
    /// The options that live in their own windows (Brightness, Crosshair, Desktop Organizer), so the search box in
    /// Settings finds them too and opens the right window. Add a line here when one of those windows gets an option.
    /// </summary>
    internal static class SettingsSearchIndex
    {
        internal enum Place
        {
            BrightnessScreens, BrightnessPresets, BrightnessShortcuts, BrightnessAdvanced,
            CrosshairShape, CrosshairColour, CrosshairWhere,
            Organizer, OrganizerAutomatic
        }

        internal sealed record Entry(string Title, Place Where, string Keywords);

        internal static readonly Entry[] Entries =
        {
            new("Screen brightness and contrast levels", Place.BrightnessScreens, "slider monitor display level dim bright"),
            new("Contrast follows brightness", Place.BrightnessScreens, "sync ratio separate contrast slider link"),
            new("Keep the gap between screens", Place.BrightnessScreens, "difference all screens together differential lock"),
            new("Screen names and order", Place.BrightnessScreens, "rename nickname monitor identify move drag"),
            new("Brightness presets", Place.BrightnessPresets, "night balanced bright levels save apply profile"),
            new("Use a preset in Next / Previous", Place.BrightnessPresets, "cycle step switch"),
            new("Show a preset in the tray menu", Place.BrightnessPresets, "pin quick notification area"),
            new("Brighter / Darker keys", Place.BrightnessShortcuts, "hotkey shortcut keyboard step up down"),
            new("Next / Previous preset keys", Place.BrightnessShortcuts, "hotkey shortcut keyboard cycle"),
            new("Focus Mode key", Place.BrightnessShortcuts, "hotkey shortcut keyboard dim other screens"),
            new("Screen shortcuts", Place.BrightnessShortcuts, "hotkey shortcut keyboard jump one screen level"),
            new("Brighter / Darker step size", Place.BrightnessAdvanced, "percent amount"),
            new("Focus Mode name and dim level", Place.BrightnessAdvanced, "other screens contrast dark"),
            new("Identify screens", Place.BrightnessAdvanced, "which monitor number letter"),

            new("Crosshair shape", Place.CrosshairShape, "style dot cross circle brackets classic reticle"),
            new("Crosshair size, thickness and gap", Place.CrosshairShape, "bigger smaller line centre dot width"),
            new("Crosshair outline and opacity", Place.CrosshairShape, "black border transparent see through"),
            new("Crosshair colour", Place.CrosshairColour, "color hex custom edge green red white"),
            new("Automatic crosshair colour", Place.CrosshairColour, "color contrast stands out background"),
            new("Show the crosshair only in my games", Place.CrosshairWhere, "fortnite list program exe when"),
            new("Crosshair position", Place.CrosshairWhere, "centre center game window main screen"),
            new("Crosshair not showing in a game", Place.CrosshairWhere, "fullscreen borderless windowed help problem"),

            new("Save or restore desktop icons", Place.Organizer, "layout position undo snapshot"),
            new("Put icons back when screens change", Place.OrganizerAutomatic, "auto restore display change dock unplug"),
            new("Save icon positions every few days", Place.OrganizerAutomatic, "auto backup snapshot periodic"),
            new("Where new desktop icons go", Place.OrganizerAutomatic, "placement centre right side"),
        };

        internal static string Describe(Place place) => place switch
        {
            Place.BrightnessScreens => "Brightness settings > Screens",
            Place.BrightnessPresets => "Brightness settings > Presets",
            Place.BrightnessShortcuts => "Brightness settings > Shortcuts",
            Place.BrightnessAdvanced => "Brightness settings > Advanced",
            Place.CrosshairShape => "Crosshair settings > Shape & size",
            Place.CrosshairColour => "Crosshair settings > Colour",
            Place.CrosshairWhere => "Crosshair settings > When & where",
            Place.OrganizerAutomatic => "Desktop Organizer > Automatic",
            _ => "Desktop Organizer"
        };

        /// <summary>Entries that contain every word of the query (in the title, the place or the keywords).</summary>
        internal static List<Entry> Find(string query)
        {
            var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (words.Length == 0) return new List<Entry>();
            return Entries.Where(e =>
            {
                string text = e.Title + " " + Describe(e.Where) + " " + e.Keywords;
                return words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
            }).ToList();
        }

        internal static void Open(Place place, Avalonia.Controls.Window? owner)
        {
            switch (place)
            {
                case Place.BrightnessScreens: ScreenBrightnessWindow.OpenWindow(owner, ScreenBrightnessWindow.Section.Screens); break;
                case Place.BrightnessPresets: ScreenBrightnessWindow.OpenWindow(owner, ScreenBrightnessWindow.Section.Presets); break;
                case Place.BrightnessShortcuts: ScreenBrightnessWindow.OpenWindow(owner, ScreenBrightnessWindow.Section.Shortcuts); break;
                case Place.BrightnessAdvanced: ScreenBrightnessWindow.OpenWindow(owner, ScreenBrightnessWindow.Section.Advanced); break;
                case Place.CrosshairShape: CrosshairSettingsWindow.Open(0); break;
                case Place.CrosshairColour: CrosshairSettingsWindow.Open(1); break;
                case Place.CrosshairWhere: CrosshairSettingsWindow.Open(2); break;
                default: DesktopOrganizerWindow.OpenOrganizer(owner, showAutomatic: place == Place.OrganizerAutomatic); break;
            }
        }
    }
}
