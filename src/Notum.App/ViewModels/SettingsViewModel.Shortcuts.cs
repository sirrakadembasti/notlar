using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Notum.App.Services;

namespace Notum.App.ViewModels;

public partial class ShortcutItemViewModel(ShortcutDefinition definition) : ObservableObject
{
    public string Id => definition.Id;
    public string Name => definition.Name;

    [ObservableProperty] private string _gestureText = string.Empty;
    [ObservableProperty] private bool _isRecording;
    [ObservableProperty] private bool _hasGesture;
    [ObservableProperty] private bool _isModified;
}

public sealed record ShortcutGroupViewModel(string Name, IReadOnlyList<ShortcutItemViewModel> Items);

public partial class SettingsViewModel
{
    private readonly ShortcutMap _shortcuts = new();

    // --- Tab 7: Kısayollar ---
    public IReadOnlyList<ShortcutGroupViewModel> ShortcutGroups { get; } = ShortcutMap.Definitions
        .GroupBy(d => d.Category)
        .Select(g => new ShortcutGroupViewModel(g.Key, g.Select(d => new ShortcutItemViewModel(d)).ToList()))
        .ToList();

    private IEnumerable<ShortcutItemViewModel> ShortcutItems => ShortcutGroups.SelectMany(g => g.Items);

    public bool IsRecordingShortcut => ShortcutItems.Any(i => i.IsRecording);

    private void LoadShortcuts(string? json)
    {
        _shortcuts.Load(json);
        RefreshShortcutItems();
    }

    private void RefreshShortcutItems()
    {
        foreach (var item in ShortcutItems)
        {
            var label = _shortcuts.GetLabel(item.Id);
            item.HasGesture = label.Length > 0;
            item.IsModified = !_shortcuts.IsDefault(item.Id);
            item.GestureText = item.IsRecording ? L.T("Tuşlara basın…") : item.HasGesture ? label : L.T("Atanmadı");
        }
    }

    partial void OnSelectedTabIndexChanged(int value) => CancelShortcutRecording();

    [RelayCommand]
    private void RecordShortcut(ShortcutItemViewModel item)
    {
        bool start = !item.IsRecording;
        foreach (var other in ShortcutItems) other.IsRecording = false;
        item.IsRecording = start;
        RefreshShortcutItems();
        if (start) SetSuccess(L.F($"\"{item.Name}\" için yeni tuş bileşimine basın. Vazgeçmek için Esc."));
        else StatusMessage = string.Empty;
    }

    public void CancelShortcutRecording()
    {
        if (!IsRecordingShortcut) return;
        foreach (var item in ShortcutItems) item.IsRecording = false;
        RefreshShortcutItems();
        StatusMessage = string.Empty;
    }

    /// <summary>Kayıt modundaki eyleme basılan bileşimi atar. Bileşim uygun değilse uyarır ve kaydı açık tutar.</summary>
    public async Task ApplyRecordedShortcutAsync(ShortcutGesture gesture)
    {
        if (gesture.IsModifierOnly || ShortcutItems.FirstOrDefault(i => i.IsRecording) is not { } item) return;

        if (_shortcuts.TryAssign(item.Id, gesture) is { } error)
        {
            SetError(error);
            return;
        }
        item.IsRecording = false;
        await SaveShortcutsAsync(L.F($"\"{item.Name}\" kısayolu {gesture.ToDisplayString()} olarak kaydedildi."));
    }

    [RelayCommand]
    private async Task ClearShortcutAsync(ShortcutItemViewModel item)
    {
        CancelShortcutRecording();
        _shortcuts.Clear(item.Id);
        await SaveShortcutsAsync(L.F($"\"{item.Name}\" kısayolu kaldırıldı."));
    }

    [RelayCommand]
    private async Task ResetShortcutAsync(ShortcutItemViewModel item)
    {
        CancelShortcutRecording();
        if (_shortcuts.TryReset(item.Id) is { } error)
        {
            SetError(error);
            return;
        }
        await SaveShortcutsAsync(L.F($"\"{item.Name}\" varsayılan kısayoluna döndürüldü."));
    }

    [RelayCommand]
    private async Task ResetAllShortcutsAsync()
    {
        CancelShortcutRecording();
        if (ConfirmAction is not null && !ConfirmAction(L.T("Kısayolları Sıfırla"), L.T("Tüm kısayollar varsayılan tuşlarına dönecek. Devam edilsin mi?"))) return;
        _shortcuts.Load(null);
        await SaveShortcutsAsync(L.T("Tüm kısayollar varsayılana döndürüldü."));
    }

    private async Task SaveShortcutsAsync(string message)
    {
        RefreshShortcutItems();
        await _settingsRepo.SetAsync(ShortcutMap.SettingKey, _shortcuts.Serialize());
        await _onAppDataChanged();
        SetSuccess(message);
    }
}
