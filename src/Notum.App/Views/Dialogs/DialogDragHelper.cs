using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Notum.App.Views.Dialogs;

internal static class DialogDragHelper
{
    public static void TryDragMove(Window window, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed)
        {
            return;
        }

        if (IsInteractiveOrigin(e.OriginalSource as DependencyObject))
        {
            return;
        }

        try
        {
            window.DragMove();
        }
        catch (InvalidOperationException)
        {
            // Ignored when mouse button is released before DragMove engages
        }
    }

    internal static bool IsInteractiveOrigin(DependencyObject? origin)
    {
        var current = origin;
        while (current is not null)
        {
            if (current is ButtonBase
                or TextBoxBase
                or PasswordBox
                or Selector
                or Slider
                or ScrollBar
                or TabItem
                or Thumb
                or ListBoxItem)
            {
                return true;
            }

            current = current is Visual or Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }
}
