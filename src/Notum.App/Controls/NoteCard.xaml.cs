using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Notum.App.Models;

namespace Notum.App.Controls;

public partial class NoteCard : UserControl
{
    public static readonly DependencyProperty IsSelectedProperty = DependencyProperty.Register(
        nameof(IsSelected), typeof(bool), typeof(NoteCard), new PropertyMetadata(false));

    public static readonly DependencyProperty IsCompactProperty = DependencyProperty.Register(
        nameof(IsCompact), typeof(bool), typeof(NoteCard), new PropertyMetadata(false));

    public static readonly DependencyProperty IsGridCardProperty = DependencyProperty.Register(
        nameof(IsGridCard), typeof(bool), typeof(NoteCard), new PropertyMetadata(false));

    public static readonly DependencyProperty OpenCommandProperty = DependencyProperty.Register(
        nameof(OpenCommand), typeof(ICommand), typeof(NoteCard));

    public static readonly DependencyProperty TogglePinCommandProperty = DependencyProperty.Register(
        nameof(TogglePinCommand), typeof(ICommand), typeof(NoteCard));

    public static readonly DependencyProperty IsMultiSelectModeProperty = DependencyProperty.Register(
        nameof(IsMultiSelectMode), typeof(bool), typeof(NoteCard), new PropertyMetadata(false));

    public static readonly DependencyProperty IsBulkSelectedProperty = DependencyProperty.Register(
        nameof(IsBulkSelected), typeof(bool), typeof(NoteCard), new PropertyMetadata(false));

    public static readonly DependencyProperty ToggleBulkSelectCommandProperty = DependencyProperty.Register(
        nameof(ToggleBulkSelectCommand), typeof(ICommand), typeof(NoteCard));

    private Point _dragStartPoint;
    private bool _isDragging;

    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    public bool IsGridCard
    {
        get => (bool)GetValue(IsGridCardProperty);
        set => SetValue(IsGridCardProperty, value);
    }

    public bool IsMultiSelectMode
    {
        get => (bool)GetValue(IsMultiSelectModeProperty);
        set => SetValue(IsMultiSelectModeProperty, value);
    }

    public bool IsBulkSelected
    {
        get => (bool)GetValue(IsBulkSelectedProperty);
        set => SetValue(IsBulkSelectedProperty, value);
    }

    public ICommand? OpenCommand
    {
        get => (ICommand?)GetValue(OpenCommandProperty);
        set => SetValue(OpenCommandProperty, value);
    }

    public ICommand? TogglePinCommand
    {
        get => (ICommand?)GetValue(TogglePinCommandProperty);
        set => SetValue(TogglePinCommandProperty, value);
    }

    public ICommand? ToggleBulkSelectCommand
    {
        get => (ICommand?)GetValue(ToggleBulkSelectCommandProperty);
        set => SetValue(ToggleBulkSelectCommandProperty, value);
    }

    public NoteCard()
    {
        InitializeComponent();
    }

    private void CardRoot_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(this);
        _isDragging = false;
    }

    private void CardRoot_OnMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _isDragging || DataContext is not Note note)
        {
            return;
        }

        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragStartPoint.X) > SystemParameters.MinimumHorizontalDragDistance * 2
            || Math.Abs(pos.Y - _dragStartPoint.Y) > SystemParameters.MinimumVerticalDragDistance * 2)
        {
            _isDragging = true;
            try
            {
                var data = new DataObject("NotumNoteId", note.Id);
                DragDrop.DoDragDrop(this, data, DragDropEffects.Move);
            }
            finally
            {
                _isDragging = false;
            }
        }
    }

    private void CardRoot_OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDragging)
        {
            _isDragging = false;
            return;
        }

        Focus();
        if (IsMultiSelectMode && DataContext is Note note && ToggleBulkSelectCommand?.CanExecute(note) == true)
        {
            ToggleBulkSelectCommand.Execute(note);
            return;
        }

        ExecuteOpen();
    }

    private void BulkCheckBox_OnClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (DataContext is Note note && ToggleBulkSelectCommand?.CanExecute(note) == true)
        {
            ToggleBulkSelectCommand.Execute(note);
        }
    }

    private void UserControl_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space)
        {
            if (IsMultiSelectMode && DataContext is Note note && ToggleBulkSelectCommand?.CanExecute(note) == true)
            {
                ToggleBulkSelectCommand.Execute(note);
            }
            else
            {
                ExecuteOpen();
            }
            e.Handled = true;
        }
    }

    private void ExecuteOpen()
    {
        if (DataContext is Note note && OpenCommand?.CanExecute(note) == true)
        {
            OpenCommand.Execute(note);
        }
    }

    private void PinButton_OnClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (DataContext is Note note && TogglePinCommand?.CanExecute(note) == true)
        {
            TogglePinCommand.Execute(note);
        }
    }
}
