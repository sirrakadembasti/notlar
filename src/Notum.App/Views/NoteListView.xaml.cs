using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Notum.App.ViewModels;

namespace Notum.App.Views;

public partial class NoteListView : UserControl
{
    private NoteWorkspaceViewModel? _vm;

    public NoteListView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        SizeChanged += (_, _) => ApplyPaneLayout();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }

        _vm = DataContext as NoteWorkspaceViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            ApplyPaneLayout();
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(NoteWorkspaceViewModel.ShowListOnly)
            or nameof(NoteWorkspaceViewModel.ShowEditorOnly)
            or nameof(NoteWorkspaceViewModel.ShowSplitView)
            or nameof(NoteWorkspaceViewModel.ViewMode)
            or nameof(NoteWorkspaceViewModel.IsEditorOpen))
        {
            ApplyPaneLayout();
        }
    }

    private void ApplyPaneLayout()
    {
        if (_vm is null) return;

        double screenWorkWidth = SystemParameters.WorkArea.Width > 0 ? SystemParameters.WorkArea.Width : 1280;
        double editorMaxWidth = Math.Max(560, Math.Floor(screenWorkWidth * 0.52));

        if (_vm.ShowSplitView)
        {
            ListCol.MinWidth = 230;
            ListCol.MaxWidth = 315;
            ListCol.Width = new GridLength(315);
            SplitterCol.Width = new GridLength(8);
            EditorCol.Width = new GridLength(1, GridUnitType.Star);
            EditorCol.MaxWidth = editorMaxWidth;
        }
        else if (_vm.ShowEditorOnly)
        {
            ListCol.MinWidth = 0;
            ListCol.MaxWidth = double.PositiveInfinity;
            ListCol.Width = new GridLength(0);
            SplitterCol.Width = new GridLength(0);
            EditorCol.Width = new GridLength(1, GridUnitType.Star);
            EditorCol.MaxWidth = Math.Max(700, Math.Floor(screenWorkWidth * 0.65));
        }
        else
        {
            ListCol.MinWidth = 0;
            ListCol.MaxWidth = Math.Max(900, Math.Floor(screenWorkWidth * 0.72));
            ListCol.Width = new GridLength(1, GridUnitType.Star);
            SplitterCol.Width = new GridLength(0);
            EditorCol.Width = new GridLength(0);
            EditorCol.MaxWidth = double.PositiveInfinity;
        }
    }

    public void FocusQuickAdd()
    {
        QuickAddBox.Focus();
    }

    public void FocusEditorTitle()
    {
        ActiveEditorView.FocusTitle();
    }

    private void QuickAddBox_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is NoteWorkspaceViewModel vm)
        {
            if (vm.SubmitQuickAddCommand.CanExecute(null))
            {
                vm.SubmitQuickAddCommand.Execute(null);
            }
            e.Handled = true;
        }
    }
}
