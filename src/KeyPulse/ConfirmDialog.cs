using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace KeyPulse
{
    /// <summary>
    /// The one "Are you sure?" window. For something that deletes or resets, Cancel has the focus and is the
    /// default button, so a stray Enter never confirms it; the red button has to be chosen on purpose.
    /// </summary>
    internal static class ConfirmDialog
    {
        public static async Task<bool> ShowAsync(Window? owner, string title, string message, string confirmText, bool isDanger = true)
        {
            bool confirmed = false;
            var cancel = new Button { Content = "Cancel", Classes = { "Secondary" }, MinWidth = 90, IsCancel = true, IsDefault = isDanger };
            var ok = new Button { Content = confirmText, Classes = { isDanger ? "Danger" : "Primary" }, MinWidth = 120, IsDefault = !isDanger };
            var dlg = new Window
            {
                Title = title,
                Width = 460,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                Icon = owner?.Icon,
                Background = ThemeBrushes.Get("AppSurfaceBrush"),
                Content = new StackPanel
                {
                    Margin = new Thickness(20),
                    Spacing = 14,
                    Children =
                    {
                        new TextBlock { Text = title, Classes = { "SectionTitle" }, TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13 },
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            HorizontalAlignment = HorizontalAlignment.Right,
                            Spacing = 10,
                            Children = { cancel, ok }
                        }
                    }
                }
            };
            cancel.Click += (_, _) => dlg.Close();
            ok.Click += (_, _) => { confirmed = true; dlg.Close(); };
            dlg.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                dlg.Close();
            };
            dlg.Opened += (_, _) => (isDanger ? cancel : ok).Focus();
            await ShowAsync(dlg, owner);
            return confirmed;
        }

        /// <summary>
        /// Shows <paramref name="dlg"/> over <paramref name="owner"/>, or on its own when there is no visible owner:
        /// then it is centred, in the taskbar and brought to the front, so it can never get lost behind other windows.
        /// </summary>
        public static async Task ShowAsync(Window dlg, Window? owner)
        {
            if (owner != null && owner.IsVisible)
            {
                dlg.ShowInTaskbar = false;
                dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                await dlg.ShowDialog(owner);
                return;
            }

            var closed = new TaskCompletionSource();
            dlg.Closed += (_, _) => closed.TrySetResult();
            dlg.ShowInTaskbar = true;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dlg.Show();
            dlg.Activate();
            await closed.Task;
        }
    }
}
