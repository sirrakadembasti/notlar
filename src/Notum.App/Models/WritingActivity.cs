namespace Notum.App.Models;

public class WritingActivity
{
    public string ActivityDate { get; set; } = string.Empty; // yyyy-MM-dd
    public string DayShortLabel { get; set; } = string.Empty;
    public int WordsWritten { get; set; }
    public int NotesTouched { get; set; }
    public bool IsActive => WordsWritten > 0 || NotesTouched > 0;
    public bool IsToday { get; set; }
}

public class DashboardStats
{
    public int TotalNotes { get; set; }
    public int AddedTodayCount { get; set; }
    public int PinnedCount { get; set; }
    public int UpdatedThisWeekCount { get; set; }
    public int WordsThisWeek { get; set; }
    public int UpcomingRemindersCount { get; set; }
    public int TodayActiveRemindersCount { get; set; }
    public int TodayWordsWritten { get; set; }
    public int TodayNotesTouched { get; set; }
    public int AllNotesCount { get; set; }
    public int FavoritesCount { get; set; }
    public int RemindersNotesCount { get; set; }
    public int ArchiveTrashCount { get; set; }
}
