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

    public NoteCard()
    {
        InitializeComponent();
    }

    private void CardRoot_OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        Focus();
        ExecuteOpen();
    }

    private void UserControl_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space)
        {
            ExecuteOpen();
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
