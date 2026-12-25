using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Notum.App.Controls;
using Notum.App.Converters;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Notum.App.ViewModels;
using Notum.App.Views;
using Notum.App.Views.Dialogs;
using Xunit;

namespace Notum.Tests;

internal static class WpfTestHost
{
    private static readonly object InitLock = new();
    private static Dispatcher? _dispatcher;

    public static Task RunAsync(Func<Task> testBody)
    {
        var disp = EnsureStarted();
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        disp.InvokeAsync(async () =>
        {
            try
            {
                await testBody();
                tcs.SetResult();
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });

        return tcs.Task;
    }

    private static Dispatcher EnsureStarted()
    {
        lock (InitLock)
        {
            if (_dispatcher is not null && !_dispatcher.HasShutdownStarted)
            {
                return _dispatcher;
            }

            var ready = new ManualResetEventSlim(false);
            var thread = new Thread(() =>
            {
                var disp = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(disp));

                if (Application.Current is null)
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    LoadAppResources(app.Resources);
                }

                _dispatcher = disp;
                ready.Set();
                Dispatcher.Run();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            ready.Wait();
            return _dispatcher!;
        }
    }

    private static void LoadAppResources(ResourceDictionary target)
    {
        string[] dictPaths =
        [
            "/Notum;component/Styles/Colors.xaml",
            "/Notum;component/Styles/Typography.xaml",
            "/Notum;component/Styles/Icons.xaml",
            "/Notum;component/Styles/Controls.xaml",
        ];

        foreach (var uriPath in dictPaths)
        {
            var dict = new ResourceDictionary { Source = new Uri(uriPath, UriKind.Relative) };
            target.MergedDictionaries.Add(dict);
        }

        target["BoolToVisibilityConverter"] = new BoolToVisibilityConverter();
        target["InverseBoolToVisibilityConverter"] = new InverseBoolToVisibilityConverter();
        target["NoteCountConverter"] = new NoteCountConverter();
        target["NullOrEmptyToVisibilityConverter"] = new NullOrEmptyToVisibilityConverter();
        target["HexToBrushConverter"] = new HexToBrushConverter();
        target["HexToReadableBrushConverter"] = new HexToReadableBrushConverter();
        target["HexToTintedBrushConverter"] = new HexToTintedBrushConverter();
        target["EqualsMultiConverter"] = new EqualsMultiConverter();
        target["EqualsToVisibilityMultiConverter"] = new EqualsToVisibilityMultiConverter();
        target["NoteSelectedMultiConverter"] = new NoteSelectedMultiConverter();
        target["NoteBulkSelectedMultiConverter"] = new NoteBulkSelectedMultiConverter();
        target["NotebookSelectedMultiConverter"] = new NotebookSelectedMultiConverter();
        target["PercentToWidthConverter"] = new PercentToWidthConverter();
    }
}

[CollectionDefinition("WpfUi", DisableParallelization = true)]
public class WpfUiCollectionDefinition;

[Collection("WpfUi")]
public class WpfUiVerificationTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public WpfUiVerificationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumWpfTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "wpf_ui_test.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: true);
    }

    private MainViewModel CreateMainViewModel(out AutoSaveService autoSave)
    {
        var noteRepo = new NoteRepository(_factory);
        var nbRepo = new NotebookRepository(_factory);
        var tagRepo = new TagRepository(_factory);
        var remRepo = new ReminderRepository(_factory);
        var attRepo = new AttachmentRepository(_factory);
        var setRepo = new SettingsRepository(_factory);
        var themeRepo = new ThemeRepository(_factory);
        autoSave = new AutoSaveService(10_000);
        var attService = new AttachmentService(_factory, attRepo);
        var expService = new ExportService(noteRepo, nbRepo, tagRepo, remRepo, setRepo);

        return new MainViewModel(noteRepo, nbRepo, tagRepo, remRepo, attRepo, setRepo, themeRepo, autoSave, attService, expService);
    }

    internal sealed class BindingErrorCapture : TraceListener
    {
        public List<string> Errors { get; } = [];
        private readonly SourceLevels _prevLevel;

        public BindingErrorCapture()
        {
            PresentationTraceSources.Refresh();
            _prevLevel = PresentationTraceSources.DataBindingSource.Switch.Level;
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            PresentationTraceSources.DataBindingSource.Listeners.Add(this);
        }

        public override void Write(string? message) { }

        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                Errors.Add(message);
            }
        }

        protected override void Dispose(bool disposing)
        {
            PresentationTraceSources.DataBindingSource.Listeners.Remove(this);
            PresentationTraceSources.DataBindingSource.Switch.Level = _prevLevel;
            base.Dispose(disposing);
        }
    }

    [Fact]
    public Task GlassComboBoxStyle_DisplaysFriendlyLabels_AndZeroBindingErrors() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new BindingErrorCapture();
        var vm = CreateMainViewModel(out var autoSave);
        try
        {
            await vm.InitializeAsync();

            var statsView = new StatsHeaderView { DataContext = vm.StatsHeader };
            statsView.Measure(new Size(980, 120));
            statsView.Arrange(new Rect(0, 0, 980, 120));
            statsView.UpdateLayout();

            var sortCombo = FindVisualChildren<ComboBox>(statsView).Single();
            sortCombo.ApplyTemplate();
            sortCombo.UpdateLayout();

            var sortPresenter = FindVisualChildren<ContentPresenter>(sortCombo).First(p => p.Name == "ContentSite");
            var sortTextBlock = FindVisualChildren<TextBlock>(sortPresenter).FirstOrDefault();
            Assert.NotNull(sortTextBlock);
            Assert.Equal("Son Düzenlenen ↓", sortTextBlock!.Text);

            vm.StatsHeader.SelectedSortItem = vm.StatsHeader.SortOptions[1];
            sortCombo.UpdateLayout();
            sortTextBlock = FindVisualChildren<TextBlock>(sortPresenter).FirstOrDefault();
            Assert.Equal("A-Z", sortTextBlock?.Text);

            // Notebook (Klasör) ComboBox in simplified NoteEditorView
            await vm.CreateNewNoteAsync();
            var editorView = new NoteEditorView { DataContext = vm.Workspace.Editor };
            editorView.Measure(new Size(800, 600));
            editorView.Arrange(new Rect(0, 0, 800, 600));
            editorView.UpdateLayout();

            var nbCombo = FindVisualChildren<ComboBox>(editorView).Single();
            nbCombo.ApplyTemplate();
            nbCombo.UpdateLayout();

            var nbPresenter = FindVisualChildren<ContentPresenter>(nbCombo).First(p => p.Name == "ContentSite");
            var nbTextBlock = FindVisualChildren<TextBlock>(nbPresenter).FirstOrDefault();
            Assert.NotNull(nbTextBlock);
            Assert.Equal("Klasör Yok", nbTextBlock!.Text);

            vm.Workspace.Editor.SelectedNotebook = vm.Workspace.Editor.AvailableNotebooks.First(n => n.Name == "İş");
            nbCombo.UpdateLayout();
            nbTextBlock = FindVisualChildren<TextBlock>(nbPresenter).FirstOrDefault();
            Assert.Equal("İş", nbTextBlock?.Text);

            // Verify Yaz/Böl/Oku preview mode switcher is removed while manual Kaydet button remains in NoteEditorView
            var editorButtons = FindVisualChildren<TextBlock>(editorView).Select(t => t.Text).ToList();
            Assert.DoesNotContain("Yaz", editorButtons);
            Assert.DoesNotContain("Böl", editorButtons);
            Assert.DoesNotContain("Oku", editorButtons);
            Assert.Contains("Kaydet", editorButtons);
            Assert.DoesNotContain("Otomatik kayıt (10 sn)", editorButtons);

            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            autoSave.Dispose();
        }
    });

    [Fact]
    public Task NoteListView_And_CalendarAgendaView_WorkEndToEnd_WithZeroBindingErrors() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new BindingErrorCapture();
        var vm = CreateMainViewModel(out var autoSave);
        var listView = new NoteListView { DataContext = vm.Workspace };
        var hostWindow = new Window
        {
            Width = 1000,
            Height = 760,
            Left = -20000,
            Top = -20000,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            ShowActivated = false,
            Content = listView
        };
        try
        {
            await vm.InitializeAsync();
            hostWindow.Show();
            listView.UpdateLayout();

            // Starts in SplitEditor with first note loaded; switch to Card to verify card click -> full editor
            Assert.True(vm.Workspace.ShowSplitView);
            Assert.NotNull(vm.Workspace.Editor.CurrentNote);

            await vm.Workspace.SwitchViewModeCommand.ExecuteAsync("Card");
            listView.UpdateLayout();

            var cards = FindVisualChildren<NoteCard>(listView).Where(c => c.IsVisible).ToList();
            Assert.Equal(6, cards.Count);
            Assert.All(cards, c => Assert.True(c.Focusable));

            // Click second card
            var secondCard = cards[1];
            var secondNote = Assert.IsType<Note>(secondCard.DataContext);
            secondCard.OpenCommand!.Execute(secondNote);
            await Task.Delay(80);
            listView.UpdateLayout();

            Assert.True(vm.Workspace.ShowEditorOnly);
            Assert.Equal(secondNote.Id, vm.Workspace.Editor.CurrentNote?.Id);

            // Re-clicking Card returns to list
            await vm.Workspace.SwitchViewModeCommand.ExecuteAsync("Card");
            listView.UpdateLayout();
            Assert.True(vm.Workspace.ShowListOnly);
            Assert.False(vm.Workspace.IsEditorOpen);

            // Open CalendarAgendaView via Sidebar mini calendar & click a NoteCard inside Calendar
            await vm.OpenCalendarDateAsync(DateTime.Today);
            Assert.True(vm.IsCalendarViewOpen);
            Assert.False(vm.StatsHeader.ShowSortPicker);

            var calView = new CalendarAgendaView { DataContext = vm.CalendarAgenda };
            calView.Measure(new Size(960, 680));
            calView.Arrange(new Rect(0, 0, 960, 680));
            calView.UpdateLayout();

            var calCards = FindVisualChildren<NoteCard>(calView).ToList();
            Assert.NotEmpty(calCards);
            var firstCalNote = Assert.IsType<Note>(calCards[0].DataContext);
            calCards[0].OpenCommand!.Execute(firstCalNote);
            await Task.Delay(100);

            Assert.False(vm.IsCalendarViewOpen);
            Assert.True(vm.Workspace.IsEditorOpen);
            Assert.Equal(firstCalNote.Id, vm.Workspace.Editor.CurrentNote?.Id);

            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            hostWindow.Close();
            autoSave.Dispose();
        }
    });

    [Fact]
    public Task NoteListView_EnforcesSplitDefault_CardTwoColumns_AndProportionalRightWidth() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new BindingErrorCapture();
        var vm = CreateMainViewModel(out var autoSave);
        var listView = new NoteListView { DataContext = vm.Workspace };
        var hostWindow = new Window
        {
            Width = 1280,
            Height = 760,
            Left = -20000,
            Top = -20000,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            ShowActivated = false,
            Content = listView
        };
        try
        {
            await vm.InitializeAsync();
            hostWindow.Show();
            listView.UpdateLayout();

            // 1) Startup defaults to SplitEditor: left list <= 315px and right editor <= 52% of workAreaWidth
            Assert.True(vm.Workspace.ShowSplitView);
            var splitModeCards = FindVisualChildren<NoteCard>(listView).Where(c => c.IsVisible).ToList();
            Assert.Equal(6, splitModeCards.Count);
            Assert.All(splitModeCards, c =>
            {
                Assert.False(c.IsGridCard);
                Assert.True(c.IsCompact);
                Assert.True(c.ActualWidth <= 315.5, $"Split card width {c.ActualWidth} exceeded 315px.");
            });

            double workW = SystemParameters.WorkArea.Width > 0 ? SystemParameters.WorkArea.Width : 1280;
            double maxExpectedEditor = Math.Max(560, Math.Floor(workW * 0.52));
            var editorView = FindVisualChildren<NoteEditorView>(listView).Single();
            Assert.True(editorView.ActualWidth <= maxExpectedEditor + 1.0, $"Editor width {editorView.ActualWidth} exceeded {maxExpectedEditor}.");

            // 2) Card view: 2 cards per row, stretch responsively
            await vm.Workspace.SwitchViewModeCommand.ExecuteAsync("Card");
            listView.UpdateLayout();

            var cardGrid = FindVisualChildren<UniformGrid>(listView).First(u => u.IsVisible);
            Assert.Equal(2, cardGrid.Columns);

            var cardModeCards = FindVisualChildren<NoteCard>(listView).Where(c => c.IsVisible).ToList();
            Assert.Equal(6, cardModeCards.Count);
            Assert.All(cardModeCards, c =>
            {
                Assert.True(c.IsGridCard);
                Assert.False(c.IsCompact);
            });

            var p0 = cardModeCards[0].TranslatePoint(new Point(0, 0), listView);
            var p1 = cardModeCards[1].TranslatePoint(new Point(0, 0), listView);
            var p2 = cardModeCards[2].TranslatePoint(new Point(0, 0), listView);
            Assert.True(Math.Abs(p0.Y - p1.Y) < 1.0);
            Assert.True(Math.Abs(cardModeCards[0].ActualWidth - cardModeCards[1].ActualWidth) < 1.0);
            Assert.True(p2.Y > p0.Y + 50);

            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            hostWindow.Close();
            autoSave.Dispose();
        }
    });

    [Fact]
    public Task MainWindow_SettingsAndReminderDialogs_RenderWithoutBindingErrors() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new BindingErrorCapture();
        var vm = CreateMainViewModel(out var autoSave);
        var setRepo = new SettingsRepository(_factory);
        var window = new Notum.App.MainWindow(vm, setRepo, _factory.DatabasePath)
        {
            Left = -20000,
            Top = -20000,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        try
        {
            await vm.InitializeAsync();
            window.Show();
            await Task.Delay(80);
            window.UpdateWindowSizeConstraints();
            window.UpdateLayout();

            // Verify Normal-mode MaxWidth cap scales to 90% of work area (no rigid 1280px cap on large monitors)
            var (workW, _) = Notum.App.MainWindow.GetCurrentWorkAreaDips();
            double expectedNormalMaxW = Math.Max(window.MinWidth, Math.Floor(workW * 0.90));
            Assert.True(window.MaxWidth <= expectedNormalMaxW + 0.5);
            Assert.True(window.ActualWidth <= expectedNormalMaxW + 0.5);

            // Verify at MinHeight, left sidebar has NO vertical scrollbar (ScrollableHeight == 0)
            window.Height = window.MinHeight;
            window.UpdateLayout();

            var sidebar = FindVisualChildren<SidebarView>(window).Single();
            Assert.Equal(Visibility.Visible, sidebar.Visibility);
            Assert.Equal(264, sidebar.ActualWidth, 1);

            var sidebarScroll = FindVisualChildren<ScrollViewer>(sidebar).Single();
            Assert.True(sidebarScroll.ScrollableHeight <= 0.5, $"Sidebar showed scrollbar at MinHeight (ScrollableHeight={sidebarScroll.ScrollableHeight}).");

            var sidebarTexts = FindVisualChildren<TextBlock>(sidebar).Select(t => t.Text).ToList();
            Assert.Contains("Takvim & Ajanda", sidebarTexts);
            Assert.DoesNotContain("TAKVİM AJANDA", sidebarTexts);

            // Verify only 2 view mode buttons exist on MainWindow compact single-row header
            var viewButtons = FindVisualChildren<Button>(window)
                .Where(b => Equals(b.Command, vm.Workspace.SwitchViewModeCommand))
                .ToList();
            Assert.Equal(2, viewButtons.Count);
            Assert.DoesNotContain(viewButtons, b => Equals(b.CommandParameter, "List"));

            // Verify Shortcuts
            await vm.ToggleCommandPaletteCommand.ExecuteAsync(null);
            Assert.True(vm.IsCommandPaletteOpen);
            await vm.HandleEscapeCommand.ExecuteAsync(null);
            Assert.False(vm.IsCommandPaletteOpen);

            // Verify SettingsDialog all 6 tabs build & bind cleanly (including Yedekle/Dışa Aktar & Güvenlik tabs)
            var settingsVm = new SettingsViewModel(
                setRepo, vm.ThemeRepository, vm.NotebookRepository, vm.TagRepository,
                _factory.DatabasePath, () => Task.CompletedTask);
            var settingsDlg = new SettingsDialog(settingsVm);
            await settingsVm.InitializeAsync();
            for (int tabIndex = 0; tabIndex < 8; tabIndex++)
            {
                settingsVm.SelectedTabIndex = tabIndex;
                settingsDlg.Measure(new Size(880, 620));
                settingsDlg.Arrange(new Rect(0, 0, 880, 620));
                settingsDlg.UpdateLayout();
            }

            // Verify ConfirmDialog renders cleanly with zero binding errors
            var confirmDlg = new ConfirmDialog("Test Onay", "Bu işlem test içindir.");
            confirmDlg.Measure(new Size(420, 220));
            confirmDlg.Arrange(new Rect(0, 0, 420, 220));
            confirmDlg.UpdateLayout();

            // Verify ReminderDialog visual calendar & time picker binds cleanly
            var remDlg = new ReminderDialog(vm.Workspace.Notes[0]);
            remDlg.Measure(new Size(490, 520));
            remDlg.Arrange(new Rect(0, 0, 490, 520));
            remDlg.UpdateLayout();

            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            window.Close();
            autoSave.Dispose();
        }
    });

    [Fact]
    public Task NoteEditorView_ToolbarInsert_PreservesUndoStack_AndChecklistStaysInTheText() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new BindingErrorCapture();
        var vm = CreateMainViewModel(out var autoSave);
        var editorView = new NoteEditorView { DataContext = vm.Workspace.Editor };
        var hostWindow = new Window
        {
            Width = 760,
            Height = 640,
            Left = -20000,
            Top = -20000,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            ShowActivated = false,
            Content = editorView
        };

        try
        {
            await vm.InitializeAsync();
            await vm.CreateNewNoteAsync();
            hostWindow.Show();
            editorView.UpdateLayout();

            var editorBox = Assert.IsType<NoteTextEditor>(editorView.FindName("EditorTextBox"));
            editorBox.Focus();
            editorBox.InsertPlainText("Başlangıç");

            // Toolbar commands must go through the undo stack (Ctrl+Z)
            vm.Workspace.Editor.InsertSnippetCommand.Execute("Checklist");
            editorView.UpdateLayout();
            Assert.Equal("- [ ] Başlangıç", vm.Workspace.Editor.Content);
            Assert.True(editorBox.CanUndo, "Toolbar command broke the undo stack.");
            Assert.True(editorBox.Undo());
            Assert.Equal("Başlangıç", vm.Workspace.Editor.Content);

            // A long checklist lives in the text only; the strip below stays empty and the count is shown
            vm.Workspace.Editor.Content = string.Join("\n", Enumerable.Range(1, 40).Select(i => $"- [ ] Görev {i}"));
            vm.Workspace.Editor.FlushContentAnalysisNow();
            editorView.UpdateLayout();
            var scroll = Assert.IsType<ScrollViewer>(editorView.FindName("NoteDetailsScrollViewer"));
            Assert.Equal(0, scroll.ActualHeight);
            Assert.True(editorBox.ExtentHeight > editorBox.ViewportHeight);
            Assert.Contains("0/40", vm.Workspace.Editor.LiveStatsText);

            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            hostWindow.Close();
            autoSave.Dispose();
        }
    });

    [Fact]
    public Task ReminderDialog_RejectsPastTime_AndRollsOverTonightPreset() => WpfTestHost.RunAsync(() =>
    {
        using var bindingGate = new BindingErrorCapture();
        var vm = CreateMainViewModel(out var autoSave);
        try
        {
            var note = new Note { Id = 1, Title = "Alarm Test Notu" };
            var dlg = new ReminderDialog(note);
            dlg.Measure(new Size(490, 520));
            dlg.Arrange(new Rect(0, 0, 490, 520));
            dlg.UpdateLayout();

            // Tonight preset before 20:00 stays today; after 20:00 rolls over to tomorrow
            var afternoon = new DateTime(2026, 12, 18, 14, 0, 0);
            Assert.Equal(new DateTime(2026, 12, 18, 20, 0, 0), ReminderDialog.ResolveTonightTarget(afternoon));
            var lateNight = new DateTime(2026, 12, 18, 21, 30, 0);
            Assert.Equal(new DateTime(2026, 12, 19, 20, 0, 0), ReminderDialog.ResolveTonightTarget(lateNight));

            // Past RemindAt relative to 'now' is rejected
            Assert.False(dlg.TryValidateForSave(dlg.RemindAt.AddMinutes(5), out var pastError));
            Assert.False(string.IsNullOrWhiteSpace(pastError));

            // Future RemindAt succeeds
            Assert.True(dlg.TryValidateForSave(dlg.RemindAt.AddMinutes(-5), out var okError));
            Assert.Null(okError);

            Assert.Empty(bindingGate.Errors);
            return Task.CompletedTask;
        }
        finally
        {
            autoSave.Dispose();
        }
    });

    [Fact]
    public Task NarrowWindow_KeepsEditorToolbarSingleHorizontalRow_WithoutClippingKaydet() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new BindingErrorCapture();
        var vm = CreateMainViewModel(out var autoSave);
        var setRepo = new SettingsRepository(_factory);
        var window = new Notum.App.MainWindow(vm, setRepo, _factory.DatabasePath)
        {
            Left = -20000,
            Top = -20000,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        try
        {
            await vm.InitializeAsync();
            window.Show();
            await Task.Delay(80);
            window.UpdateWindowSizeConstraints();

            // Narrow to enforced minimum width
            window.Width = window.MinWidth;
            window.UpdateLayout();

            Assert.True(window.ActualWidth >= 960);
            var editorView = FindVisualChildren<NoteEditorView>(window).Single();
            Assert.True(editorView.ActualWidth >= 480, $"Editor width {editorView.ActualWidth} narrowed below 480px.");

            var leftPanel = Assert.IsType<Grid>(editorView.FindName("LeftHeaderPanel"));
            var rightPanel = Assert.IsType<StackPanel>(editorView.FindName("RightActionsPanel"));
            Assert.Equal(0, Grid.GetRow(rightPanel));

            var visibleButtons = FindVisualChildren<Button>(rightPanel).Where(b => b.IsVisible).ToList();
            Assert.True(visibleButtons.Count >= 7);

            double leftY = leftPanel.TranslatePoint(new Point(0, 0), editorView).Y;
            double firstY = visibleButtons[0].TranslatePoint(new Point(0, 0), editorView).Y;
            Assert.True(Math.Abs(leftY - firstY) < 8.0, $"Right toolbar dropped below left header (leftY={leftY}, rightY={firstY}).");
            Assert.All(visibleButtons, btn =>
            {
                double btnY = btn.TranslatePoint(new Point(0, 0), editorView).Y;
                Assert.True(Math.Abs(btnY - firstY) < 2.0, $"Action button stacked vertically (Y={btnY} vs {firstY}).");
            });

            var saveBtn = Assert.IsType<Button>(editorView.FindName("SaveNoteButton"));
            Assert.True(saveBtn.ActualWidth >= 72, $"Kaydet button clipped at width {saveBtn.ActualWidth}.");

            // Also verify ghost placeholder text "Yeni Not Başlığı" is present
            var editorTexts = FindVisualChildren<TextBlock>(editorView).Select(t => t.Text).ToList();
            Assert.Contains(NoteEditorViewModel.DefaultNewNoteTitle, editorTexts);

            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            window.Close();
            autoSave.Dispose();
        }
    });

    [Fact]
    public Task NoteListView_UsesVirtualizedListBox_AndRespondsToSplitterAndWidth() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new BindingErrorCapture();
        var vm = CreateMainViewModel(out var autoSave);
        var listView = new NoteListView { DataContext = vm.Workspace };
        var hostWindow = new Window
        {
            Width = 1280,
            Height = 760,
            Left = -20000,
            Top = -20000,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            ShowActivated = false,
            Content = listView
        };

        try
        {
            await vm.InitializeAsync();
            hostWindow.Show();
            listView.UpdateLayout();

            var splitListBox = Assert.IsType<ListBox>(listView.FindName("SplitListBox"));
            Assert.True(VirtualizingPanel.GetIsVirtualizing(splitListBox));
            Assert.Equal(VirtualizationMode.Recycling, VirtualizingPanel.GetVirtualizationMode(splitListBox));

            // Saved user split width is preserved across layout passes
            listView.SetSavedSplitListWidth(360);
            listView.UpdateLayout();
            var listCol = Assert.IsType<ColumnDefinition>(listView.FindName("ListCol"));
            Assert.True(listCol.ActualWidth >= 355 && listCol.ActualWidth <= 365, $"Expected preserved split width ~360, got {listCol.ActualWidth}");

            // Responsive CardGridColumns: 2 at 1280px, 3 at ultrawide >= 1400px, 1 at narrow <= 520px
            await vm.Workspace.SwitchViewModeCommand.ExecuteAsync("Card");
            listView.UpdateLayout();
            Assert.Equal(2, listView.CardGridColumns);

            // Size the view itself: Windows caps a window's width at the screen size, which is 1024px on CI runners.
            listView.Width = 1480;
            listView.UpdateLayout();
            Assert.Equal(3, listView.CardGridColumns);

            listView.Width = 500;
            listView.UpdateLayout();
            Assert.Equal(1, listView.CardGridColumns);

            // Verify NotebookDialog renders cleanly with zero binding errors (ExportDialog removed in ARC-03)
            var nbDlg = new NotebookDialog(null, ["Genel"]);
            nbDlg.Measure(new Size(400, 320));
            nbDlg.Arrange(new Rect(0, 0, 400, 320));
            nbDlg.UpdateLayout();

            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            hostWindow.Close();
            autoSave.Dispose();
        }
    });

    [Fact]
    public Task MainWindow_PersistsAndRestoresWindowBounds_AndSplitListWidth() => WpfTestHost.RunAsync(async () =>
    {
        var setRepo = new SettingsRepository(_factory);
        var vm1 = CreateMainViewModel(out var autoSave1);
        var window1 = new Notum.App.MainWindow(vm1, setRepo, _factory.DatabasePath)
        {
            Left = 80,
            Top = 80,
            Width = 1140,
            Height = 710,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };

        try
        {
            await vm1.InitializeAsync();
            window1.Show();
            await Task.Delay(80);
            window1.UpdateWindowSizeConstraints();
            window1.WorkspaceView.SetSavedSplitListWidth(350);
            window1.Width = Math.Min(1140, window1.MaxWidth);
            window1.Height = Math.Max(710, window1.MinHeight);
            window1.UpdateLayout();

            double savedW = window1.Width;
            double savedH = window1.Height;
            await window1.SaveWindowStateAsync();
            window1.Close();

            var vm2 = CreateMainViewModel(out var autoSave2);
            var window2 = new Notum.App.MainWindow(vm2, setRepo, _factory.DatabasePath)
            {
                Left = 10,
                Top = 10,
                Width = 980,
                Height = 660,
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual
            };

            try
            {
                await vm2.InitializeAsync();
                window2.Show();
                await Task.Delay(80);
                window2.UpdateWindowSizeConstraints();
                await window2.RestoreWindowStateAsync();
                window2.UpdateLayout();

                Assert.Equal(savedW, window2.Width, 2);
                Assert.Equal(savedH, window2.Height, 2);
                // Restore keeps the window on screen, so small displays (CI runners use 1024x768) shift the saved 80,80.
                double maxLeft = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - savedW;
                double maxTop = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - savedH;
                Assert.Equal(Math.Min(80, Math.Max(SystemParameters.VirtualScreenLeft, maxLeft)), window2.Left, 2);
                Assert.Equal(Math.Min(80, Math.Max(SystemParameters.VirtualScreenTop, maxTop)), window2.Top, 2);
                Assert.Equal(350, window2.WorkspaceView.UserSplitListWidth!.Value, 1);
            }
            finally
            {
                window2.Close();
                autoSave2.Dispose();
            }
        }
        finally
        {
            autoSave1.Dispose();
        }
    });

    [Fact]
    public Task NoteEditorView_FindReplace_ReplacesTextAndPreservesUndoStack() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new BindingErrorCapture();
        var vm = CreateMainViewModel(out var autoSave);
        var editorView = new NoteEditorView { DataContext = vm.Workspace.Editor };
        var hostWindow = new Window
        {
            Width = 760,
            Height = 640,
            Left = -20000,
            Top = -20000,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            ShowActivated = false,
            Content = editorView
        };

        try
        {
            await vm.InitializeAsync();
            await vm.CreateNewNoteAsync();
            hostWindow.Show();
            editorView.UpdateLayout();

            var editorBox = Assert.IsType<NoteTextEditor>(editorView.FindName("EditorTextBox"));
            editorBox.InsertMarkdown("**alpha** beta alpha\ngamma alpha");
            editorBox.CaretPosition = editorBox.Document.ContentStart;

            vm.Workspace.Editor.OpenFind(true);
            vm.Workspace.Editor.FindQuery = "alpha";
            vm.Workspace.Editor.ReplaceText = "omega";
            editorView.UpdateLayout();

            vm.Workspace.Editor.FindNextCommand.Execute(null);
            Assert.Equal("alpha", editorBox.Selection.Text);

            vm.Workspace.Editor.ReplaceNextCommand.Execute(null);
            Assert.StartsWith("**omega** beta", editorBox.Markdown);
            Assert.True(editorBox.CanUndo);

            vm.Workspace.Editor.ReplaceAllCommand.Execute(null);
            Assert.Equal("**omega** beta omega\ngamma omega", editorBox.Markdown);
            Assert.True(editorBox.CanUndo);
            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            hostWindow.Close();
            autoSave.Dispose();
        }
    });

    [Fact]
    public Task FinalGate_AllViewsAndDialogs_RenderCleanlyAcrossLightAndDarkThemes_WithZeroBindingErrors() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new BindingErrorCapture();
        var noteRepo = new NoteRepository(_factory);
        var nbRepo = new NotebookRepository(_factory);
        var tagRepo = new TagRepository(_factory);
        var remRepo = new ReminderRepository(_factory);
        var attRepo = new AttachmentRepository(_factory);
        var setRepo = new SettingsRepository(_factory);
        var themeRepo = new ThemeRepository(_factory);
        var templateRepo = new TemplateRepository(_factory);
        var autoSave = new AutoSaveService(10_000);
        var attService = new AttachmentService(_factory, attRepo);
        var expService = new ExportService(noteRepo, nbRepo, tagRepo, remRepo, setRepo, themeRepo);
        var backupService = new BackupService(_factory, expService, setRepo);
        var mdImport = new MarkdownImportService(noteRepo, nbRepo, tagRepo);
        var vm = new MainViewModel(
            noteRepo, nbRepo, tagRepo, remRepo, attRepo, setRepo, themeRepo,
            autoSave, attService, expService, new WpfDispatcherService(),
            templateRepo, backupService, mdImport);

        var window = new Notum.App.MainWindow(vm, setRepo, _factory.DatabasePath)
        {
            Left = -20000,
            Top = -20000,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };

        try
        {
            await vm.InitializeAsync();
            window.Show();
            await Task.Delay(80);
            window.UpdateWindowSizeConstraints();
            window.UpdateLayout();

            var themes = await themeRepo.GetAllAsync();
            var targetThemes = new[]
            {
                themes.First(t => !t.IsLightTheme),
                themes.First(t => t.IsLightTheme)
            };

            foreach (var theme in targetThemes)
            {
                ThemeService.ApplyTheme(theme);

                // Exercise SplitEditor, Bulk Select Bar, Folder Filter, Card, Calendar, Dashboard Lock Overlay & Command Palette
                await vm.Workspace.SwitchViewModeCommand.ExecuteAsync("SplitEditor");
                vm.Workspace.ToggleMultiSelectModeCommand.Execute(null);
                vm.Workspace.SelectAllNotesForBulkCommand.Execute(null);
                window.UpdateLayout();
                vm.Workspace.SelectAllNotesForBulkCommand.Execute(null);
                window.UpdateLayout();
                vm.Workspace.ToggleMultiSelectModeCommand.Execute(null);

                await vm.Workspace.SwitchViewModeCommand.ExecuteAsync("Card");
                window.UpdateLayout();

                vm.IsDashboardLockEnabled = true;
                vm.LockDashboard();
                window.UpdateLayout();
                vm.IsDashboardLocked = false;
                vm.IsDashboardLockEnabled = false;
                window.UpdateLayout();

                await vm.OpenCalendarDateAsync(DateTime.Today);
                window.UpdateLayout();

                await vm.ToggleCommandPaletteCommand.ExecuteAsync(null);
                await vm.CommandPalette.RunSearchAsync("is:pinned");
                window.UpdateLayout();
                await vm.CommandPalette.RunSearchAsync("> ayar");
                window.UpdateLayout();
                vm.CommandPalette.CloseCommand.Execute(null);

                // Exercise all dialogs (including all 6 SettingsDialog tabs)
                var settingsVm = new SettingsViewModel(
                    setRepo, themeRepo, nbRepo, tagRepo, _factory.DatabasePath,
                    () => Task.CompletedTask, backupService, expService, mdImport, vm.Workspace.Notes.FirstOrDefault());
                var settingsDlg = new SettingsDialog(settingsVm);
                await settingsVm.InitializeAsync();
                for (int tab = 0; tab < 8; tab++)
                {
                    settingsVm.SelectedTabIndex = tab;
                    settingsDlg.Measure(new Size(880, 620));
                    settingsDlg.Arrange(new Rect(0, 0, 880, 620));
                    settingsDlg.UpdateLayout();
                }

                var dialogs = new Window[]
                {
                    new NotebookDialog(null, ["İş"]),
                    new ReminderDialog(vm.Workspace.Notes[0]),
                    new ConfirmDialog("Test", "Onay mesajı"),
                    new TemplatePickerDialog(templateRepo),
                    new PasswordDialog("Kasa", true)
                };

                foreach (var dlg in dialogs)
                {
                    dlg.Measure(new Size(680, 560));
                    dlg.Arrange(new Rect(0, 0, 680, 560));
                    dlg.UpdateLayout();
                }
            }

            ThemeService.ApplyTheme(themes[0]);
            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            window.Close();
            backupService.Dispose();
            autoSave.Dispose();
        }
    });

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }
            foreach (var desc in FindVisualChildren<T>(child))
            {
                yield return desc;
            }
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }
}
