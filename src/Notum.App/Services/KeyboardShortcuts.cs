using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Data;
using System.Windows.Input;

namespace Notum.App.Services;

/// <summary><see cref="App"/>: ana pencerenin her yerinde; <see cref="Editor"/>: yalnızca not metni odaktayken çalışır.</summary>
public enum ShortcutScope
{
    App,
    Editor
}

public sealed record ShortcutDefinition(string Id, string Category, string Name, string DefaultGesture = "", ShortcutScope Scope = ShortcutScope.App);

/// <summary>Bir tuş bileşimi. Depolama biçimi klavye düzeninden bağımsızdır (ör. <c>Ctrl+Shift+K</c>).</summary>
public readonly record struct ShortcutGesture(ModifierKeys Modifiers, Key Key)
{
    public static ShortcutGesture FromKeyEvent(KeyEventArgs e)
    {
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key
        };
        return new ShortcutGesture(e.KeyboardDevice.Modifiers, key);
    }

    public bool IsModifierOnly => Key is Key.None
        or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
        or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;

    public static bool TryParse(string? text, out ShortcutGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = ModifierKeys.None;
        foreach (var part in parts[..^1])
        {
            switch (part)
            {
                case "Ctrl": modifiers |= ModifierKeys.Control; break;
                case "Alt": modifiers |= ModifierKeys.Alt; break;
                case "Shift": modifiers |= ModifierKeys.Shift; break;
                default: return false;
            }
        }

        if (!Enum.TryParse<Key>(parts[^1], out var key) || !Enum.IsDefined(key)) return false;
        gesture = new ShortcutGesture(modifiers, key);
        return true;
    }

    public string ToStorageString() => Join("+", Key.ToString());

    public string ToDisplayString() => Join(" + ", KeyDisplayName(Key));

    private string Join(string separator, string keyName)
    {
        var parts = new List<string>(4);
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        parts.Add(keyName);
        return string.Join(separator, parts);
    }

    /// <summary>Bileşim kısayol olarak kullanılamıyorsa kullanıcıya gösterilecek nedeni, kullanılabiliyorsa <c>null</c> döndürür.</summary>
    public string? GetValidationError()
    {
        bool isFunctionKey = Key is >= Key.F1 and <= Key.F12;
        bool isNumPad = Key is >= Key.NumPad0 and <= Key.NumPad9;
        bool isCharacterKey = Key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 || isNumPad || IsOemKey(Key);

        if (Modifiers.HasFlag(ModifierKeys.Windows)) return L.T("Windows tuşlu bileşimler işletim sistemine ayrılmıştır.");
        if (!isFunctionKey && !isCharacterKey) return L.T("Kısayol bir harf, rakam, noktalama veya F1–F12 tuşu içermelidir.");

        // AltGr is reported as Ctrl+Alt, so such a shortcut would block typing characters like @ and €.
        if (Modifiers.HasFlag(ModifierKeys.Control | ModifierKeys.Alt)) return L.T("Ctrl + Alt bileşimleri AltGr ile yazılan karakterlerle çakışır.");
        if (isCharacterKey && (Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0) return L.T("Harf ve rakamlar için Ctrl veya Alt tuşunu da kullanın.");

        bool isReserved = (Modifiers, Key) is
            (ModifierKeys.Control, Key.A or Key.C or Key.V or Key.X or Key.Y or Key.Z)
            or (ModifierKeys.Alt, Key.F4)
            or (ModifierKeys.None or ModifierKeys.Shift, Key.F10)
            || (isNumPad && Modifiers.HasFlag(ModifierKeys.Alt));
        return isReserved ? L.F($"{ToDisplayString()} Windows veya metin düzenleme için ayrılmıştır.") : null;
    }

    private static bool IsOemKey(Key key) => key is >= Key.Oem1 and <= Key.Oem3 or >= Key.Oem4 and <= Key.Oem8 or Key.Oem102;

    private static string KeyDisplayName(Key key)
    {
        if (key is >= Key.D0 and <= Key.D9) return ((int)(key - Key.D0)).ToString();
        if (key is >= Key.NumPad0 and <= Key.NumPad9) return $"Num {(int)(key - Key.NumPad0)}";
        if (IsOemKey(key))
        {
            // The printed character depends on the keyboard layout; the high bit only marks dead keys.
            char c = (char)(MapVirtualKeyW((uint)KeyInterop.VirtualKeyFromKey(key), 2) & 0xFFFF);
            if (c > ' ') return c.ToString();
        }
        return key.ToString();
    }

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyW(uint uCode, uint uMapType);
}

/// <summary>Uygulama kısayollarının geçerli atamaları. Yalnızca varsayılandan farklı olanlar saklanır.</summary>
public sealed class ShortcutMap
{
    public const string SettingKey = "KeyboardShortcuts";

    public static IReadOnlyList<ShortcutDefinition> Definitions { get; } =
    [
        new("new-note", L.T("Genel"), L.T("Yeni Not"), "Ctrl+N"),
        new("command-palette", L.T("Genel"), L.T("Hızlı Arama"), "Ctrl+K"),
        new("save-note", L.T("Genel"), L.T("Notu Şimdi Kaydet"), "Ctrl+S"),
        new("from-template", L.T("Genel"), L.T("Şablondan Yeni Not")),
        new("notifications", L.T("Genel"), L.T("Hatırlatıcı Bildirimleri")),
        new("open-settings", L.T("Genel"), L.T("Ayarlar")),
        new("next-theme", L.T("Genel"), L.T("Sonraki Temaya Geç")),
        new("lock-dashboard", L.T("Genel"), L.T("Dashboard'ı Kilitle")),

        new("nav-all", L.T("Görünüm"), L.T("Tüm Notlar"), "Ctrl+D1"),
        new("nav-pinned", L.T("Görünüm"), L.T("Sabitlenenler"), "Ctrl+D2"),
        new("nav-favorites", L.T("Görünüm"), L.T("Favoriler"), "Ctrl+D3"),
        new("nav-reminders", L.T("Görünüm"), L.T("Hatırlatıcılı Notlar"), "Ctrl+D4"),
        new("nav-calendar", L.T("Görünüm"), L.T("Takvim & Ajanda"), "Ctrl+D5"),
        new("nav-archive", L.T("Görünüm"), L.T("Arşiv / Çöp Kutusu"), "Ctrl+D6"),
        new("view-card", L.T("Görünüm"), L.T("Kart Görünümü")),
        new("view-split", L.T("Görünüm"), L.T("Önizlemeli Görünüm")),

        new("note-pin", L.T("Açık Not"), L.T("Sabitle")),
        new("note-favorite", L.T("Açık Not"), L.T("Favorilere Ekle")),
        new("note-reminder", L.T("Açık Not"), L.T("Hatırlatıcı / Alarm Ekle")),
        new("note-archive", L.T("Açık Not"), L.T("Arşivle / Arşivden Çıkar")),
        new("note-duplicate", L.T("Açık Not"), L.T("Notu Çoğalt")),
        new("note-lock", L.T("Açık Not"), L.T("Notu Kilitle / Kilidi Kaldır")),
        new("note-print", L.T("Açık Not"), L.T("Yazdır"), "Ctrl+P"),

        new("find", L.T("Editör"), L.T("Not İçi Bul"), "Ctrl+F", ShortcutScope.Editor),
        new("replace", L.T("Editör"), L.T("Bul ve Değiştir"), "Ctrl+H", ShortcutScope.Editor),
        new("bold", L.T("Editör"), L.T("Kalın"), "Ctrl+B", ShortcutScope.Editor),
        new("italic", L.T("Editör"), L.T("İtalik"), "Ctrl+I", ShortcutScope.Editor),
        new("underline", L.T("Editör"), L.T("Altı Çizili"), "Ctrl+U", ShortcutScope.Editor),
        new("strike", L.T("Editör"), L.T("Üstü Çizili"), "Ctrl+Shift+X", ShortcutScope.Editor),
        new("clear-format", L.T("Editör"), L.T("Biçimi Temizle"), Scope: ShortcutScope.Editor),
        new("paste-plain", L.T("Editör"), L.T("Düz Metin Olarak Yapıştır"), "Ctrl+Shift+V", ShortcutScope.Editor),
        new("insert-link", L.T("Editör"), L.T("Bağlantı Ekle"), Scope: ShortcutScope.Editor),
        new("heading-1", L.T("Editör"), L.T("Başlık 1"), Scope: ShortcutScope.Editor),
        new("heading-2", L.T("Editör"), L.T("Başlık 2"), Scope: ShortcutScope.Editor),
        new("list", L.T("Editör"), L.T("Madde Listesi"), Scope: ShortcutScope.Editor),
        new("numbered-list", L.T("Editör"), L.T("Numaralı Liste"), Scope: ShortcutScope.Editor),
        new("checklist", L.T("Editör"), L.T("Kontrol Listesi"), "Ctrl+Shift+L", ShortcutScope.Editor),
        new("code", L.T("Editör"), L.T("Kod"), "Ctrl+Shift+K", ShortcutScope.Editor),
        new("quote", L.T("Editör"), L.T("Alıntı"), Scope: ShortcutScope.Editor)
    ];

    private Dictionary<string, ShortcutGesture> _assigned = [];

    public ShortcutMap()
    {
        Labels = new ShortcutTexts(GetLabel);
        Tooltips = new ShortcutTexts(id => GetLabel(id) is { Length: > 0 } label ? $"{Definition(id).Name} ({label})" : Definition(id).Name);
        Load(null);
    }

    /// <summary>XAML için: <c>{Binding Shortcuts.Labels[new-note]}</c> → "Ctrl + N" (atanmamışsa boş).</summary>
    public ShortcutTexts Labels { get; }

    /// <summary>XAML için: <c>{Binding Shortcuts.Tooltips[bold]}</c> → "Kalın (Ctrl + B)".</summary>
    public ShortcutTexts Tooltips { get; }

    private static ShortcutDefinition Definition(string id) => Definitions.First(d => d.Id == id);

    public string GetLabel(string id) => _assigned.TryGetValue(id, out var gesture) ? gesture.ToDisplayString() : string.Empty;

    public bool IsDefault(string id) =>
        (_assigned.TryGetValue(id, out var gesture) ? gesture.ToStorageString() : string.Empty) == Definition(id).DefaultGesture;

    public string? Find(ShortcutGesture gesture, ShortcutScope scope)
    {
        foreach (var (id, assigned) in _assigned)
        {
            if (assigned == gesture && Definition(id).Scope == scope) return id;
        }
        return null;
    }

    /// <summary>Kısayolu atar. Bileşim geçersizse veya başka bir eylemde kullanılıyorsa değişiklik yapmaz ve nedenini döndürür.</summary>
    public string? TryAssign(string id, ShortcutGesture gesture)
    {
        if (gesture.GetValidationError() is { } error) return error;
        var owner = _assigned.FirstOrDefault(a => a.Value == gesture && a.Key != id).Key;
        if (owner is not null)
        {
            return L.F($"{gesture.ToDisplayString()} zaten \"{Definition(owner).Name}\" için kullanılıyor. Önce o kısayolu değiştirin.");
        }
        _assigned[id] = gesture;
        NotifyChanged();
        return null;
    }

    public string? TryReset(string id)
    {
        if (ShortcutGesture.TryParse(Definition(id).DefaultGesture, out var gesture)) return TryAssign(id, gesture);
        Clear(id);
        return null;
    }

    public void Clear(string id)
    {
        _assigned.Remove(id);
        NotifyChanged();
    }

    /// <summary>Kaydedilmiş ayarı yükler; <c>null</c>, bozuk veya çakışan kayıtlarda varsayılanlara döner.</summary>
    public void Load(string? json)
    {
        var overrides = ParseOverrides(json);
        var assigned = new Dictionary<string, ShortcutGesture>();

        // User choices win over defaults, so a default that a later version adds cannot take over a key already in use.
        foreach (var id in overrides.Keys.Concat(Definitions.Select(d => d.Id).Where(id => !overrides.ContainsKey(id))))
        {
            var text = overrides.GetValueOrDefault(id, Definition(id).DefaultGesture);
            if (ShortcutGesture.TryParse(text, out var gesture)
                && gesture.GetValidationError() is null
                && !assigned.ContainsValue(gesture))
            {
                assigned[id] = gesture;
            }
        }
        _assigned = assigned;
        NotifyChanged();
    }

    public string Serialize() => JsonSerializer.Serialize(
        Definitions.Where(d => !IsDefault(d.Id))
            .ToDictionary(d => d.Id, d => _assigned.TryGetValue(d.Id, out var gesture) ? gesture.ToStorageString() : string.Empty));

    private static Dictionary<string, string> ParseOverrides(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return (JsonSerializer.Deserialize<Dictionary<string, string?>>(json) ?? [])
                .Where(o => o.Value is not null && Definitions.Any(d => d.Id == o.Key))
                .ToDictionary(o => o.Key, o => o.Value!);
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private void NotifyChanged()
    {
        Labels.Refresh();
        Tooltips.Refresh();
    }
}

public sealed class ShortcutTexts(Func<string, string> getText) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string this[string id] => getText(id);

    internal void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(Binding.IndexerName));
}
