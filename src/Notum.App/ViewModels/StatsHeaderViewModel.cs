using CommunityToolkit.Mvvm.ComponentModel;
using Notum.App.Models;

namespace Notum.App.ViewModels;

public record SortOptionItem(NoteSortOption Option, string Label)
{
    public override string ToString() => Label;
}

public partial class StatsHeaderViewModel : ObservableObject
{
    [ObservableProperty] private string _viewTitle = L.T("Tüm Notlar");
    [ObservableProperty] private string _syncSubtitle = L.T("Yerel SQLite veritabanı • Otomatik kayıt aktif");
    [ObservableProperty] private bool _showSortPicker = true;
    [ObservableProperty] private SortOptionItem _selectedSortItem;

    public IReadOnlyList<SortOptionItem> SortOptions { get; } =
    [
        new(NoteSortOption.LastModifiedDesc, L.T("Son Düzenlenen ↓")),
        new(NoteSortOption.TitleAsc, "A-Z"),
        new(NoteSortOption.CreatedDesc, L.T("Oluşturma Tarihi"))
    ];

    public event EventHandler<NoteSortOption>? SortChanged;

    public StatsHeaderViewModel()
    {
        _selectedSortItem = SortOptions[0];
    }

    partial void OnSelectedSortItemChanged(SortOptionItem value)
    {
        if (value is not null)
        {
            SortChanged?.Invoke(this, value.Option);
        }
    }

    public void SetSortOption(NoteSortOption option)
    {
        var match = SortOptions.FirstOrDefault(s => s.Option == option);
        if (match is not null)
        {
            SelectedSortItem = match;
        }
    }

    public void UpdateHeader(NavigationFilter filter, Notebook? notebook)
    {
        ShowSortPicker = filter != NavigationFilter.Calendar;
        ViewTitle = filter switch
        {
            NavigationFilter.AllNotes => L.T("Tüm Notlar"),
            NavigationFilter.Pinned => "Sabitlenenler",
            NavigationFilter.Favorites => L.T("Favoriler"),
            NavigationFilter.WithReminders => L.T("Hatırlatıcılı Notlar"),
            NavigationFilter.ArchiveTrash => L.T("Arşiv & Çöp Kutusu"),
            NavigationFilter.Calendar => L.T("Takvim & Ajanda"),
            NavigationFilter.Notebook when notebook is not null => notebook.Name,
            _ => L.T("Notlar")
        };
    }

    public void UpdateSyncTime(DateTime? lastSavedAt)
    {
        SyncSubtitle = lastSavedAt.HasValue
            ? L.F($"Son kayıt: {lastSavedAt.Value:HH:mm:ss} • SQLite yerel senkronizasyon")
            : L.T("Yerel SQLite veritabanı • Otomatik kayıt aktif");
    }
}
