using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Notum.App.Models;
using Notum.App.ViewModels;

namespace Notum.App.Views.Dialogs;

public partial class CommandPaletteOverlay : UserControl
{
    public CommandPaletteOverlay()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    SearchInputBox.Focus();
                    Keyboard.Focus(SearchInputBox);
                    SearchInputBox.SelectAll();
                });
            }
        };
    }

    private void Backdrop_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is CommandPaletteViewModel vm)
        {
            vm.CloseCommand.Execute(null);
        }
    }

    private void Card_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void Root_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not CommandPaletteViewModel vm) return;

        switch (e.Key)
        {
            case Key.Down:
                vm.MoveDownCommand.Execute(null);
                if (vm.SelectedResult is not null)
                {
                    ResultsList.ScrollIntoView(vm.SelectedResult);
                }
                e.Handled = true;
                break;
            case Key.Up:
                vm.MoveUpCommand.Execute(null);
                if (vm.SelectedResult is not null)
                {
                    ResultsList.ScrollIntoView(vm.SelectedResult);
                }
                e.Handled = true;
                break;
            case Key.Enter:
                vm.ConfirmSelectionCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Escape:
                vm.CloseCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private void ResultItem_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is CommandPaletteViewModel vm && sender is ListBoxItem item && item.DataContext is Note note)
        {
            vm.ConfirmSelectionCommand.Execute(note);
            e.Handled = true;
        }
    }
}
