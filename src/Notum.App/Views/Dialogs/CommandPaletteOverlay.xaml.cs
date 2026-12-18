using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Notum.App.Models;
using Notum.App.ViewModels;

namespace Notum.App.Views.Dialogs;

public static class HighlightTextBehavior
{
    public static readonly DependencyProperty SourceTextProperty = DependencyProperty.RegisterAttached(
        "SourceText", typeof(string), typeof(HighlightTextBehavior),
        new PropertyMetadata(string.Empty, OnHighlightPropertyChanged));

    public static readonly DependencyProperty QueryProperty = DependencyProperty.RegisterAttached(
        "Query", typeof(string), typeof(HighlightTextBehavior),
        new PropertyMetadata(string.Empty, OnHighlightPropertyChanged));

    public static string GetSourceText(DependencyObject obj) => (string)obj.GetValue(SourceTextProperty);
    public static void SetSourceText(DependencyObject obj, string value) => obj.SetValue(SourceTextProperty, value);

    public static string GetQuery(DependencyObject obj) => (string)obj.GetValue(QueryProperty);
    public static void SetQuery(DependencyObject obj, string value) => obj.SetValue(QueryProperty, value);

    private static void OnHighlightPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;

        var source = GetSourceText(tb) ?? string.Empty;
        var query = (GetQuery(tb) ?? string.Empty).Trim();
        tb.Inlines.Clear();

        if (string.IsNullOrEmpty(source)) return;
        if (string.IsNullOrEmpty(query))
        {
            tb.Inlines.Add(new Run(source));
            return;
        }

        int pos = 0;
        while (pos < source.Length)
        {
            int idx = source.IndexOf(query, pos, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                tb.Inlines.Add(new Run(source[pos..]));
                break;
            }

            if (idx > pos)
            {
                tb.Inlines.Add(new Run(source[pos..idx]));
            }

            var matchRun = new Run(source.Substring(idx, query.Length))
            {
                FontWeight = FontWeights.Bold
            };
            matchRun.SetResourceReference(TextElement.BackgroundProperty, "AccentBlueBgBrush");
            matchRun.SetResourceReference(TextElement.ForegroundProperty, "AccentBlueLightBrush");
            tb.Inlines.Add(matchRun);
            pos = idx + query.Length;
        }
    }
}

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
                if (vm.IsCommandMode && vm.SelectedAction is not null)
                {
                    CommandsList.ScrollIntoView(vm.SelectedAction);
                }
                else if (vm.SelectedResult is not null)
                {
                    ResultsList.ScrollIntoView(vm.SelectedResult);
                }
                e.Handled = true;
                break;
            case Key.Up:
                vm.MoveUpCommand.Execute(null);
                if (vm.IsCommandMode && vm.SelectedAction is not null)
                {
                    CommandsList.ScrollIntoView(vm.SelectedAction);
                }
                else if (vm.SelectedResult is not null)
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

    private void ActionItem_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is CommandPaletteViewModel vm && sender is ListBoxItem item && item.DataContext is PaletteActionItem action)
        {
            vm.ExecuteActionCommand.Execute(action);
            e.Handled = true;
        }
    }
}
