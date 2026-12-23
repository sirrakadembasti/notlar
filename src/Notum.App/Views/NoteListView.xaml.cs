using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Notum.App.Models;
using Notum.App.ViewModels;

namespace Notum.App.Views;

public partial class NoteListView : UserControl
{
    public static readonly DependencyProperty CardGridColumnsProperty =
        DependencyProperty.Register(
            nameof(CardGridColumns),
            typeof(int),
            typeof(NoteListView),
            new PropertyMetadata(2, OnCardGridColumnsChanged));

    private static void OnCardGridColumnsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is NoteListView view)
        {
            view.RebuildCardRows();
        }
    }

    private NoteWorkspaceViewModel? _vm;
    private double? _userSplitListWidth;
    private bool _eventsSubscribed;

    public ObservableCollection<IReadOnlyList<Note>> CardRows { get; } = [];

    public int CardGridColumns
    {
        get => (int)GetValue(CardGridColumnsProperty);
        set => SetValue(CardGridColumnsProperty, value);
    }

    public double? UserSplitListWidth => _userSplitListWidth;
    public event EventHandler<double>? SplitListWidthChanged;

    public NoteListView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SubscribeLayoutEvents();
    }

    private void SubscribeLayoutEvents()
    {
        if (_eventsSubscribed) return;
        SizeChanged += OnSizeChanged;
        WorkspaceSplitter.DragCompleted += WorkspaceSplitter_OnDragCompleted;
        _eventsSubscribed = true;
    }

    private void UnsubscribeLayoutEvents()
    {
        if (!_eventsSubscribed) return;
        SizeChanged -= OnSizeChanged;
        WorkspaceSplitter.DragCompleted -= WorkspaceSplitter_OnDragCompleted;
        _eventsSubscribed = false;
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => ApplyPaneLayout();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SubscribeLayoutEvents();
        if (_vm is null && DataContext is NoteWorkspaceViewModel vm)
        {
            _vm = vm;
            _vm.PropertyChanged += OnVmPropertyChanged;
            _vm.PagedNotes.CollectionChanged += OnNotesCollectionChanged;
        }
        else if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.PagedNotes.CollectionChanged -= OnNotesCollectionChanged;
            _vm.PropertyChanged += OnVmPropertyChanged;
            _vm.PagedNotes.CollectionChanged += OnNotesCollectionChanged;
        }
        RebuildCardRows();
        ApplyPaneLayout();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        UnsubscribeLayoutEvents();
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.PagedNotes.CollectionChanged -= OnNotesCollectionChanged;
        }
    }

    private void OnNotesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildCardRows();

    private void RebuildCardRows()
    {
        CardRows.Clear();
        if (_vm is null || _vm.PagedNotes.Count == 0) return;

        int cols = Math.Max(1, CardGridColumns);
        var notes = _vm.PagedNotes;
        for (int i = 0; i < notes.Count; i += cols)
        {
            int count = Math.Min(cols, notes.Count - i);
            var row = new List<Note>(count);
            for (int j = 0; j < count; j++)
            {
                row.Add(notes[i + j]);
            }
            CardRows.Add(row);
        }
    }

    public void SetSavedSplitListWidth(double? width)
    {
        _userSplitListWidth = width is > 0 && !double.IsNaN(width.Value) && !double.IsInfinity(width.Value)
            ? width.Value
            : null;
        ApplyPaneLayout();
    }

    private void WorkspaceSplitter_OnDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_vm is null || !_vm.ShowSplitView) return;

        double availableWorkspace = ActualWidth > 0 ? Math.Max(0, ActualWidth - 44) : 960;
        double maxUserWidth = Math.Max(315, Math.Min(Math.Floor(availableWorkspace * 0.42), Math.Max(315, availableWorkspace - 8 - 480)));
        double clamped = Math.Clamp(ListCol.ActualWidth, 235, maxUserWidth);

        _userSplitListWidth = clamped;
        ListCol.MaxWidth = Math.Max(315, clamped);
        ListCol.Width = new GridLength(clamped);
        SplitListWidthChanged?.Invoke(this, clamped);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.PagedNotes.CollectionChanged -= OnNotesCollectionChanged;
        }

        _vm = DataContext as NoteWorkspaceViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            _vm.PagedNotes.CollectionChanged += OnNotesCollectionChanged;
            RebuildCardRows();
            ApplyPaneLayout();
        }
        else
        {
            CardRows.Clear();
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
        else if (e.PropertyName == nameof(NoteWorkspaceViewModel.CurrentPage))
        {
            ScrollToFirstNote();
        }
    }

    private void ScrollToFirstNote()
    {
        if (CardRows.Count > 0) CardGridListBox.ScrollIntoView(CardRows[0]);
        if (_vm is { PagedNotes.Count: > 0 }) SplitListBox.ScrollIntoView(_vm.PagedNotes[0]);
    }

    private void ApplyPaneLayout()
    {
        if (_vm is null) return;

        var hostWindow = Window.GetWindow(this);
        double screenWorkWidth = hostWindow is MainWindow mainWin
            ? mainWin.GetActiveMonitorWorkAreaDips().Width
            : (SystemParameters.WorkArea.Width > 0 ? SystemParameters.WorkArea.Width : 1280);
        bool isMaximized = hostWindow?.WindowState == WindowState.Maximized;

        double availableWorkspace = ActualWidth > 0 ? Math.Max(0, ActualWidth - 44) : 960;
        int targetColumns = availableWorkspace < 520 ? 1 : (availableWorkspace >= 1260 ? 3 : 2);
        if (CardGridColumns != targetColumns)
        {
            CardGridColumns = targetColumns;
        }

        double editorMaxWidth = isMaximized
            ? double.PositiveInfinity
            : Math.Max(560, Math.Floor(screenWorkWidth * 0.52));

        if (_vm.ShowSplitView)
        {
            double defaultWidth = Math.Clamp(availableWorkspace - 8 - 480, 235, 315);
            double maxListWidth = _userSplitListWidth.HasValue
                ? Math.Max(315, Math.Min(Math.Floor(availableWorkspace * 0.42), Math.Max(315, availableWorkspace - 8 - 480)))
                : 315;
            double targetListWidth = _userSplitListWidth.HasValue
                ? Math.Clamp(_userSplitListWidth.Value, 235, maxListWidth)
                : defaultWidth;

            ListCol.MinWidth = 235;
            ListCol.MaxWidth = maxListWidth;
            ListCol.Width = new GridLength(targetListWidth);
            SplitterCol.Width = new GridLength(8);
            EditorCol.MinWidth = 480;
            EditorCol.Width = new GridLength(1, GridUnitType.Star);
            EditorCol.MaxWidth = editorMaxWidth;
        }
        else if (_vm.ShowEditorOnly)
        {
            ListCol.MinWidth = 0;
            ListCol.MaxWidth = double.PositiveInfinity;
            ListCol.Width = new GridLength(0);
            SplitterCol.Width = new GridLength(0);
            EditorCol.MinWidth = 0;
            EditorCol.Width = new GridLength(1, GridUnitType.Star);
            EditorCol.MaxWidth = isMaximized
                ? double.PositiveInfinity
                : Math.Max(700, Math.Floor(screenWorkWidth * 0.65));
        }
        else
        {
            ListCol.MinWidth = 0;
            ListCol.MaxWidth = isMaximized
                ? double.PositiveInfinity
                : Math.Max(900, Math.Floor(screenWorkWidth * 0.72));
            ListCol.Width = new GridLength(1, GridUnitType.Star);
            SplitterCol.Width = new GridLength(0);
            EditorCol.MinWidth = 0;
            EditorCol.Width = new GridLength(0);
            EditorCol.MaxWidth = double.PositiveInfinity;
        }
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
