# Notum — Kapsamlı Hata Giderme ve Geliştirme Yol Haritası (`YOL_HARITASI.md`)

> **Amaç:** Bu dosya, Notum (.NET 9 WPF + SQLite) masaüstü uygulamasında kullanıcı testleri ve bağımsız denetçi incelemesi sonucu tespit edilen tüm kritik, yüksek, orta ve düşük öncelikli hataları; kök nedenlerini, çözüm planını ve doğrulama kriterlerini herhangi bir AI ajanı veya geliştirici tarafından sırayla uygulanabilecek şekilde tanımlar.
>
> **Kural:** Her görev tamamlandığında ve ilgili doğrulamadan geçtiğinde `[ ]` kutucuğu `[x]` olarak güncellenmelidir.

---

## Genel Durum Özeti

| Faz | Kapsam | Öncelik | Durum |
| :--- | :--- | :--- | :--- |
| **Faz 1** | ComboBox şablonu, `DataTemplate` binding hataları ve tek editör mimarisi (`C1`, `C2`) | Kritik | `[x]` Tamamlandı |
| **Faz 2** | Gerçek Kart / Kompakt Liste / Bölünmüş görünümler, kırpılma ve pencere yerleşimi (`H3–H6`, `M1–M3`, `L1`) | Yüksek | `[x]` Tamamlandı |
| **Faz 3** | Klavye kısayolları (`Esc`, `Ctrl+N`, `Ctrl+K`, `Ctrl+S`, `Enter`), odak ve diyalog UX (`H1`, `H2`, `M4–M6`) | Yüksek | `[x]` Tamamlandı |
| **Faz 4** | 10 sn otomatik kayıt eşzamanlılığı, veri katmanı ve servis dayanıklılığı (`C3`, `C4`, `H7–H8`, `M7–M10`, `L2–L5`) | Kritik/Orta | `[x]` Tamamlandı |
| **Faz 5** | Gerçek WPF STA + Binding-Hata Kapısı test paketi, tam derleme ve canlı doğrulama | Zorunlu | `[x]` Tamamlandı |

---

## Tespit Edilen Hatalar Envanteri

### Kritik (C1–C4)
- **C1 (`Styles/Controls.xaml`, `StatsHeaderView.xaml`, `NoteEditorView.xaml`):** `GlassComboBoxStyle` içindeki `ContentPresenter` yalnızca `SelectionBoxItemTemplate` bağlıyor; `ContentTemplateSelector="{TemplateBinding ItemTemplateSelector}"` ve `ContentStringFormat` eksik olduğu için `DisplayMemberPath` yok sayılıyor ve `SortOptionItem { Option = TitleAsc, Label = A-Z }` / `Notum.App.Models.Notebook` gibi ham `.ToString()` metni görünüyor. Ayrıca yeni notlarda `SelectedNotebook == null` olduğunda defter kutusu boş kalıyor ve `"Defter Yok"` seçeneği yok.
- **C2 (`Views/NoteListView.xaml`, `Controls/NoteCard.xaml`, `Views/NoteEditorView.xaml.cs`):**
  - `NoteListView.xaml` ve `NoteCard.xaml` içinde `x:Name="Root"` çakışması + `DataTemplate` içinde `ElementName=Root` kullanımı `OpenCommand`, `TogglePinCommand`, `IsCompact` ve `IsSelected` bağlamalarını kırıyor.
  - `NoteListView.xaml` aynı `NoteEditorViewModel`'e bağlı iki ayrı `NoteEditorView` (`FullEditorView` + `SplitEditorView`) oluşturuyor; `PreviewViewer.Document` ise `CurrentNote` değişiminde güncellenmediği için aynı/boş içerikli notlar arasında önizleme bayat kalıyor.
- **C3 (`Services/AutoSaveService.cs`, `MainWindow.xaml.cs`):** `ExecutePendingAsync`, `_pendingSaveAction = null` atamasını `_saveLock.WaitAsync()` öncesinde yapıyor. Aktif SQLite yazımı sürerken `FlushAsync()` veya `HasPending` çağrılırsa yazım bitmeden dönüyor.
- **C4 (`Data/NotebookRepository.cs`, `Views/Dialogs/NotebookDialog.xaml.cs`, `ViewModels/MainViewModel.cs`):** `Notebooks.Name` `UNIQUE` kısıtına sahip; tekrarlı defter adı doğrulaması yapılmadığı için `async void` handler içinde `SqliteException` uygulamayı çökertiyor.

### Yüksek (H1–H8)
- **H1:** `Escape` tam ekran editörü ve modal diyalogları (`IsCancel`/`IsDefault` eksik) kapatmıyor.
- **H2:** `Ctrl+N` tutarsız (Kart/Liste modunda not açmıyor, `CommandPaletteOverlay` açıkken de tetikleniyor); `Ctrl+S` çift yenileme yapıyor; `CommandPaletteOverlay` içinde sonuç listesine tıklanınca `Enter`/`↑`/`↓` çalışmıyor, tek tık açmıyor ve arama debounce/iptal edilmiyor; `NoteCard` odaklanabilir değil.
- **H3:** `SplitEditor` modunda `← Notlar` butonu çalışmıyor; tam editördeyken `Card`/`List` ikonuna basınca listeye dönmüyor; `SplitEditor` modunda filtre/etiket/defter değiştirilince sağ editörde eski not kalıyor; arşivden çıkarma / çöp kutusundan geri yüklemede editör güncellenmiyor; tam editör kapatılınca `SelectedNote` seçili kalıyor.
- **H4:** `Card` ve `List` görünümü aynı tek sütun düzeni kullanıyor; `NoteCard` başlığı `StackPanel` + `MaxWidth="420"` içinde olduğu için geniş kartta erken kesiliyor, dar `SplitEditor` sütununda sert kırpılıp yıldız ikonunu dışarı itiyor; `SplitEditor` boş durum mesajı yok.
- **H5:** `SidebarView` içinde `HAFTALIK AKTİVİTE` dar pencerelerde kırpılıyor ve seçili Defter satırı vurgulanmıyor.
- **H6:** `NoteEditorView` üst çubuğu (Row 0) dar pencerelerde `SplitEditor` modunda yatay taşıyor.
- **H7:** `MainViewModel.NoteSaved` içindeki `await disp.InvokeAsync(action)` iç `Task`'ı beklemiyor; karttaki Pin tuşu `SplitEditor`'daki editör başlığını güncellemiyor.
- **H8:** Bildirim zili vadesi gelmemiş gelecek hatırlatıcılar için de sürekli turuncu rozet gösteriyor.

### Orta & Düşük (M1–M10, L1–L5)
- **M1:** `StatCard` kontur ikonlarını (`IconCheckCircle`, `IconBell`) `Fill` ile dolu leke gibi çiziyor.
- **M2:** `SelectedNote.Id` null iken her kart için WPF binding trace hatası oluşuyor; hover `IsSelected` kenarlığını eziyor; `SetNotes` tam `Clear()` ile scroll konumunu sıfırlıyor.
- **M3:** `MainWindow`'daki tüm pencere `DropShadowEffect` ClearType metin netliğini bozuyor; `WindowChrome` olmadığı için pencere kenarlarından boyutlandırma yapılamıyor.
- **M4:** Bildirim kartı dışarı tıklayınca kapanmıyor (`Popup` kullanılmalı); defter `ContextMenu` koyu stil eksik.
- **M5–M6:** `ReminderDialog` `DatePicker` beyaz görünüyor, `"9:30"` gibi saatleri reddedip sessizce `09:00` yapıyor; `SettingsDialog` `InvariantCulture` kullanmıyor ve önizleme yazı boyutunu (`EditorFontSize`) güncellemiyor.
- **M7–M8:** `ExportDialog` sabit `Height="370"` ile `"Kapat"` butonunu kesebiliyor, dosya adlarını sanitize etmiyor; `AttachmentService` aynı saniye çakışmalarını ve kalıcı silmede disk temizliğini ele almıyor.
- **M9–M10:** `MarkdownMetricsService` kod bloğu içindeki `- [ ]` satırlarını kontrol listesi sayıyor; `Önizle` modunda biçimlendirme araç çubuğu gizlenmiyor; `SearchAsync` `LIKE` joker karakterlerini (`%`, `_`) kaçırmıyor; çöp kutusundaki notlar salt-okunur değil.
- **L1–L5:** `StatsHeaderView` başlığı kırpma (`TextTrimming`), `FocusTitle()` önceliği, kullanılmayan ölü kaynakların temizliği, tarih ayrıştırma tutarlılığı.

---

## Uygulama Fazları

### Faz 1: ComboBox Şablonu, `DataTemplate` Binding Düzeltmeleri & Tek Editör Mimarisi
- [x] `src/Notum.App/Styles/Controls.xaml`: `GlassComboBoxStyle` `ContentPresenter`'ına `ContentTemplateSelector="{TemplateBinding ItemTemplateSelector}"` ve `ContentStringFormat="{TemplateBinding SelectionBoxItemStringFormat}"` ekle.
- [x] `src/Notum.App/ViewModels/StatsHeaderViewModel.cs` & `Models/Notebook.cs`: `SortOptionItem` ve `Notebook` için `ToString()` güvencesi ekle.
- [x] `src/Notum.App/ViewModels/NoteEditorViewModel.cs`: `NoneNotebook` (`Id = 0, Name = "Defter Yok"`) seçeneğini `AvailableNotebooks` başına ekle; `NotebookId == null` durumunda `NoneNotebook` seçili olsun ve kayıtta `Id > 0 ? Id : null` eşlensin.
- [x] `src/Notum.App/Converters/ValueConverters.cs` & `App.xaml`: Null güvenli `NoteSelectedMultiConverter` ve `NotebookSelectedMultiConverter` ekle (sıfır WPF binding trace hatası).
- [x] `src/Notum.App/Views/NoteListView.xaml`, `SidebarView.xaml`, `NoteEditorView.xaml`: `DataTemplate` içindeki tüm `ElementName=Root` kullanımlarını `RelativeSource AncestorType` ile değiştir.
- [x] `src/Notum.App/Views/NoteListView.xaml` & `.xaml.cs`: Çift `NoteEditorView` yerine tek bir `ActiveEditorView` kullanan birleşik ızgara düzenine geç.
- [x] `src/Notum.App/Views/NoteEditorView.xaml` & `.xaml.cs` & `MarkdownFlowDocumentRenderer.cs`: `CurrentNote` ve `EditorFontSize` değişiminde önizlemeyi yenile; `Preview` modunda biçimlendirme araç çubuğunu gizle.

### Faz 2: Gerçek Kart / Kompakt Liste / Bölünmüş Görünümler & Arayüz Yerleşimi
- [x] `src/Notum.App/Views/NoteListView.xaml` & `ViewModels/NoteWorkspaceViewModel.cs`:
  - **Kart Görünümü:** Çok sütunlu `WrapPanel` kart ızgarası (`Width="300"` kartlar, özet + rozetler).
  - **Liste Görünümü:** Yoğun tek sütunlu kompakt satırlar (`IsCompact=True`).
  - **Bölünmüş Görünüm:** Sol kompakt liste (boş durum mesajı dahil) + `GridSplitter` + Sağ tek editör.
  - Tam editörden `Card`/`List` ikonuna basınca veya `SplitEditor`'da `← Notlar`a basınca her zaman liste görünümüne dön; filtre/defter/etiket değişiminde ve arşivden çıkarma/geri yüklemede `SplitEditor` sağ editörünü senkronize et.
- [x] `src/Notum.App/Controls/NoteCard.xaml` & `.xaml.cs`: `MaxWidth="420"` ve yatay `StackPanel` yerine `Grid` (`*` + `Auto`) kullan; `IsSelected` tetikleyicisini `IsMouseOver` sonrasına al; `Focusable="True"` + `Enter`/`Space` desteği ekle; kompakt modda sade `%` rozeti göster.
- [x] `src/Notum.App/Views/SidebarView.xaml`: Seçili defter vurgusu ekle; `HAFTALIK AKTİVİTE` günlerini 7 sütunlu `UniformGrid` içinde tek satıra sığdırarak kırpılmayı kaldır.
- [x] `src/Notum.App/Views/NoteEditorView.xaml`: Row 0 üst araç çubuğunu `WrapPanel` / duyarlı düzenle taşmasız yap.
- [x] `src/Notum.App/Controls/StatCard.xaml` & `Views/StatsHeaderView.xaml`: `UseStroke` özelliği ile kontur ikonlarını doğru çiz; `ViewTitle` için `TextTrimming="CharacterEllipsis"` ekle.
- [x] `src/Notum.App/MainWindow.xaml`: Tam pencere `DropShadowEffect`'i kaldır (ClearType netliği), `WindowChrome` ile tüm kenarlardan boyutlandırma ekle, bildirim açılır penceresini `<Popup StaysOpen="False">` yap.

### Faz 3: Klavye Kısayolları, Odak Yönetimi & Diyalog UX Düzeltmeleri
- [x] `src/Notum.App/MainWindow.xaml` & `ViewModels/MainViewModel.cs`:
  - `Escape`: Komut Paleti → Bildirimler → Tam Editör sırayla kapatır.
  - `Ctrl+N`: Komut paleti kapalıyken yeni not oluşturup başlık kutusuna odaklanır; tam editörde alttaki `QuickAddBox` gizlenir.
  - `Ctrl+K`: Komut paletini aç/kapat yapar.
  - `Ctrl+S`: Tekil kayıt tetikler.
- [x] `src/Notum.App/Views/Dialogs/CommandPaletteOverlay.xaml` & `.xaml.cs` & `CommandPaletteViewModel.cs`: Kök düzeyinde `PreviewKeyDown`, sonuçlara tek tıkla açma, `120ms` debounce/iptal, güvenilir odaklanma (`DispatcherPriority.Input`).
- [x] `NotebookDialog`, `ReminderDialog`, `SettingsDialog`, `ExportDialog`: Tümüne `IsDefault="True"` (`Enter`) ve `IsCancel="True"` (`Esc`) ekle; tekrarlı defter adı doğrulaması, koyu tarih/saat doğrulaması (`9:30` desteği), `InvariantCulture` yazı boyutu doğrulaması, `SizeToContent="Height"` + dosya adı sanitizasyonu ekle.

### Faz 4: 10 Saniyelik Otomatik Kayıt Güvenilirliği, Veri Katmanı & Servisler
- [x] `src/Notum.App/Services/AutoSaveService.cs`: `_isSaving` takibi ile aktif yazım sürerken `HasPending` ve `FlushAsync()`'in `_saveLock` tamamlanana kadar beklemesini garanti et; zamanlayıcı hatalarını güvenle yakala.
- [x] `src/Notum.App/ViewModels/MainViewModel.cs` & `NoteEditorViewModel.cs`: `Dispatcher.InvokeAsync` iç `Task` beklemesini düzelt; `TogglePinRequested` ile editör pin durumunu eşitle; bildirim zili sayacını yalnızca vadesi gelmiş/bugünkü hatırlatıcılarla sınırla; çöp kutusundaki notları salt-okunur yap; kalıcı silmede diskteki ek klasörünü temizle.
- [x] `src/Notum.App/Services/MarkdownMetricsService.cs` & `Data/NoteRepository.cs` & `Services/AttachmentService.cs`: Kod blokları içindeki `- [ ]` satırlarını yoksay; `LIKE` joker kaçışı (`ESCAPE '\'`); `WithReminders` filtresinde arşivlileri hariç tut; ek dosya adlarında GUID benzersizliği.

### Faz 5: Gerçek WPF STA UI + Binding-Hata Kapısı Test Paketi & Final Doğrulama
- [x] `tests/Notum.Tests/WpfUiVerificationTests.cs`: `PresentationTraceSources.DataBindingSource` dinleyicisi ile sıfır XAML binding hatası doğrulaması; `ComboBox` görünen metin testleri; `NoteCard` tıklama/seçim/Kart-Liste-Split görünüm/önizleme testleri; klavye kısayol testleri; `AutoSaveService` aktif yazım sırasında flush testi; tekrarlı defter ve `tr-TR` yerel ayar testleri.
- [x] `dotnet build Notum.sln --no-restore -m:1` (0 Uyarı, 0 Hata).
- [x] `dotnet test Notum.sln --no-build --verbosity normal` (%100 Geçer).
- [x] Canlı `Notum.exe` çalışma ve kapanış kontrolü (`crash.log` yok, DB oluşuyor, temiz kapanış).


---

## Doğrulama Özeti

- **Derleme (`dotnet build Notum.sln --no-restore -m:1`):** `0 Uyarı, 0 Hata`.
- **Otomatik Testler (`dotnet test Notum.sln --no-build --verbosity normal`):** **31 / 31 test başarılı** (`MarkdownMetricsServiceTests`, `DatabaseAndRepositoryTests`, `ExportServiceTests`, `AutoSaveServiceTests`, `MainViewModelTests` ve gerçek WPF STA UI + `PresentationTraceSources.DataBindingSource` Binding-Hata Kapısı testlerini içeren `WpfUiVerificationTests` dahil; `0` XAML binding hatası).
- **Canlı Çalıştırma (`Notum.exe`):** `Alive=True; Title=Notum — Yaz. Düzenle. Hatırla.; DbExists=True; HasCrash=False`.
