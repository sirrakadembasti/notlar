# Notum — Mimari Denetim, Hata Giderme ve Geliştirme Yol Haritası (v2)

> **Tarih:** 18 Aralık 2026  
> **Mevcut Test Baz Çizgisi:** `dotnet test --no-restore --verbosity normal` -> **68 / 68 test başarılı** (`0 Uyarı, 0 Hata`). Faz 1, Faz 2 ve Faz 3 tamamlanmıştır; Faz 4–6 görevleri UI performansı/sanallaştırma, yeni özellik planı ve ek testleri kapsar.  
> **Kapsam:** Bu yol haritası, Notum (.NET 9 WPF + SQLite FTS5) kod tabanının uçtan uca denetimi sonrası tespit edilen kritik/yüksek/orta öncelikli hataları, yapısal-mimari borçları, ölü kod temizliğini ve yeni özellik geliştirme fazlarını içerir.  
> **Kural:** Her görev tamamlanıp ilgili birim/UI testiyle doğrulandığında `[ ]` işareti `[x]` olarak güncellenmelidir.

---

## Genel Durum Özeti

| Faz | Kapsam | Öncelik | Durum |
| :--- | :--- | :--- | :--- |
| **Faz 1** | Kritik & Yüksek UI/İşlevsel Hatalar (`B1–B8`) | Kritik | `[x]` Tamamlandı |
| **Faz 2** | Veri Katmanı, Eşzamanlılık (`AutoSaveService`) & Yedekleme Güvenilirliği (`B9–B14`) | Kritik/Yüksek | `[x]` Tamamlandı |
| **Faz 3** | Mimari İyileştirme, Hata Yönetimi (`async void`) ve Ölü Kod Temizliği (`A1–A5`) | Orta/Yüksek | `[x]` Tamamlandı |
| **Faz 4** | Performans, UI Sanallaştırma, Çoklu Monitör ve Tema/Kontrast Cilası (`U1–U6`) | Orta | `[ ]` Bekliyor |
| **Faz 5** | Yeni Özellik Geliştirmeleri (Markdown Önizleme, Gerçek Bildirimler, Üretkenlik) (`F1–F13`) | Planlı | `[ ]` Bekliyor |
| **Faz 6** | Regresyon Test Paketi ve Final Doğrulama (`dotnet build` & `dotnet test`) | Zorunlu | `[ ]` Bekliyor |

---

## Faz 1: Kritik & Yüksek UI / İşlevsel Hataların Giderilmesi

- [x] **B1 — `SettingsDialog` "Aktif" Tema Rozeti XAML Binding Hatası (`Views/Dialogs/SettingsDialog.xaml` L270-275):**
  - **Sorun:** `Border.Visibility` doğrudan `bool` döndüren `EqualsMultiConverter`'a bağlanmış; bu durum her tema satırında WPF tip dönüştürme hatasına yol açıyor. (Mevcut `MainWindow_SettingsAndReminderDialogs_RenderWithoutBindingErrors` testi yalnızca 0. sekmeyi ölçtüğü için 1. sekmedeki bu hatayı yakalamıyor.)
  - **Çözüm:** `EqualsToVisibilityMultiConverter` ekle (`Converters/ValueConverters.cs` + `App.xaml`) ve `SettingsDialog.xaml` içinde kullan.
- [x] **B2 — `SplitEditor` (Önizlemeli Görünüm) Modunda Arşivle/Sil/Geri Yükle Görünümü Bozuyor (`ViewModels/NoteEditorViewModel.cs` L471-511, `ViewModels/NoteWorkspaceViewModel.cs` L46-54, `ViewModels/MainViewModel.cs` L262-272):**
  - **Sorun:** `Microsoft.Data.Sqlite` senkron tamamladığı için `NoteRemoved` önce `Editor.CurrentNote`'u sıradaki nota geçiriyor; ancak hemen ardından senkron tetiklenen `CloseRequested`, `ViewMode`'u `SplitEditor`'dan `Card`'a çevirip `IsEditorOpen = false` ve `SelectedNote = null` yapıyor. (Mevcut `SplitEditor_MoveToTrash_AdvancesToNextNoteInsteadOfKeepingDeletedNote` testi yalnızca `CurrentNote`'u doğrulayıp `ShowSplitView`/`IsEditorOpen`/`SelectedNote` kontrolü yapmadığı için hatayı kaçırıyor.)
  - **Çözüm:** Arşiv/Sil/Geri Yükle/Kalıcı Sil akışlarında `CloseRequested` yalnızca `SplitEditor` dışındaki (tam editör) modda tetiklensin; `SplitEditor` modunda `MainViewModel.NoteRemoved` görünümü bozmadan sıradaki notu güvenle yüklesin.
- [x] **B3 — Çöp Kutusundaki Notların Salt-Okunur Korumasının Atlanması (`Views/NoteEditorView.xaml` L67-360, L404-499; `Views/NoteEditorView.xaml.cs` L62-116; `ViewModels/NoteEditorViewModel.cs` L347-468):**
  - **Sorun:** `IsDeleted == true` iken yalnızca metin kutuları `IsReadOnly` yapılıyor; klasör seçici, pin, favori, hatırlatıcı, dosya eki, etiketler ve biçimlendirme araç çubuğu (`_vm.Content = updated`) hâlâ çalışıyor ve çöp kutusundaki notu değiştirebiliyor.
  - **Çözüm:** Tüm ilgili ViewModel komutlarının başına `if (IsDeleted) return;` ekle; `OnToolbarInsertRequested` ve `AttachFileButton_OnClick` içinde `IsDeleted` kontrolü yap; XAML'da klasör seçici, araç çubuğu, etiket ekleme/silme, ek silme ve hatırlatıcı düzenleme kontrollerini `IsEditable` ile bağla/gizle.
- [x] **B4 — Yıkıcı İşlemlerde Onay Diyaloğu Eksikliği (`ViewModels/MainViewModel.cs` L238-243, L655-666; `ViewModels/NoteEditorViewModel.cs` L503-511; `ViewModels/SettingsViewModel.cs` L416-424, L478-486):**
  - **Sorun:** "Çöpü Boşalt", "Kalıcı Olarak Sil", "Klasörü Sil" ve "Etiketi Sil" tek tıkla geri dönüşsüz silme yapıyor.
  - **Çözüm:** `MainViewModel` ve `SettingsViewModel` için `ConfirmAction` hook'u (veya özel cam efektli `ConfirmDialog`) ekleyip tüm kalıcı/yıkıcı işlemlerde kullanıcı onayı al.
- [x] **B5 — Ayarlardan Silinen Aktif Klasör/Etiketin Ana Ekranda Hayalet Filtre Bırakması (`ViewModels/MainViewModel.cs` L373-389, `MainWindow.xaml.cs` L81-89):**
  - **Sorun:** Seçili klasör veya aktif etiket `SettingsDialog`'dan silindiğinde ana başlık ve filtre durumu sıfırlanmıyor.
  - **Çözüm:** `RefreshAllAsync` içinde `Sidebar.ActiveFilter == NavigationFilter.Notebook` iken seçili klasör artık mevcut değilse `AllNotes`'a dön; `Workspace.ActiveTagFilter` artık `Tags` listesinde yoksa temizle.
- [x] **B6 — Editör Biçimlendirme Araç Çubuğu `Ctrl+Z` (Geri Al) Yığınını Bozuyor & Kontrol Listesi Şeridi Kırpılıyor (`Views/NoteEditorView.xaml.cs` L62-86, `Views/NoteEditorView.xaml` L400-416):**
  - **Sorun:** `_vm.Content = updated` ataması TextBox'ın yerleşik Undo geçmişini siliyor ve satır başında bile gereksiz `\n` ekliyor. Kontrol listesi şeridi `MaxHeight="90"` içinde `ScrollViewer` olmadığı için 4+ maddeyi kesiyor.
  - **Çözüm:** Metin eklemeyi `EditorTextBox.SelectedText = insertion` (veya `BeginChange`/`EndChange`) üzerinden yap, caret satır başındaysa ekstra `\n` koyma; kontrol listesi şeridine `ScrollViewer` ekle ve başlığı `{ChecklistCompleted}/{ChecklistTotal} tamamlandı` formatında göster.
- [x] **B7 — Yerleşik Temaların Üzerine Yazılabilmesi ve Hex Renk Doğrulama Eksikliği (`ViewModels/SettingsViewModel.cs` L275-363, `Data/ThemeRepository.cs` L77-99):**
  - **Sorun:** `SaveThemeAsync` yerleşik temaların (`IsBuiltIn == 1`) üzerine yazılmasına ve geçersiz hex dizelerinin DB'ye kaydedilmesine izin veriyor; `DeleteThemeAsync` ise fallback olarak sabit `Id = 1` varsayıyor.
  - **Çözüm:** Yerleşik tema düzenlenirken "Kopya Olarak Kaydet" (Clone) akışı sun veya `IsBuiltIn` korumasını repository + ViewModel katmanında uygula; tüm hex alanlarını `^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$` ile doğrula; fallback temayı `FirstOrDefault()` ile seç.
- [x] **B8 — `ReminderDialog` Geçmiş Zaman Engeli & "Bu Akşam" Kısayolu (`Views/Dialogs/ReminderDialog.xaml.cs` L209-232):**
  - **Sorun:** Saat 20:00 geçtikten sonra "Bu Akşam 20:00" geçmiş bir zaman seçiyor ve `Save_OnClick` geçmiş zamanlı alarm kaydına izin veriyor.
  - **Çözüm:** `DateTime.Today.AddHours(20) <= DateTime.Now` ise ertesi güne kaydır veya uyarı ver; geçmiş tarih/saat kaydında kullanıcıyı bilgilendir/engelle.

---

## Faz 2: Veri Katmanı, Otomatik Kayıt Eşzamanlılığı & Yedekleme Güvenilirliği

- [x] **B9 — `TagRepository.GetAllWithCountsAsync` Silinmiş Notları Sayıyor (`Data/TagRepository.cs` L25-30):**
  - **Sorun:** `COUNT(nt.NoteId)` kullanıldığı için `LEFT JOIN Notes n ... AND n.IsDeleted = 0` koşulu etkisiz kalıyor.
  - **Çözüm:** `COUNT(n.Id)` (ve `AND n.IsArchived = 0`) olarak düzelt.
- [x] **B10 — Hatırlatıcılı Notlar Sayaç & Liste Tutarsızlığı (`Data/NoteRepository.cs` L436-441, `Data/ReminderRepository.cs` L15-29, L62-75):**
  - **Sorun:** `WithReminders` görünümü arşivli notları hariç tutarken `GetDashboardStatsAsync` ve `ReminderRepository` tutmuyor.
  - **Çözüm:** Tüm aktif hatırlatıcı sayım ve listeleme sorgularına `AND n.IsArchived = 0` (veya tutarlı politika) ekle.
- [x] **B11 — `AutoSaveService` Yarış Koşulu, Durum Ezilmesi & `Dispose` Güvenliği (`Services/AutoSaveService.cs` L114-238):**
  - **Sorun:** `ExecutePendingSafeAsync` içinde `_pendingSaveAction = null` ile `_isSaving = true` arasında boşluk var (`HasPending` geçici olarak `false` dönüyor); kayıt sürerken gelen yeni düzenlemenin `Pending` durumu eski kaydın bitişindeki `SetState(Saved)` ile eziliyor; `Dispose()` aktif `_saveLock` kullanımını kesebiliyor.
  - **Çözüm:** `_isSaving = true` atamasını `_pendingSaveAction` alınırken aynı `_gate` kilidi içinde yap; `RunSaveDelegateAsync` bitiminde yeni `_pendingSaveAction` varsa `Saved` yerine `Pending` durumunu koru; `Dispose` sırasında aktif yazım/kilit yönetimini güvenli hale getir.
- [x] **B12 — `NoteRepository.SearchAsync` FTS5 Koruması, `bm25` Sıralaması & `QueryNotesAsync` Varsayılan Dalı (`Data/NoteRepository.cs` L28-61, L103-158):**
  - **Sorun:** Özel/noktalama karakterli aramalarda FTS5 `MATCH` hata verebilir; `bm25(NotesFts)` alaka sıralaması kullanılmıyor; `NavigationFilter.Calendar` geçildiğinde boş `WHERE` ile SQL hatası oluşuyor.
  - **Çözüm:** FTS5 token sanitizasyonu + hata halinde `LIKE` fallback ekle; `bm25(NotesFts)` skorunu sıralamaya dahil et; `QueryNotesAsync` switch bloğuna `default:` dalı ekle.
- [x] **B13 — `TagRepository` Taşma & Türkçe Normalizasyon Hataları (`Data/TagRepository.cs` L84, L148, L179, L217):**
  - **Sorun:** `Math.Abs(cleanName.GetHashCode())` `int.MinValue` taşma riski taşıyor ve süreç bazlı rastgele renk üretiyor; `ToLowerInvariant()` Türkçe `İ`/`I` karakterlerini yanlış küçültüyor.
  - **Çözüm:** Deterministik FNV-1a/SHA256 hash ile `(hash & 0x7FFFFFFF) % Palette.Length` kullan; etiket normalizasyonunda `new CultureInfo("tr-TR")` ile `ToLower` uygula.
- [x] **B14 — JSON Yedekleme & Geri Yükleme Eksiklikleri (`Services/ExportService.cs` L56-154):**
  - **Sorun:** `ImportJsonBackupAsync` hatırlatıcıları, ayarları, temaları, arşiv durumunu ve orijinal tarihleri (`CreatedAt`/`UpdatedAt`) geri yüklemiyor; tekrarlı içe aktarımda notları çoğaltıyor; tek not JSON dışa aktarımında tüm klasör/hatırlatıcı/ayarları döküyor; Markdown frontmatter `notebook` alanında tırnak kaçışı eksik.
  - **Çözüm:** Tam yedekleme (notlar + klasörler + etiketler + hatırlatıcılar + özel temalar + ayarlar + tarihler/bayraklar) ve isteğe bağlı ekleri içeren `.zip` yedek paketi desteği ekle; geri yüklemede mükerrer kontrolü (atla/güncelle/çoğalt seçeneği) sun; tek not ihracında kapsamı yalnızca o notla sınırla; PDF üretimini `Task.Run` ile arka plan iş parçacığına al.

---

## Faz 3: Mimari İyileştirme, Dayanıklılık & Ölü Kod Temizliği

- [x] **A1 — `async void` Olay İşleyicilerinin Güvenli Hale Getirilmesi & Eşzamanlı Navigasyon İptali (`ViewModels/MainViewModel.cs`, `App.xaml.cs`, `MainWindow.xaml.cs`, `Views/Dialogs/SettingsDialog.xaml.cs`, `Services/ReminderNotificationService.cs`, `ViewModels/CommandPaletteViewModel.cs`):**
  - Tüm `async void` event handler'ları merkezi hata yakalayıcı (`SafeFireAndForget` + kullanıcıya bildirim + loglama) içine al.
  - `MainViewModel` içinde hızlı filtre/not geçişlerinde eski sorguları iptal edecek `CancellationTokenSource` / sürüm kontrolü ekle.
  - `CommandPaletteViewModel` içinde `await await disp.InvokeAsync(...)` düzeltmesini yap ve `IDisposable` ile `_searchCts` kaynağını temizle.
  - `App.xaml.cs` içinde `AppDomain.CurrentDomain.UnhandledException` ve `TaskScheduler.UnobservedTaskException` dinleyicileri ekle; `crash.log` üzerine yazmak yerine zaman damgalı günlük (`File.AppendAllText`) tut.
  - Uygulama genelinde tek örnek koruması (`Mutex`) ve ikinci açılışta mevcut pencereyi öne getirme ekle.
- [x] **A2 — SQLite Bağlantı, Zaman Damgası ve Şema Geçiş Standardizasyonu (`Data/SqliteConnectionFactory.cs`, `Data/DatabaseInitializer.cs`, tüm Repository sınıfları):**
  - `SqliteConnectionFactory.CreateConnection()` içine `PRAGMA busy_timeout = 5000;` ekle; `PRAGMA journal_mode = WAL;` yalnızca `DatabaseInitializer` içinde bir kez ayarlansın.
  - Tüm `DateTime` yazım/okumalarını UTC (`DateTime.UtcNow.ToString("O")`) + `DateTime.Parse(..., CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)` standardına çek.
  - `AppSettings` içindeki ad-hoc migration bayrakları yerine `PRAGMA user_version` tabanlı şema sürümleme sistemine geç.
  - `Attachments.StoredPath` alanını `AttachmentsRoot`'a göre göreli (relative) yol olarak sakla; `AttachmentService.AttachFileAsync` içinde DB kaydı başarısız olursa kopyalanan dosyayı geri sil; `OpenAttachment` için dosya yokluğu/hata bildirimi ve çalıştırılabilir dosya uyarısı ekle.
- [x] **A3 — Soyutlama (Interfaces / DI) ve `MainViewModel` Sorumluluk Ayrımı:**
  - Repository, Servis ve Diyalog etkileşimleri için arayüzler (`INoteRepository`, `IDialogService`, `IDispatcherService` vb.) tanımla; `MainViewModel`'in `Application.Current.Dispatcher` bağımlılığını kaldır ve servisleri `Microsoft.Extensions.DependencyInjection` veya temiz bir composition root üzerinden yönet.
- [x] **A4 — Gerçek Hatırlatıcı Bildirim Yaşam Döngüsü (`Data/ReminderRepository.cs`, `Services/ReminderNotificationService.cs`):**
  - `GetDueUnnotifiedAsync()` sorgusuna `AND r.NotifiedAt IS NULL` koşulunu ekle (ve gecikmiş/vadesi geçmiş rozeti ayrı hesapla), bildirim gösterildiğinde `MarkNotifiedAsync` çağır.
- [x] **A5 — Ölü Kod ve Kullanılmayan Bağımlılıkların Temizliği:**
  - Kullanılmayan `Markdig` paketi ya Faz 5'teki Markdown Önizleme özelliği için aktif hale getirilsin ya da kullanılmayacaksa `Notum.App.csproj` dosyasından kaldırılsın. *(Not: `WpfUiVerificationTests` `Önizle`/`İkili` butonlarının kaldırılmış olmasını bilinçli tasarım olarak doğruluyor.)*
  - `NoteRepository.GetDashboardStatsAsync()` içindeki kullanılmayan 7 alt sorguyu ayır (Faz 5 istatistik paneli yapılacaksa isteğe bağlı ayrı sorguya taşı; kaldırılacaksa `DatabaseAndRepositoryTests` içindeki `WordsThisWeek` ve `WeeklyActivity_ReturnsSevenOrderedDays` testlerini de buna göre güncelle).
  - Kullanılmayan `EnumEqualsConverter`, `EnumToVisibilityConverter`, `Reminder.AccentColorHex`, `MainViewModel.FocusQuickAddRequested`, `NoteEditorViewModel.LiveMetricsChanged` üyelerini temizle.

---

## Faz 4: Performans, UI Sanallaştırma, Pencere Yerleşimi & Tema Cilası

- [ ] **U1 — Not Listesi Sanallaştırma (UI Virtualization) & Scroll Konumunu Koruma (`Views/NoteListView.xaml`, `ViewModels/NoteWorkspaceViewModel.cs`):**
  - `ItemsControl` + `ScrollViewer` yerine sanallaştırılmış `ListBox` / `VirtualizingStackPanel` yapısına geç.
  - `NoteWorkspaceViewModel.SetNotes()` içinde her 10 sn otomatik kayıtta `Notes.Clear()` yapmak yerine yerinde fark (in-place diff/update) uygulayarak scroll sıçramasını ve görsel yeniden oluşturmayı önle.
  - `RefreshAllAsync()` içinde `CalendarAgenda.RefreshMonthAsync()` çağrısını yalnızca `IsCalendarViewOpen == true` olduğunda çalıştır.
- [ ] **U2 — `CalendarDayItem` Observable Yapısı (`Models/CalendarDayItem.cs`, `ViewModels/CalendarAgendaViewModel.cs`):**
  - `CalendarDayItem` sınıfını `ObservableObject` yaparak gün tıklamasında 42 hücreyi `Days.Clear()` ile yeniden oluşturma maliyetini kaldır.
- [ ] **U3 — Geniş Ekran & Çoklu Monitör Pencere Yerleşimi (`MainWindow.xaml.cs`, `Views/NoteListView.xaml.cs`, `Views/SidebarView.xaml.cs`):**
  - *(Tasarım Notu: Normal mod `1280px`/`%78` `MaxWidth`, `EditorCol <= %52`, `Card` 2 sütun ve `Sidebar` no-scroll `MinHeight` davranışları mevcut `WpfUiVerificationTests` testleriyle kasıtlı olarak kilitlenmiştir; gevşetilirken bu testler de bilinçli olarak güncellenmelidir.)*
  - Kullanıcının `GridSplitter` ile ayarladığı liste genişliğini `SizeChanged` sırasında ezme; pencere boyutu, konumu ve splitter genişliğini `AppSettings`'te saklayıp açılışta geri yükle.
  - `SystemParameters.WorkArea` yerine pencerenin bulunduğu aktif monitörün çalışma alanını (`MonitorFromWindow` / `GetMonitorInfo`) kullan.
  - Geniş ekran/tam ekran deneyimini iyileştir (`EditorCol`/`ListCol` yapay `MaxWidth` sınırları, kart görünümünde duyarlı sütun sayısı ve çok klasör/etiket durumunda `SidebarView` `MinHeight` tavan koruması).
- [ ] **U4 — Tema, Kontrast ve Kontrol Stili Eksikleri (`Styles/Controls.xaml`, `Views/NoteListView.xaml`, `Controls/NoteCard.xaml`, `Views/Dialogs/SettingsDialog.xaml`):**
  - `NoteListView.xaml` L108 & L129'daki sabit `#2E3B82F6` değerini `{DynamicResource NavActiveBgBrush}` ile değiştir.
  - `Controls.xaml` içindeki tüm buton/giriş stillerine `IsEnabled="False"` tetikleyicisi (`Opacity="0.45"`) ve tema uyumlu `CheckBox`, `RadioButton`, `Slider` şablonları ekle.
  - Açık temalarda (`IsLightTheme`) etiket ve klasör renk rozetlerinin metin kontrastını WCAG AA (>= 4.5:1) düzeyine otomatik koyulaştır.
  - `SettingsDialog` Klasör ve Etiket renk paletinde seçili rengin çevresine belirgin seçim halkası ekle.
  - Çerçevesiz modal diyalogların (`SettingsDialog`, `ExportDialog`, `NotebookDialog`, `ReminderDialog`) üst alanından `DragMove()` ile sürüklenebilmesini sağla.

---

## Faz 5: Yeni Özellik Geliştirme Yol Haritası (Öneriler)

- [ ] **F1 — Gerçek Markdown Önizleme & Bölünmüş Editör:** Zaten projede yer alan `Markdig` ile Düzenle / Yan Yana Önizleme / Okuma modları, tıklanabilir bağlantılar, tablolar ve sözdizimi vurgulu kod blokları; ayrıca PDF ihracında zengin Markdown biçimlendirmesi.
- [ ] **F2 — Gerçek Windows Masaüstü Bildirimleri (Toast) & Sistem Tepsisi (System Tray):** Vadesi gelen hatırlatıcılarda yerel Windows Toast bildirimi, ses uyarısı, "15 dk / 1 saat ertele (Snooze)", tekrarlayan hatırlatıcılar (günlük/haftalık/aylık) ve tepsiye küçültme.
- [ ] **F3 — Not İçi Arama/Değiştirme (`Ctrl+F` / `Ctrl+H`) & Gelişmiş Komut Paleti:** Editör içi bul/değiştir; komut paletinde `tag:`, `folder:`, `is:pinned` arama operatörleri, eşleşen terim vurgulaması ve hızlı komut çalıştırma (tema değiştir, dışa aktar vb.).
- [ ] **F4 — Sürükle-Bırak (Drag & Drop) & Panodan Görsel Yapıştırma (`Ctrl+V`):** Dosya/görselleri doğrudan editöre sürükleyip ekleme, ekran görüntüsünü yapıştırıp satır içi önizleme, notları sol menüdeki klasörlere sürükleyerek taşıma.
- [ ] **F5 — Not Şablonları (Templates) & Not Çoğaltma:** Toplantı Notu, Günlük Plan, Proje Kontrol Listesi gibi yerleşik ve özel şablonlar + mevcut notu tek tıkla çoğaltma.
- [ ] **F6 — Not Sürüm Geçmişi (Version History):** Belirli aralıklarla veya kaydetme anlarında anlık görüntü (`NoteRevisions` tablosu) alarak eski sürümlere dönüş ve fark görüntüleme.
- [ ] **F7 — Notlar Arası Bağlantı (`[[WikiLinks]]`) & Geri Bağlantılar (Backlinks):** Notlar arası iç bağlantılar ve ilgili notun alt kısmında ona bağlanan diğer notları listeleme.
- [ ] **F8 — Çoklu Seçim ve Toplu İşlemler (Bulk Actions):** Birden fazla not seçerek toplu klasör taşıma, etiketleme, arşivleme, dışa aktarma veya silme.
- [ ] **F9 — Şifreli / Kilitli Notlar (Gizlilik Kasası):** Hassas notlar için yerel AES-256 şifreleme ve parola/Windows Hello ile kilit açma.
- [ ] **F10 — Otomatik Zamanlanmış Tam Yedekleme & Bulut Klasör Senkronizasyonu:** Veritabanı + ek dosyaları içeren zamanlanmış `.zip` yedekleri ve OneDrive/Dropbox klasörüne otomatik yedekleme.
- [ ] **F11 — Markdown (`.md`) Toplu İçe Aktarma:** Obsidian/Notion veya klasör bazlı `.md` dosyalarını YAML frontmatter ve etiketleriyle birlikte içe aktarma.
- [ ] **F12 — Odak (Zen) Modu & Zengin Klavye Kısayolları:** `F11` dikkat dağılmayan tam ekran yazım modu; `Ctrl+B`, `Ctrl+I`, `Ctrl+Shift+K`, `Ctrl+Shift+L` biçimlendirme kısayolları ve `Ctrl+1..6` navigasyon kısayolları.
- [ ] **F13 — Yazma İstatistikleri & Günlük Hedef Paneli:** Mevcut `WritingActivity` tablosunu değerlendiren isteğe bağlı istatistik sekmesi/penceresi (günlük kelime hedefi, haftalık grafik, yazma serisi).

---

## Faz 6: Doğrulama & Test Kapısı

- [ ] Mevcut test kör noktalarını kapat ve yeni regresyon testleri ekle:
  - `SettingsDialog` içindeki **4 sekmenin tamamı** (`SelectedTabIndex = 0, 1, 2, 3`) tek tek aktifleştirilerek + `ExportDialog` ve `NotebookDialog` dahil `BindingErrorCapture` sıfır-hata kapısından geçirilsin.
  - `SplitEditor_MoveToTrash` (ve arşivle/geri yükle) testine `Assert.True(Workspace.ShowSplitView)`, `Assert.True(Workspace.IsEditorOpen)` ve `Assert.NotNull(Workspace.SelectedNote)` doğrulamaları eklensin.
  - Çöp kutusundaki not için salt-okunur koruması (etiket, pin, favori, ek, biçimlendirme araç çubuğu), `TagRepository` silinmiş not sayacı, `AutoSaveService` kayıt-sırasında-yeni-düzenleme yarış koşulu ve `ExportService` tam JSON gidiş-dönüş (hatırlatıcı/ayar/arşiv/tarih) testleri eklensin.
  - `ThemeAndSettingsCrudTests` tema denetimine XAML içi sabit hex renk sızıntısı (ör. `#2E3B82F6`) kontrolü eklensin.
- [ ] `dotnet build --no-restore` (`0 Uyarı, 0 Hata`).
- [ ] `dotnet test --no-restore --verbosity normal` (%100 Başarılı, `0` WPF binding hatası).
