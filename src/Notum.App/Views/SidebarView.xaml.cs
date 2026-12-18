using System.Windows;
using System.Windows.Controls;

namespace Notum.App.Views;

public partial class SidebarView : UserControl
{
    public event EventHandler? RequiredHeightChanged;

    public SidebarView()
    {
        InitializeComponent();
        Loaded += (_, _) => RequiredHeightChanged?.Invoke(this, EventArgs.Empty);
        SidebarNavContent.SizeChanged += (_, _) => RequiredHeightChanged?.Invoke(this, EventArgs.Empty);
        SidebarBottomActions.SizeChanged += (_, _) => RequiredHeightChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Computes the vertical height required for the left sidebar so its inner ScrollViewer never shows a scrollbar.
    /// </summary>
    public double CalculateMinimumNoScrollHeight()
    {
        double rootWidth = ActualWidth > 0 ? ActualWidth : (!double.IsNaN(Width) && Width > 0 ? Width : 264);
        double innerWidth = Math.Max(200, rootWidth - SidebarRootBorder.Padding.Left - SidebarRootBorder.Padding.Right);
        double navWidth = Math.Max(180, innerWidth - 4);

        SidebarTopButton.Measure(new Size(innerWidth, double.PositiveInfinity));
        SidebarNavContent.Measure(new Size(navWidth, double.PositiveInfinity));
        SidebarBottomActions.Measure(new Size(innerWidth, double.PositiveInfinity));

        double topHeight = SidebarTopButton.DesiredSize.Height;
        double navHeight = SidebarNavContent.DesiredSize.Height;
        double bottomHeight = SidebarBottomActions.DesiredSize.Height;

        if (double.IsNaN(topHeight) || double.IsInfinity(topHeight)) topHeight = 46;
        if (double.IsNaN(navHeight) || double.IsInfinity(navHeight)) navHeight = 460;
        if (double.IsNaN(bottomHeight) || double.IsInfinity(bottomHeight)) bottomHeight = 110;

        return SidebarRootBorder.Padding.Top
             + SidebarRootBorder.Padding.Bottom
             + topHeight
             + navHeight
             + bottomHeight
             + 12;
    }

    private void NotebookButton_OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent("NotumNoteId"))
        {
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }
    }

    private void NotebookButton_OnDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent("NotumNoteId")) return;
        if (e.Data.GetData("NotumNoteId") is long noteId
            && sender is Button { CommandParameter: Models.Notebook target }
            && DataContext is ViewModels.SidebarViewModel vm)
        {
            vm.DropNoteOnNotebook(noteId, target);
            e.Handled = true;
        }
    }
}
