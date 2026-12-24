using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Data.Sqlite;
using Notum.App;
using Notum.App.Controls;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Notum.App.ViewModels;
using Notum.App.Views;
using Notum.App.Views.Dialogs;
using Xunit;

namespace Notum.Tests;

public sealed class ShortcutMapTests
{
    private static ShortcutGesture Gesture(string text)
    {
        Assert.True(ShortcutGesture.TryParse(text, out var gesture), text);
        return gesture;
    }

    [Fact]
    public void Defaults_AreValidUniqueAndFindable()
    {
        var map = new ShortcutMap();
        var withDefault = ShortcutMap.Definitions.Where(d => d.DefaultGesture.Length > 0).ToList();

        Assert.Equal(19, withDefault.Count);
        Assert.Equal(ShortcutMap.Definitions.Count, ShortcutMap.Definitions.Select(d => d.Id).Distinct().Count());
        Assert.All(withDefault, d => Assert.Equal(d.Id, map.Find(Gesture(d.DefaultGesture), d.Scope)));
        Assert.Equal("Ctrl + 1", map.Labels["nav-all"]);
        Assert.Equal("Kod (Ctrl + Shift + K)", map.Tooltips["code"]);
        Assert.Equal("Ayarlar", map.Tooltips["open-settings"]);
        Assert.Equal("{}", map.Serialize());
    }

    [Fact]
    public void Assign_RejectsGestureOfAnotherAction_AndChangesNothing()
    {
        var map = new ShortcutMap();

        var error = map.TryAssign("open-settings", Gesture("Ctrl+B"));

        Assert.Contains("Kalın", error);
        Assert.Equal(string.Empty, map.GetLabel("open-settings"));
        Assert.Equal("bold", map.Find(Gesture("Ctrl+B"), ShortcutScope.Editor));
    }

    [Theory]
    [InlineData("A")]
    [InlineData("Shift+A")]
    [InlineData("Ctrl+C")]
    [InlineData("Ctrl+V")]
    [InlineData("Ctrl+Alt+Q")] // AltGr+Q types @ on the Turkish layout
    [InlineData("Alt+F4")]
    [InlineData("Ctrl+Left")]
    [InlineData("Ctrl+Return")]
    public void Assign_RejectsGesturesNeededForTypingOrWindows(string gesture) =>
        Assert.NotNull(new ShortcutMap().TryAssign("open-settings", Gesture(gesture)));

    [Fact]
    public void ChangesRoundTrip_AndReservedDefaultStaysTaken()
    {
        var map = new ShortcutMap();
        Assert.Null(map.TryAssign("new-note", Gesture("F7")));
        map.Clear("italic");
        Assert.Null(map.TryAssign("open-settings", Gesture("Ctrl+N")));

        var loaded = new ShortcutMap();
        loaded.Load(map.Serialize());

        Assert.Equal("new-note", loaded.Find(Gesture("F7"), ShortcutScope.App));
        Assert.Equal("open-settings", loaded.Find(Gesture("Ctrl+N"), ShortcutScope.App));
        Assert.Equal(string.Empty, loaded.GetLabel("italic"));
        Assert.Contains("Ayarlar", loaded.TryReset("new-note")); // its default now belongs to "open-settings"
    }

    [Theory]
    [InlineData("bozuk")]
    [InlineData("[1,2]")]
    [InlineData("{\"new-note\":\"Ctrl+C\",\"yok\":\"F5\",\"bold\":null}")]
    public void InvalidStoredData_NeverBreaksLoading(string json)
    {
        var map = new ShortcutMap();
        map.Load(json);
        Assert.Equal("Ctrl + K", map.GetLabel("command-palette"));
        Assert.Equal("Ctrl + B", map.GetLabel("bold"));
    }
}

[Collection("WpfUi")]
public sealed class ShortcutAndLayoutTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;
    private readonly SettingsRepository _settingsRepo;
    private readonly AutoSaveService _autoSave = new(10_000);

    public ShortcutAndLayoutTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumLayout_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "notum.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: true);
        _settingsRepo = new SettingsRepository(_factory);
    }

    public void Dispose()
    {
        _autoSave.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private MainViewModel CreateMainViewModel()
    {
        var tags = new TagRepository(_factory);
        var notes = new NoteRepository(_factory, tags);
        var notebooks = new NotebookRepository(_factory);
        var reminders = new ReminderRepository(_factory);
        var attachments = new AttachmentRepository(_factory);
        return new MainViewModel(
            notes, notebooks, tags, reminders, attachments, _settingsRepo, new ThemeRepository(_factory), _autoSave,
            new AttachmentService(_factory, attachments), new ExportService(notes, notebooks, tags, reminders, _settingsRepo));
    }

    private SettingsViewModel CreateSettingsViewModel(MainViewModel vm) => new(
        _settingsRepo, vm.ThemeRepository, vm.NotebookRepository, vm.TagRepository, _factory.DatabasePath, vm.LoadSettingsAsync);

    private MainWindow ShowOffScreen(MainViewModel vm)
    {
        var window = new MainWindow(vm, _settingsRepo, _factory.DatabasePath)
        {
            Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        window.Show();
        return window;
    }

    private static KeyEventArgs PreviewKey(Visual target, Key key) =>
        new(Keyboard.PrimaryDevice, (HwndSource)PresentationSource.FromVisual(target)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    [Fact]
    public Task Settings_OfferTheStartupButton_OnlyWhenItIsNeeded() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new WpfUiVerificationTests.BindingErrorCapture();
        using var vm = CreateMainViewModel();
        await vm.InitializeAsync();
        var settings = CreateSettingsViewModel(vm);
        var dialog = new SettingsDialog(settings)
        {
            Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        try
        {
            await settings.InitializeAsync();
            dialog.Show();
            dialog.UpdateLayout();
            var button = Descendants<Button>(dialog).Single(b => b.Content as string == "Başlangıca ekle");
            Assert.False(button.IsVisible);

            settings.IsManualStartupAddOffered = true;
            dialog.UpdateLayout();
            Assert.True(button.IsVisible);
            Assert.Same(settings.AddToStartupByHandCommand, button.Command);
        }
        finally
        {
            dialog.Close();
        }
    });

    [Fact]
    public Task RecordingInSettings_ChangesTheKeyTheMainWindowReactsTo() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new WpfUiVerificationTests.BindingErrorCapture();
        using var vm = CreateMainViewModel();
        await vm.InitializeAsync();
        var window = ShowOffScreen(vm);
        var settings = CreateSettingsViewModel(vm);
        var dialog = new SettingsDialog(settings)
        {
            Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        try
        {
            await settings.InitializeAsync();
            settings.SelectedTabIndex = 6;
            dialog.Show();
            dialog.UpdateLayout();
            var item = settings.ShortcutGroups.SelectMany(g => g.Items).Single(i => i.Id == "nav-favorites");

            settings.RecordShortcutCommand.Execute(item);
            var escape = PreviewKey(dialog, Key.Escape);
            dialog.RaiseEvent(escape);
            Assert.True(escape.Handled); // Esc cancels recording instead of closing the dialog
            Assert.False(item.IsRecording);

            settings.RecordShortcutCommand.Execute(item);
            dialog.RaiseEvent(PreviewKey(dialog, Key.F7));
            for (int i = 0; i < 40 && vm.Shortcuts.GetLabel("nav-favorites") != "F7"; i++) await Task.Delay(25);

            Assert.Equal("F7", item.GestureText);
            Assert.True(item.IsModified);
            Assert.Equal("F7", vm.Shortcuts.Labels["nav-favorites"]);

            var pressed = PreviewKey(window, Key.F7);
            window.RaiseEvent(pressed);
            Assert.True(pressed.Handled);
            Assert.Equal(NavigationFilter.Favorites, vm.Sidebar.ActiveFilter);

            await settings.ResetShortcutCommand.ExecuteAsync(item);
            Assert.Equal("Ctrl + 3", vm.Shortcuts.Labels["nav-favorites"]);
            Assert.False(item.IsModified);
            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            dialog.Close();
            window.Close();
        }
    });

    [Fact]
    public Task AppShortcuts_ActOnOpenNote_ButNotWhenDashboardIsCovered() => WpfTestHost.RunAsync(async () =>
    {
        using var vm = CreateMainViewModel();
        await vm.InitializeAsync();
        var note = vm.Workspace.Notes.First(n => !n.IsLocked);
        await vm.OpenNoteByIdAsync(note.Id);
        bool pinned = vm.Workspace.Editor.IsPinned;

        await vm.ExecuteShortcutAsync("note-pin");
        Assert.Equal(!pinned, vm.Workspace.Editor.IsPinned);

        await vm.ExecuteShortcutAsync("nav-calendar");
        for (int i = 0; i < 40 && !vm.IsCalendarViewOpen; i++) await Task.Delay(25);
        await vm.ExecuteShortcutAsync("note-pin"); // the note is hidden behind the calendar
        Assert.Equal(!pinned, vm.Workspace.Editor.IsPinned);
    });

    [Fact]
    public async Task JsonBackup_CarriesShortcuts_AndSanitizesInvalidOnes()
    {
        var export = new ExportService(
            new NoteRepository(_factory), new NotebookRepository(_factory), new TagRepository(_factory), new ReminderRepository(_factory), _settingsRepo);
        var path = Path.Combine(_tempDir, "yedek.json");
        await _settingsRepo.SetAsync(ShortcutMap.SettingKey, "{\"new-note\":\"F7\",\"bold\":\"Ctrl+C\"}");
        await export.ExportJsonAsync(path);
        await _settingsRepo.SetAsync(ShortcutMap.SettingKey, "{}");

        await export.ImportJsonBackupAsync(path);

        var map = new ShortcutMap();
        map.Load(await _settingsRepo.GetAsync(ShortcutMap.SettingKey));
        Assert.Equal("F7", map.GetLabel("new-note"));
        Assert.NotEqual("Ctrl + C", map.GetLabel("bold"));
    }

    [Fact]
    public Task EditorAtMinimumWindowSize_KeepsToolbarInTwoRows_AndRoomForText() => WpfTestHost.RunAsync(async () =>
    {
        using var vm = CreateMainViewModel();
        await vm.InitializeAsync();
        var window = ShowOffScreen(vm);
        try
        {
            var notes = new NoteRepository(_factory);
            var tags = new TagRepository(_factory);
            var note = await notes.CreateAsync(
                "Oldukça uzun bir not başlığı: üç aylık ürün planlama toplantısı ve sonraki adımlar listesi",
                "Metin\n- [ ] bir\n- [ ] iki\n- [ ] üç\n[[Bağlantı]]");
            foreach (var tag in new[] { "toplantı", "ürün-planlama", "önemli", "2026-hedefleri", "çok-uzun-etiket-adı-denemesi" })
            {
                await tags.AddTagToNoteAsync(note.Id, tag);
            }
            await vm.OpenNoteByIdAsync(note.Id);
            await Task.Delay(80);
            window.UpdateWindowSizeConstraints();
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            vm.Workspace.Editor.OpenFind(showReplace: true);
            window.UpdateLayout();

            var editor = Descendants<NoteEditorView>(window).Single();
            var textBox = (NoteTextEditor)editor.FindName("EditorTextBox");
            Assert.True(textBox.ActualHeight >= 130, $"Metin alanı {textBox.ActualHeight:F0} px kaldı.");

            var bar = (Border)editor.FindName("ToolbarBorder");
            var toolbar = Descendants<Button>(bar).Where(b => b.IsVisible).ToList();
            Assert.True(toolbar.Count >= 24, $"Araç çubuğunda yalnızca {toolbar.Count} düğme var.");
            Assert.All(toolbar, b =>
            {
                double left = b.TranslatePoint(default, bar).X, top = b.TranslatePoint(default, bar).Y;
                Assert.True(top >= 0 && top + b.ActualHeight <= bar.ActualHeight + 0.5, "Araç çubuğu üçüncü satıra taştı.");
                Assert.True(left >= 0 && left + b.ActualWidth <= bar.ActualWidth + 0.5, $"{System.Windows.Automation.AutomationProperties.GetName(b)} düğmesi taştı.");
            });
            var rows = toolbar.GroupBy(b => b.TranslatePoint(default, bar).Y > bar.ActualHeight / 2 - 4).ToList();
            Assert.Equal(2, rows.Count);
            Assert.All(rows, row =>
            {
                var edges = row.Select(b => (Left: b.TranslatePoint(default, bar).X, b.ActualWidth)).OrderBy(b => b.Left).ToList();
                Assert.All(edges.Zip(edges.Skip(1)), pair => Assert.True(pair.First.Left + pair.First.ActualWidth <= pair.Second.Left + 0.5, "Düğmeler üst üste bindi."));
            });
        }
        finally
        {
            window.Close();
        }
    });

    [Theory]
    [InlineData("SplitEditor")]
    [InlineData("Card")]
    public Task NoteCards_NeverExceedTheList_WhenItSuddenlyShrinks(string viewMode) => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new WpfUiVerificationTests.BindingErrorCapture();
        var notes = new NoteRepository(_factory);
        for (int i = 0; i < 40; i++) await notes.CreateAsync($"Uzun başlıklı deneme notu {i}", "- [ ] bir\n- [x] iki");
        using var vm = CreateMainViewModel();
        await vm.InitializeAsync();
        var window = ShowOffScreen(vm);
        try
        {
            window.Width = 1080;
            window.Height = 720;
            await vm.Workspace.SwitchViewModeCommand.ExecuteAsync(viewMode);
            if (viewMode == "Card") vm.Workspace.IsEditorOpen = false;
            window.UpdateLayout();
            var view = window.WorkspaceView;
            var list = (ListBox)view.FindName(viewMode == "Card" ? "CardGridListBox" : "SplitListBox");

            // The panel keeps measuring off-screen items in the background; shrinking the list
            // while that is pending is what used to leave the cards at their old, wider size.
            var scroll = Descendants<ScrollViewer>(list).First();
            foreach (int pause in new[] { 50, 20, 50, 80 })
            {
                scroll.ScrollToEnd();
                await Task.Delay(50);
                scroll.ScrollToTop();
                await Task.Delay(50);
                if (viewMode == "Card") view.Width = 1000;
                view.SetSavedSplitListWidth(345);
                await Task.Delay(pause);
                if (viewMode == "Card") view.Width = 790;
                view.SetSavedSplitListWidth(235);
                await Task.Delay(250);

                double available = Descendants<ScrollContentPresenter>(list).First().ActualWidth;
                var cards = Descendants<NoteCard>(list).Where(c => c.IsVisible).ToList();
                Assert.NotEmpty(cards);
                Assert.All(cards, card =>
                {
                    double right = card.TranslatePoint(new Point(card.ActualWidth, 0), list).X;
                    Assert.True(right <= available + 1, $"{pause} ms: kart {right:F0} px'e uzanıyor, liste {available:F0} px.");
                });
            }
            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task DetailsStrip_HasOneScrollBar_AndNeverCutsARowAtItsBottomEdge() => WpfTestHost.RunAsync(async () =>
    {
        using var vm = CreateMainViewModel();
        await vm.InitializeAsync();
        var window = ShowOffScreen(vm);
        try
        {
            var note = await new NoteRepository(_factory).CreateAsync(
                "Şerit", string.Join("\n", Enumerable.Range(1, 24).Select(i => $"[[Bağlı olduğu uzun not başlığı {i}]]")));
            await new ReminderRepository(_factory).CreateAsync(note.Id, "Hatırlatıcı", DateTime.Now.AddDays(1));
            await vm.OpenNoteByIdAsync(note.Id);
            var editor = Descendants<NoteEditorView>(window).Single();
            var strip = (ScrollViewer)editor.FindName("NoteDetailsScrollViewer");

            for (double height = 700; height <= 760; height += 7)
            {
                window.WorkspaceView.Height = height - 60;
                await Task.Delay(40);
                window.UpdateLayout();

                Assert.True(strip.ScrollableHeight > 0);
                Assert.True(strip.ActualHeight >= editor.ActualHeight * 0.26 - 40, $"{height}: şerit gereksiz yere {strip.ActualHeight:F0} px'e indi.");
                Assert.Empty(Descendants<ScrollViewer>(strip));
                Assert.All(Descendants<CheckBox>(strip), box =>
                {
                    double top = box.TranslatePoint(default, strip).Y;
                    Assert.False(top < strip.ActualHeight - 0.5 && top + box.ActualHeight > strip.ActualHeight + 0.5,
                        $"{height}: satır {top:F0}-{top + box.ActualHeight:F0} px, şerit {strip.ActualHeight:F0} px.");
                });
            }
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task SettingsBackground_IsNearlyOpaque_InEveryTheme() => WpfTestHost.RunAsync(async () =>
    {
        var themes = await new ThemeRepository(_factory).GetAllAsync();
        try
        {
            foreach (var theme in themes)
            {
                ThemeService.ApplyTheme(theme);
                Assert.Equal(0xF7, ((SolidColorBrush)Application.Current.Resources["BgDialogBrush"]).Color.A);
            }
        }
        finally
        {
            ThemeService.ApplyTheme(themes[0]);
        }
    });

    [Theory]
    [InlineData("SplitEditor")]
    [InlineData("Card")]
    public Task BackToNotesLink_KeepsTheChosenView(string viewMode) => WpfTestHost.RunAsync(async () =>
    {
        using var vm = CreateMainViewModel();
        await vm.InitializeAsync();
        await vm.Workspace.SwitchViewModeCommand.ExecuteAsync(viewMode);
        var note = vm.Workspace.Notes[1];
        await vm.OpenNoteByIdAsync(note.Id);
        vm.Workspace.Editor.Title = "Listeye dönmeden önce yazıldı";

        await vm.Workspace.Editor.CloseEditorCommand.ExecuteAsync(null);
        await Task.Delay(100);

        Assert.Equal(viewMode, vm.Workspace.ViewMode.ToString());
        Assert.True(vm.Workspace.ShowListPane);
        Assert.Null(vm.Workspace.SelectedNote);
        if (viewMode == "SplitEditor") Assert.False(vm.Workspace.Editor.HasNote);
        Assert.Equal("Listeye dönmeden önce yazıldı", (await new NoteRepository(_factory).GetByIdAsync(note.Id))!.Title);

        vm.Workspace.OpenNoteCommand.Execute(vm.Workspace.PagedNotes[0]);
        await Task.Delay(100);
        Assert.True(vm.Workspace.Editor.HasNote);
    });

    [Theory]
    [InlineData("SplitEditor")]
    [InlineData("Card")]
    public Task CardMenu_PinsCopiesAndDeletes(string viewMode) => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new WpfUiVerificationTests.BindingErrorCapture();
        var notes = new NoteRepository(_factory);
        var target = await notes.CreateAsync("Menü denemesi", "gövde metni");
        using var vm = CreateMainViewModel();
        await vm.InitializeAsync();
        var window = ShowOffScreen(vm);
        try
        {
            await vm.Workspace.SwitchViewModeCommand.ExecuteAsync(viewMode);

            async Task ClickAsync(string item, string? expectedHeader = null)
            {
                await Task.Delay(100);
                window.UpdateLayout();
                var card = Descendants<NoteCard>(window).First(c => c.IsVisible && (c.DataContext as Note)?.Id == target.Id);
                card.ContextMenu!.PlacementTarget = card;
                card.ContextMenu.IsOpen = true;
                await Task.Delay(100);
                var menuItem = (MenuItem)card.FindName(item);
                if (expectedHeader is not null) Assert.Equal(expectedHeader, menuItem.Header);
                menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                card.ContextMenu.IsOpen = false;
                await Task.Delay(200);
            }

            await ClickAsync("PinMenuItem", "Sabitle");
            Assert.True((await notes.GetByIdAsync(target.Id))!.IsPinned);
            await ClickAsync("PinMenuItem", "Sabitlemeyi Kaldır");
            Assert.False((await notes.GetByIdAsync(target.Id))!.IsPinned);

            await ClickAsync("DuplicateMenuItem");
            var copy = Assert.Single(vm.Workspace.Notes, n => n.Title == "Menü denemesi (Kopya)");
            Assert.Equal("gövde metni", (await notes.GetByIdAsync(copy.Id))!.Content);
            Assert.Contains(vm.Workspace.PagedNotes, n => n.Id == copy.Id);

            // Deleting the note that is open must also take it out of the editor.
            if (viewMode == "SplitEditor") await vm.OpenNoteByIdAsync(target.Id);
            await ClickAsync("DeleteMenuItem");
            Assert.True((await notes.GetByIdAsync(target.Id))!.IsDeleted);
            Assert.DoesNotContain(vm.Workspace.Notes, n => n.Id == target.Id);
            Assert.NotEqual(target.Id, vm.Workspace.Editor.CurrentNote?.Id);
            Assert.Contains(vm.Workspace.Notes, n => n.Id == copy.Id);
            // WPF's stock ComboBoxItem style logs this while the folder picker is refilled; it is unrelated to the menu.
            Assert.DoesNotContain(bindingGate.Errors, e => !e.Contains("target element is 'ComboBoxItem'"));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task CopyingALockedNoteFromTheList_KeepsItEncrypted() => WpfTestHost.RunAsync(async () =>
    {
        var notes = new NoteRepository(_factory);
        var locked = await notes.CreateAsync("Kasa", "gizli içerik");
        await notes.LockNoteAsync(locked.Id, "ENCv2:deneme", "tuz", "ozet");
        using var vm = CreateMainViewModel();
        await vm.InitializeAsync();

        await vm.DuplicateNoteFromListAsync(locked.Id);

        var copy = await notes.GetByIdAsync(Assert.Single(vm.Workspace.Notes, n => n.Title == "Kasa (Kopya)").Id);
        Assert.True(copy!.IsLocked);
        Assert.Equal("ENCv2:deneme", copy.Content);
        Assert.DoesNotContain("gizli", copy.Excerpt);
    });

    [Fact]
    public Task NoteList_ShowsSixNotesPerPage_AndKeepsThePageSensible() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new WpfUiVerificationTests.BindingErrorCapture();
        var notes = new NoteRepository(_factory);
        using var vm = CreateMainViewModel();
        await vm.InitializeAsync();
        var ws = vm.Workspace;
        Assert.False(ws.HasMultiplePages); // the six sample notes fit on one page

        for (int i = 0; i < 67; i++) await notes.CreateAsync($"Sayfa denemesi {i}", "");
        await vm.RefreshAllAsync(reloadEditor: false); // 73 notes
        var window = ShowOffScreen(vm);
        try
        {
            window.Width = 1080;
            window.Height = 720;
            window.WorkspaceView.SetSavedSplitListWidth(235);
            await Task.Delay(100);
            window.UpdateLayout();
            var pager = (StackPanel)window.WorkspaceView.FindName("NotePager");
            ws.GoToPageCommand.Execute(1);

            Assert.Equal(13, ws.PageCount);
            var seen = new List<long>();
            for (int page = 1; page <= 13; page++)
            {
                Assert.Equal(page, ws.CurrentPage);
                Assert.Equal(page == 13 ? 1 : 6, ws.PagedNotes.Count);
                Assert.Equal(5, ws.PageItems.Count);
                Assert.Equal(page, Assert.Single(ws.PageItems, p => p.IsCurrent).Number);
                seen.AddRange(ws.PagedNotes.Select(n => n.Id));

                window.UpdateLayout();
                Assert.True(pager.IsVisible);
                Assert.True(pager.DesiredSize.Width <= ((FrameworkElement)pager.Parent).ActualWidth + 0.5, $"Sayfa {page}: çubuk {pager.DesiredSize.Width:F0} px.");
                Assert.Equal(page < 13, ws.NextPageCommand.CanExecute(null));
                if (page < 13) ws.NextPageCommand.Execute(null);
            }
            Assert.Equal(ws.Notes.Select(n => n.Id), seen);

            // The numbered buttons really work.
            window.UpdateLayout();
            var first = Descendants<Button>(pager).Single(b => b.CommandParameter is 1);
            Assert.True(first.IsEnabled);
            first.Command.Execute(first.CommandParameter);
            Assert.Equal(1, ws.CurrentPage);

            // Emptying the last page falls back to the one before it.
            ws.GoToPageCommand.Execute(13);
            await vm.DeleteNoteFromListAsync(ws.PagedNotes[0].Id);
            Assert.Equal(12, ws.CurrentPage);
            Assert.Equal(12, ws.PageCount);

            // A refresh keeps the page, opening a note turns to it, a new filter starts over.
            await vm.RefreshAllAsync(reloadEditor: false);
            Assert.Equal(12, ws.CurrentPage);
            await vm.OpenNoteByIdAsync(ws.Notes[20].Id);
            Assert.Equal(4, ws.CurrentPage);
            vm.StatsHeader.SetSortOption(NoteSortOption.TitleAsc);
            await vm.RefreshNotesListAsync();
            Assert.Equal(1, ws.CurrentPage);

            // Bulk selection still covers every page.
            ws.SelectAllNotesForBulk();
            Assert.Equal(72, ws.BulkSelectedCount);
            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            window.Close();
        }
    });
}
