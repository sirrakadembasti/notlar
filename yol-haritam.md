# Notum — Kapsamlı Teknik İnceleme, Güvenlik Denetimi ve Geliştirme Yol Haritası

> **Tarih:** 21 Aralık 2026  
> **İncelenen Commit:** `4c919cb` (`HEAD -> master`, toplam 9 commit)  
> **Kapsam:** Git geçmişi, `README.md`, tüm kaynak kod (`src/Notum.App/`), test projesi (`tests/Notum.Tests/`), güvenlik açıkları, buglar, defansif programlama eksiklikleri, mimari/frontend/backend/API değerlendirmesi ve yeni özellik önerileri.  
> **Durum:** Faz 1 (`SEC-01`, `SEC-02`, `SEC-03`, `SEC-04`, `SEC-06`, `BUG-01`, `BUG-02`) ve Faz 2 (`DEF-01` – `DEF-05`, `BUG-03` – `BUG-06`, `SEC-05`, `SEC-07`) görevleri tamamlandı; **116 / 116 test** başarıyla geçti (`0 Uyarı, 0 Hata`). Her madde tamamlanıp ilgili testlerle doğrulandığında `[ ]` işareti `[x]` olarak güncellenmelidir.

---

## 1. Uygulama Özeti ve Mimari Profil

- **Uygulama:** **Notum** — Windows için **.NET 9 WPF** ve yerel **SQLite (WAL + FTS5)** tabanlı cam efektli (glassmorphism) masaüstü not alma ve kişisel ajanda uygulaması.
- **Temel Bağımlılıklar (`src/Notum.App/Notum.App.csproj`):**
  - `CommunityToolkit.Mvvm` `8.4.0`
  - `Markdig` `0.40.0`
  - `Microsoft.Data.Sqlite` `9.0.3`
  - `QuestPDF` `2025.1.7` (Community lisans)
  - Windows Forms (`UseWindowsForms=true` — yalnızca `NotifyIcon` / sistem tepsisi) & Win32 P/Invoke (`user32.dll`)
- **Git Geçmişi (9 Commit: `45106be` → `4c919cb`):**
  - `45106be` — İlk commit (.NET 9 WPF masaüstü not uygulaması)
  - `2f0e902` — Canlı tema motoru, ileri tarihli ajanda hatırlatıcı, hayalet başlık ve dosya limiti
  - `674a73c` — Faz 1: Kritik UI hataları, onay diyaloğu, salt-okunur çöp kutusu ve tema koruması
  - `0edd82f` — Faz 2: Veri katmanı, FTS5 `bm25` arama, `AutoSave` eşzamanlılığı ve tam JSON yedekleme
  - `8c58ff4` — Faz 3: Mimari soyutlama, UTC/`user_version` geçişi, tek örnek (`Mutex`) koruması ve ölü kod temizliği
  - `ed879a8` — Faz 4: UI sanallaştırma, yerinde güncelleme, çoklu monitör pencere kalıcılığı ve tema/kontrast cilası
  - `dbad28a` — Faz 5: Markdown önizleme, sistem tepsisi, gizlilik kasası, şablonlar, `[[WikiLinks]]`, ZIP yedek ve `.md` içe aktarma
  - `c201520` — Faz 6: Final doğrulama kapısı, bul-değiştir düzeltmesi ve regresyon paketi
  - `4c919cb` — Kompakt üst bar, Dashboard Kilidi, parola ipuçları, 6 sekmeli Ayarlar ve uygulama ikonu (`MarkdownFlowDocumentRenderer.cs` [506 satır] ve eski `YOL_HARITASI.md` bu commit'te kaldırılmış)
- **Test & Derleme Baz Çizgisi:**
  - `tests/Notum.Tests/` içinde **116 adet çalışan xUnit test metodu/vakası** mevcut (`Faz1SecurityAndBackupTests.cs` ile 13 ve `Faz2StabilityAndCryptoTests.cs` ile 7 yeni test vakası eklendi).
  - `Notum.App` ve `Notum.Tests` derlemesi `0 Uyarı, 0 Hata`; `dotnet test --no-build --no-restore` sonucu: **116 / 116 başarılı (`0` başarısız, `0` atlanan, 45 sn)**.
- **Katman Sınırları:**
  - **Frontend:** WPF XAML Views (`MainWindow`, `NoteEditorView`, `NoteListView`, `SidebarView`, `CalendarAgendaView`, `StatsHeaderView`, `NoteCard`, `AuroraBackground`, 8 dialog), Styles (`Colors.xaml`, `Controls.xaml`, `Icons.xaml`, `Typography.xaml`), `ValueConverters.cs` ve MVVM ViewModels (`MainViewModel`, `NoteEditorViewModel`, `NoteWorkspaceViewModel`, `SettingsViewModel`, `CommandPaletteViewModel`, `CalendarAgendaViewModel`, `SidebarViewModel`, `StatsHeaderViewModel`).
  - **Backend (Yerel Uygulama & Veri Katmanı):** `AppCompositionRoot`, `SqliteConnectionFactory`, `DatabaseInitializer` (şema `v5`, WAL, FTS5), 8 Repository (`Note`, `Notebook`, `Tag`, `Reminder`, `Attachment`, `Settings`, `Theme`, `Template`) ve 12 Servis (`AutoSaveService`, `NoteEncryptionService`, `BackupService`, `ExportService`, `AttachmentService`, `MarkdownImportService`, `ThemeService`, `TrayNotificationService`, `ReminderNotificationService`, `WikiLinkService`, `MarkdownMetricsService`, `AppLogger`).
  - **API & Dış Entegrasyonlar:** Uygulama **%100 yerel / çevrimdışıdır**; uzak HTTP/REST API katmanı yoktur. Mevcut dış sınır entegrasyonları işletim sistemi bileşenleridir: Win32 `user32.dll` (`FindWindow`, `ShowWindow`, `SetForegroundWindow`, `MonitorFromWindow`, `GetMonitorInfo`), Windows Shell (`Process.Start` + `UseShellExecute = true`), Clipboard API, Dosya Sistemi, WinForms `NotifyIcon`, SQLite Backup API, Markdig ve QuestPDF. Gelecekteki uzak API / bulut senkronizasyonu hazırlığı `ARC-06` altında ayrı değerlendirilmiştir.

---

## 2. Öncelik Özeti Tablosu

| Kategori | Kritik | Yüksek | Orta | Düşük | Toplam |
| :--- | :---: | :---: | :---: | :---: | :---: |
| **Güvenlik (`SEC-01` – `SEC-09`)** | 4 | 3 | 2 | 0 | **9** |
| **Hatalar ve Buglar (`BUG-01` – `BUG-14`)** | 2 | 6 | 6 | 0 | **14** |
| **Defansif Programlama (`DEF-01` – `DEF-08`)** | 1 | 4 | 3 | 0 | **8** |
| **Mimari / Frontend / Backend / API (`ARC-01` – `ARC-07`)** | 0 | 2 | 4 | 1 | **7** |
| **Toplam** | **7** | **15** | **15** | **1** | **38** |

---

## 3. Güvenlik (Security) Bulguları (`SEC-01` – `SEC-09`)

- [x] **`SEC-01` [Kritik] Ek Dosyalarında Path Traversal ve Rastgele Dosya Silme / Çalıştırma**
  - **Konum:** `src/Notum.App/Data/SqliteConnectionFactory.cs` (`L38-47`, `ResolveAttachmentPath`), `src/Notum.App/Services/AttachmentService.cs` (`L115-151`, `OpenAttachment`, `RemoveAttachmentAsync`).
  - **Kök Neden:** `ResolveAttachmentPath`, `Path.IsPathRooted(storedPath)` ise yolu doğrudan olduğu gibi döndürüyor; göreli yollarda ise `..` dizin geçişi kontrolü yapmadan `Path.GetFullPath` uyguluyor. `Attachments` tablosuna değiştirilmiş bir yedek veya veritabanı üzerinden `C:\Windows\System32\...` ya da `..\..\önemli.txt` girilirse `RemoveAttachmentAsync` diskte rastgele dosya silebilir, `OpenAttachment` rastgele dosya çalıştırabilir.
  - **Önerilen Çözüm:** `ResolveAttachmentPath` içinde `Path.GetFullPath(AttachmentsRoot)` sonuna `Path.DirectorySeparatorChar` ekleyerek canonical yolun kesinlikle `AttachmentsRoot` altında olduğunu doğrula; kök dışına çıkan yolları reddet (`InvalidOperationException` veya boş sonuç) ve `OpenAttachment` / `RemoveAttachmentAsync` içinde bu doğrulamayı zorunlu kıl.

- [x] **`SEC-02` [Kritik] ZIP Geri Yüklemede Prefix Çarpışması (Zip Slip) ve Zip Bomb Korumasızlığı**
  - **Konum:** `src/Notum.App/Services/BackupService.cs` (`L113-128`, `RestoreFromZipBackupAsync`).
  - **Kök Neden:**
    1. `ZipFile.ExtractToDirectory(zipPath, staging, overwriteFiles: true)` girdi sayısı, toplam açılmış boyut ve sıkıştırma oranı (ratio) sınırı olmadan açılıyor (Zip Bomb / disk doldurma riski).
    2. `dest.StartsWith(attRootFull, StringComparison.OrdinalIgnoreCase)` kontrolünde `attRootFull` sonunda `Path.DirectorySeparatorChar` bulunmadığından `...\attachments_evil\x` gibi kardeş dizinlere kaçışa (prefix collision) izin verebiliyor.
  - **Önerilen Çözüm:** `ExtractToDirectory` yerine `ZipArchive` ile girdi bazlı güvenli açma uygula; maksimum girdi sayısı (örn. 50.000), girdi/toplam açılmış boyut limiti ve sıkıştırma oranı sınırı ekle; tüm hedef yolları `Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar` ile doğrula; sembolik/mutlak yol girdilerini reddet.

- [x] **`SEC-03` [Kritik] Tehlikeli Ek Dosyalarında "Fail-Open" Davranışı ve Eksik Uzantı Listesi**
  - **Konum:** `src/Notum.App/Services/AttachmentService.cs` (`L13-16`, `L124-133`).
  - **Kök Neden:** `ConfirmOpenDangerousFile` delegate'i `null` olduğunda (ör. farklı çağrı bağlamı veya test/yeniden yapılandırma) çalıştırılabilir dosya uyarı/onay alınmadan doğrudan `Process.Start` ile açılıyor (**fail-open**). Ayrıca `.lnk`, `.url`, `.reg`, `.dll`, `.cpl`, `.msc`, `.jar`, `.wsf`, `.wsh`, `.docm`, `.xlsm`, `.pptm`, `.iso`, `.img`, `.chm`, `.inf` gibi yaygın Windows çalıştırma/makro vektörleri `DangerousExtensions` listesinde yok.
  - **Önerilen Çözüm:** `ConfirmOpenDangerousFile is null` durumunda çalıştırmayı engelle (**fail-closed**); tehlikeli uzantı listesini genişlet; mümkünse çift uzantılı veya gizli boşluklu dosya adlarını da tespit edip uyar.

- [x] **`SEC-04` [Kritik] Dashboard Kilidi Yanıltıcı Güvenlik Vaadi ve Atlatma Vektörleri**
  - **Konum:**
    - `src/Notum.App/MainWindow.xaml` (`L392`) ve `src/Notum.App/Views/Dialogs/SettingsDialog.xaml` (`L878`)
    - `src/Notum.App/App.xaml.cs` (`L69-77`, `L117-132`)
    - `src/Notum.App/ViewModels/MainViewModel.cs` (`L394-401`, `L600-736`, `L871-889`, `L993-1062`)
  - **Kök Neden:**
    1. Arayüz *"Dashboard parolanızı unutmanız halinde tüm notlarınız kalıcı olarak kaybolur"* uyarısı veriyor; ancak `notum.db` diskte düz metin SQLite dosyasıdır ve `AppSettings` içinde `DashboardLockEnabled = 'false'` yapılarak kilit tamamen atlanabilir.
    2. İkinci uygulama örneği başlatıldığında `ActivateExistingWindow()` Win32 `FindWindow` + `ShowWindow(hwnd, 9)` çağırarak tepside gizli ana pencereyi `OnRestoredFromTray()` çalışmadan görünür hale getirebilir ve tepsi dönüş kilidini atlayabilir.
    3. `LockDashboard()` çağrıldığında bekleyen otomatik kayıt (`FlushAsync()`) yapılmıyor ve oturumda açık olan kilitli notun `_sessionPassword` ile `Content` belleği temizlenip yeniden mühürlenmiyor.
    4. Dashboard kilitliyken Windows tepsi balon bildirimleri (`ShowReminderToast`) not başlığını ve hatırlatıcı başlığını açık metin olarak ekrana basıyor.
    5. `CreateNewNoteAsync`, `OpenNoteByIdAsync`, `SnoozeReminderAsync`, `BulkDeleteNotesAsync` gibi bazı public/command metotlarında `IsDashboardLocked` muhafızı bulunmuyor.
  - **Önerilen Çözüm:** Ya gerçek veritabanı şifrelemesine (SQLCipher veya parola türevli anahtar zarflama) geçilmeli ya da arayüz metni bunun bir **"Yerel Arayüz Gizlilik Kilidi"** olduğu şeklinde dürüstçe güncellenmelidir. Tek örnek aktivasyonu Named Pipe / özel pencere mesajı üzerinden `RestoreMainWindowFromTray` çağırmalı; `LockDashboard()` önce `FlushAsync` yapıp kasa oturumunu sıfırlamalı; kilitliyken bildirimler genel metin (*"Zamanı gelen bir hatırlatıcınız var"*) göstermeli; tüm mutasyon/okuma komutlarına `IsDashboardLocked` kontrolü eklenmelidir.

- [x] **`SEC-05` [Yüksek] Kriptografi Güçlendirme İhtiyacı**
  - **Konum:** `src/Notum.App/Services/NoteEncryptionService.cs` (`L8-121`).
  - **Kök Neden:**
    1. PBKDF2 iterasyon sayısı `100_000` (OWASP güncel önerisi PBKDF2-HMAC-SHA256 için ≥ `600_000` veya Argon2id).
    2. `TryDecrypt` önce `VerifyPassword` içinde, ardından kendi gövdesinde ikinci kez `DeriveKey` çağırarak gereksiz 2× CPU maliyeti oluşturuyor.
    3. Şifreleme anahtarının doğrudan `SHA256(key)` özeti `LockHash` olarak saklanıyor (şifreleme ve doğrulama anahtarları ayrılmamış).
    4. `AesGcm` çağrılarında **AAD (Associated Authenticated Data)** kullanılmıyor; şifreli bir notun `Content` değeri başka bir not satırına taşınırsa tespit edilmez.
    5. `key`, `plainBytes`, `combined` gibi hassas bellek dizileri iş bitince `CryptographicOperations.ZeroMemory` ile temizlenmiyor.
    6. `TryDecrypt` (`L84-88`), `ENCv1:` öneki yoksa yükü sessizce düz metin kabul edip `true` döndürüyor.
  - **Önerilen Çözüm:** `ENCv2:` formatı ekle (`600_000` iterasyon veya Argon2id, HKDF ile ayrı `encKey`/`authKey`, `noteId` bağlı AAD, tek `DeriveKey` çağrısı, `ZeroMemory` temizliği ve tanımsız önek için `false` dönüşü) ve `ENCv1:` kayıtlarını geriye uyumlu olarak açıp yeniden kayıtta v2'ye yükselt.

- [x] **`SEC-06` [Yüksek] Kilitli (Sealed) Notlarda Bilgi Sızıntısı ve Yetkisiz Değişiklik**
  - **Konum:** `src/Notum.App/Views/NoteEditorView.xaml` (`L68-163`, `L251`, `L265-339`, `L606-688`), `src/Notum.App/Views/NoteEditorView.xaml.cs` (`L360`), `src/Notum.App/ViewModels/NoteEditorViewModel.cs` (`L439-568`, `L740`).
  - **Kök Neden:** `IsLockedAndSealed == true` iken yalnızca ana içerik gizleniyor; başlık `TextBox`'ı (`IsReadOnly="{Binding IsDeleted}"`) düzenlenebiliyor, klasör/pin/favori/etiket/hatırlatıcı değiştirilebiliyor ve **ek dosyaları tamamen görünür, tıklanıp açılabilir ve silinebilir** durumda kalıyor. Ayrıca `ToggleLockAsync` (`L740`), oturumda kilidi açılmış bir notta kullanıcıdan yeniden parola veya onay istemeden `_sessionPassword` ile kalıcı kilidi tek tıkla kaldırabiliyor.
  - **Önerilen Çözüm:** `IsLockedAndSealed` iken başlık, klasör, etiket, hatırlatıcı, ek ekleme/silme/açma kontrollerini gizle veya salt-okunur/devre dışı yap; kalıcı kilit kaldırma işleminde her zaman onay diyaloğu ve/veya yeniden parola doğrulaması iste.

- [x] **`SEC-07` [Yüksek] Brute-Force Hız Sınırlaması Eksikliği ve Zayıf Parola Politikası**
  - **Konum:** `src/Notum.App/ViewModels/MainViewModel.cs` (`TryUnlockDashboard`), `src/Notum.App/ViewModels/NoteEditorViewModel.cs` (`UnlockWithPasswordAsync`), `src/Notum.App/ViewModels/SettingsViewModel.cs` (`L566`), `src/Notum.App/Views/Dialogs/PasswordDialog.xaml.cs` (`L47`).
  - **Kök Neden:** Ardışık hatalı parola denemelerinde gecikme (exponential backoff) veya geçici kilitleme mekanizması yok. Minimum parola uzunluğu 4 karakter ve kullanıcıya parola gücü geri bildirilmiyor.
  - **Önerilen Çözüm:** 3–5 hatalı denemeden sonra artan bekleme süresi (örn. 2 sn → 5 sn → 15 sn → 60 sn) ve geri sayım göstergesi ekle; yeni parolalar için önerilen minimum uzunluğu 8 karaktere yükselt (mevcut 4+ karakterli parolaların açılmasını bozmadan) ve parola gücü göstergesi ekle.

- [ ] **`SEC-08` [Orta] JSON Yedeklemede Hassas Ayar Sızıntısı ve Ayar Yolu Enjeksiyonu**
  - **Konum:** `src/Notum.App/Services/ExportService.cs` (`L41-53`, `L160`, `L281-286`).
  - **Kök Neden:** `ExportJsonAsync` tüm `AppSettings` tablosunu (`DashboardLockSalt`, `DashboardLockHash`, `DashboardLockHint` dahil) düz JSON'a aktarıyor. `ImportJsonBackupAsync` ise `RestorableSettingKeys` içindeki `AutoBackupFolder` gibi dosya sistemi yolunu dışarıdan gelen JSON'dan hiçbir doğrulama yapmadan (`UNC` / sistem dizini kontrolü olmadan) kabul ediyor.
  - **Önerilen Çözüm:** Dışa aktarımda güvenlik anahtarlarını (`DashboardLock*`) açıkça hariç tut (allowlist yaklaşımı). İçe aktarımda `AutoBackupFolder` gibi yol ayarlarını kullanıcı onayına bağla ve geçersiz/sistem yollarını reddet; sayısal ayarları `Math.Clamp` ile sınırla.

- [ ] **`SEC-09` [Orta] `explorer.exe` Çağrısında Tırnaksız Yol Geçişi**
  - **Konum:** `src/Notum.App/Views/Dialogs/SettingsDialog.xaml.cs` (`L63`).
  - **Kök Neden:** `Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true })` çağrısında `dir` tırnaklanmamış veya `ArgumentList` ile verilmemiş; boşluk/özel karakter içeren klasör yollarında hatalı ayrıştırma veya hata yakalanmaması riski var.
  - **Önerilen Çözüm:** `UseShellExecute = false` + `psi.ArgumentList.Add(dir)` veya tırnaklı güvenli yol ve `try/catch` + `AppLogger.LogError` kullan.

---

## 4. Hatalar ve Buglar (`BUG-01` – `BUG-14`)

- [x] **`BUG-01` [Kritik] ZIP Geri Yüklemede Ekler, Şablonlar ve `notum.db` Kaybı**
  - **Konum:** `src/Notum.App/Services/BackupService.cs` (`L115-137`), `src/Notum.App/Services/ExportService.cs` (`L18-27`, `NotumBackupDto`).
  - **Kök Neden:** `NotumBackupDto` içinde `Attachments`, `NoteTemplates` ve `WritingActivity` koleksiyonları yok. Geri yükleme sırasında `Attachments/` klasörü eski `Note.Id` klasörleriyle doğrudan kopyalanıyor, fakat `ImportJsonBackupAsync` notları yeni `Note.Id` değerleriyle oluşturuyor ve `Attachments` tablosuna hiçbir kayıt eklemiyor. Ayrıca ZIP içindeki `notum.db` anlık görüntüsü geri yüklemede hiç kullanılmıyor.
  - **Önerilen Çözüm:** `NotumBackupDto`'ya `Attachments`, `NoteTemplates` ve `WritingActivity` ekle; `noteIdMap` kullanarak ek dosyalarını yeni `Note.Id` klasörlerine kopyalayıp DB'ye kaydet. İsteğe bağlı olarak "Temiz Tam Geri Yükle (`notum.db`)" ve "Mevcut Verilerle Birleştir (`backup.json`)" modlarını ayır.

- [x] **`BUG-02` [Kritik] JSON İçe Aktarmada Kilitli Notların Bozulması**
  - **Konum:** `src/Notum.App/Data/NoteRepository.cs` (`L396-442`, `ImportNoteAsync`).
  - **Kök Neden:** `ImportNoteAsync` yalnızca açık not alanlarını yazıyor; `IsLocked`, `LockSalt`, `LockHash` ve `LockHint` sütunları `INSERT` sorgusunda yok. Sonuç olarak yedekten geri yüklenen şifreli notlar `IsLocked = 0` olarak ekleniyor ve `ENCv1:...` ham şifreli metni düz metin olarak görünüyor.
  - **Önerilen Çözüm:** `ImportNoteAsync` içinde `IsLocked`, `LockSalt`, `LockHash`, `LockHint` sütunlarını koru; kilitli notlar için metrik/excerpt değerlerini sıfır/kilitli uyarısıyla yaz.

- [x] **`BUG-03` [Yüksek] `Ctrl+V` Görsel Yapıştırmada `async void` + `e.Handled` Yarış Hatası**
  - **Konum:** `src/Notum.App/Views/NoteEditorView.xaml.cs` (`L134-166`).
  - **Kök Neden:** `EditorTextBox_OnPreviewKeyDown` içinde `await TryPasteClipboardImageAsync()` çağrıldıktan sonra `e.Handled = true` atanıyor. WPF olay yönlendirmesi ilk `await` noktasında senkron döndüğü için `e.Handled = true` geç kalıyor ve WPF varsayılan yapıştırma davranışını çalıştırabiliyor.
  - **Önerilen Çözüm:** `Clipboard.ContainsImage()` kontrolünü senkron yap; görsel varsa `e.Handled = true` değerini `await` öncesinde ata ve asenkron yapıştırmayı `AppLogger.RunSafeAsync` ile güvenli şekilde başlat.

- [x] **`BUG-04` [Yüksek] `DialogDragHelper` `PasswordBox`'ı Etkileşimli Kontrol Saymıyor**
  - **Konum:** `src/Notum.App/Views/Dialogs/DialogDragHelper.cs` (`L39-47`).
  - **Kök Neden:** WPF'de `PasswordBox`, `TextBoxBase` sınıfından türemediği için `IsInteractiveOrigin` içinde kontrol edilmiyor. Parola kutusu içinde fareyle metin seçmeye/tıklamaya çalışmak tüm diyaloğu sürüklüyor.
  - **Önerilen Çözüm:** `or PasswordBox` koşulunu `IsInteractiveOrigin` listesine ekle (benzer şekilde `ComboBoxItem` / `CheckBox` kontrolünü de doğrula).

- [x] **`BUG-05` [Yüksek] Kapanışta `WpfDispatcherService` Yanlış Thread Hatası**
  - **Konum:** `src/Notum.App/Services/IDispatcherService.cs` (`L23`, `L35`, `L47`).
  - **Kök Neden:** Koşul `disp is { HasShutdownStarted: false, HasShutdownFinished: false } && !disp.CheckAccess()` şeklinde yazıldığı için kapanış başladığında `else` koluna düşüyor ve arka plan thread'inde UI aksiyonu çalıştırılıyor (cross-thread `InvalidOperationException` riski).
  - **Önerilen Çözüm:** Dispatcher kapanmaya başladıysa `else` kolunda arka plan thread'inden çağırmak yerine işlemi sessizce atla (no-op) veya `CheckAccess()` doğruysa doğrudan çalıştır.

- [x] **`BUG-06` [Yüksek] Tepsiye Gizlenme ve Windows Oturum Kapanışında Veri Kaybı**
  - **Konum:** `src/Notum.App/MainWindow.xaml.cs` (`L193-198`), `src/Notum.App/App.xaml.cs`.
  - **Kök Neden:** `ShouldHideToTrayOnClose` `true` döndüğünde pencere doğrudan `Hide()` ediliyor; bekleyen otomatik kayıt (`FlushAsync`) ve pencere konumu/boyutu kaydı yapılmıyor. Ayrıca `Application.SessionEnding` (Windows kapatma/oturum sonlandırma) yakalanmadığı için son 10 saniyedeki değişiklikler kaybolabilir.
  - **Önerilen Çözüm:** Tepsiye gizlenmeden önce `FlushAsync` (ve gerekirse pencere boyutu kaydı) çalıştır; `App.OnStartup` içinde `SessionEnding` olayını dinleyip senkron/süre sınırlı flush yap.

- [ ] **`BUG-07` [Yüksek] `NoteCard` Sürükle-Bırak Sonrası İlk Tıklama Yutuluyor & Klavye Çoklu Seçim Hatası**
  - **Konum:** `src/Notum.App/Controls/NoteCard.xaml.cs` (`L107-119`, `L140-147`).
  - **Kök Neden:** `DragDrop.DoDragDrop(...)` bloklayıcı çağrı bittikten sonra `_isDragging = false` sıfırlanmıyor; bir sonraki tıklama `MouseLeftButtonUp` içinde yutuluyor. Ayrıca `UserControl_OnKeyDown` `Enter`/`Space` tuşunda `IsMultiSelectMode` kontrolü yapmadan notu açıyor.
  - **Önerilen Çözüm:** `DoDragDrop` çağrısını `try { ... } finally { _isDragging = false; }` içine al; `ExecuteOpen()` veya `UserControl_OnKeyDown` içinde çoklu seçim modundaysa `ToggleBulkSelectCommand` çalıştır.

- [ ] **`BUG-08` [Yüksek] `CommandPalette` Tırnaklı Arama Operatörü Ayrıştırma Hatası**
  - **Konum:** `src/Notum.App/ViewModels/CommandPaletteViewModel.cs` (`L173-206`).
  - **Kök Neden:** `Regex.Matches(input, @"[^\s""]+|""([^""]*)""")` deseni `folder:"İş Notları"` ifadesini `folder:` ve `"İş Notları"` olarak iki ayrı parçaya bölüyor. Çok kelimeli klasör/etiket araması çalışmıyor, birden fazla `tag:` operatörü birbirini eziyor ve `is:`/operatör eşleşmeleri Türkçe kültür duyarlı değil.
  - **Önerilen Çözüm:** `key:"çok kelimeli değer"` kalıbını tek parça yakalayan regex kullan (örn. `(?:(?<k>[a-zA-ZçğıöşüÇĞİÖŞÜ]+):)?(?:"(?<q>[^"]*)"|(?<v>\S+))`) ve birden fazla `tag:` filtresini liste olarak destekle.

- [ ] **`BUG-09` [Orta] `NoteWorkspaceViewModel.AreNoteListFieldsEqual` Eksik Alanlar**
  - **Konum:** `src/Notum.App/ViewModels/NoteWorkspaceViewModel.cs` (`L201-235`).
  - **Kök Neden:** Yerinde güncelleme karşılaştırmasında `IsLocked` ve `NextReminderAt` (ayrıca `LockHint`) alanları kontrol edilmiyor. Not kilitlendiğinde veya hatırlatıcı eklendiğinde/ertelendiğinde listedeki kart rozeti güncellenmiyor.
  - **Önerilen Çözüm:** `a.IsLocked != b.IsLocked || a.NextReminderAt != b.NextReminderAt` karşılaştırmalarını ekle.

- [ ] **`BUG-10` [Orta] Tekrarlı Hatırlatıcı Çoğaltma ve Gecikmiş Alarm Hesabı**
  - **Konum:** `src/Notum.App/Data/ReminderRepository.cs` (`L173-222`, `L241-247`).
  - **Kök Neden:** `ToggleCompleteAsync` transaction kullanmıyor. Tekrarlı bir alarm tamamlandıktan sonra geri alınıp tekrar tamamlanırsa her seferinde yeni bir mükerrer alarm ekleniyor. Ayrıca bilgisayar günlerce kapalı kaldıktan sonra tamamlanan alarmda `ComputeNextOccurrence` hâlâ geçmiş bir tarih üretiyor.
  - **Önerilen Çözüm:** İşlemi tek SQLite transaction içinde yürüt; bir sonraki tarih `<= DateTime.Now` olduğu sürece ileri sar; mükerrer kontrolü (`EXISTS` aynı `NoteId`, `Title`, `RemindAt`) ekle.

- [ ] **`BUG-11` [Orta] Tüm Notlar ve Klasörler Silinince Demo Verilerinin Geri Gelmesi & Sahte Ek Boyutları**
  - **Konum:** `src/Notum.App/Data/DatabaseInitializer.cs` (`L40-43`, `L633`, `L802-803`, `L917-941`).
  - **Kök Neden:** `SeedIfEmpty` her açılışta `Notes == 0 && Notebooks == 0` kontrolü yapıyor; kalıcı bir `InitialSeedCompleted` bayrağı olmadığı için kullanıcı tüm verilerini silerse örnek notlar/klasörler bir sonraki açılışta yeniden oluşuyor. Ayrıca örnek 2 ek dosyası diske ~60 byte yazılırken veritabanına sabit `18_420` ve `6_140` byte olarak kaydediliyor.
  - **Önerilen Çözüm:** `AppSettings` içinde `InitialSeedCompleted = '1'` bayrağı tut; örnek eklerin boyutunu `new FileInfo(path).Length` ile gerçek dosya boyutundan al.

- [ ] **`BUG-12` [Orta] `MigrateToV4DefaultsAndSecurity` Kullanıcı Tercihini Eziyor**
  - **Konum:** `src/Notum.App/Data/DatabaseInitializer.cs` (`L166-167`, `L53-71`).
  - **Kök Neden:** `MinimizeToTray` ayarı `ON CONFLICT(Key) DO UPDATE SET Value = 'true'` ile mevcut kullanıcının `false` tercihini zorla `true` yapıyor. Ayrıca v3–v5 migrasyonları tek transaction içinde çalışmadığı için yarıda kalma durumunda tutarsız şema bırakabilir.
  - **Önerilen Çözüm:** `INSERT OR IGNORE` kullan ve her sürüm geçişini `SetUserVersion` ile birlikte tek transaction içinde sar.

- [ ] **`BUG-13` [Orta] Türkçe Büyük/Küçük Harf Tutarsızlığı (Bul/Değiştir ve SQLite Arama)**
  - **Konum:** `src/Notum.App/Views/NoteEditorView.xaml.cs` (`L280`, `L297`, `L324`), `src/Notum.App/Data/NoteRepository.cs` (`L182`, `L218`, `L300`).
  - **Kök Neden:** Editörde "Bul" `OrdinalIgnoreCase`, "Değiştir/Say" ise `RegexOptions.IgnoreCase` kullanıyor ve `EditorTextBox.TextChanged` olduğunda eşleşme sayısı güncellenmiyor. SQLite'ın yerleşik `LIKE` ve `COLLATE NOCASE` operatörleri ise yalnızca ASCII harflerinde duyarsız çalıştığından `İ/i`, `I/ı`, `Ş/ş`, `Ğ/ğ`, `Ç/ç`, `Ö/ö`, `Ü/ü` eşleşmeleri başarısız oluyor.
  - **Önerilen Çözüm:** Bul/Değiştir mantığını tek bir `tr-TR` kültür uyumlu yardımcı sınıfta birleştir ve `EditorTextBox.TextChanged` (debounce'lu) ile eşleşme sayısını güncelle. SQLite tarafında Türkçe normalizasyonlu FTS5 / özel collation (`tr-TR`) veya arama anahtarı sütunu değerlendir.

- [ ] **`BUG-14` [Orta] Diğer İşlevsel Hatalar (Toplu Liste)**
  - `src/Notum.App/Data/NoteRepository.cs` (`L523-556`, `DuplicateAsync`): Kilitli not çoğaltılırken etiketler kopyalanmıyor ve aynı ciphertext/salt/nonce paylaşılıyor.
  - `src/Notum.App/ViewModels/NoteEditorViewModel.cs` (`L585`, `MoveToTrashAsync`): `FlushAsync` yerine `CancelPending()` çağrılıyor; çöpe taşınıp geri yüklenen notta son kaydedilmemiş değişiklikler kayboluyor.
  - `src/Notum.App/ViewModels/SettingsViewModel.cs` (`L463`, `L508`, `L530`, `L553`): JSON/ZIP/Markdown içe aktarımından sonra açık olan Ayarlar penceresindeki Tema/Klasör/Etiket listeleri (`RefreshThemesAsync`, `RefreshFoldersAsync`, `RefreshTagsAsync`) yenilenmiyor.
  - `src/Notum.App/Services/ExportService.cs` (`L84`, `L116`, `ExportMarkdownNotesAsync`): `EscapeYaml` `\r`/`\n` kaçışlamıyor ve etiketler YAML kaçışı/tırnaklama olmadan yazılıyor.
  - `src/Notum.App/Services/MarkdownImportService.cs` (`L15`, `L143`): Çok satırlı YAML `tags:\n  - ...` listesi ayrıştırılmıyor; `InlineTagRegex` `#FF00AA` hex renklerini, `#1234` sayılarını ve URL fragment'larını yanlışlıkla etiket olarak algılıyor.
  - `src/Notum.App/Services/ExportService.ExportPdfAsync` (`L402-525`): Yatay çizgi (`---`), üstü çizili (`~~metin~~`), iç içe liste girintisi, hyperlink URL'leri ve gömülü `attachment:` görselleri PDF'e aktarılmıyor.
  - `src/Notum.App/ViewModels/CalendarAgendaViewModel.cs` (`L97-113`): 42 hücreli takvimde önceki/sonraki aydan taşan günlerin not/hatırlatıcı sayıları hep `0` görünüyor.
  - `src/Notum.App/MainWindow.xaml.cs` (`L382-383`, `CalculateNormalMaxWidth`): Normal modda pencere genişliği 4K/geniş ekranlarda dahi sabit `1280px` ile kısıtlanmış.

---

## 5. Defansif Programlama ve Kırılma Koruması Eksiklikleri (`DEF-01` – `DEF-08`)

- [x] **`DEF-01` [Kritik] Korumasız `async void` Olay İşleyicileri**
  - **Konum:** `src/Notum.App/Views/Dialogs/TemplatePickerDialog.xaml.cs` (`L19`, `L48`), `src/Notum.App/Views/Dialogs/SettingsDialog.xaml.cs` (`L72`, `L84`, `L98`).
  - **Kök Neden:** `try/catch` içermeyen `async void` metotlarda oluşacak herhangi bir DB/IO istisnası doğrudan uygulamayı çökertebilir.
  - **Önerilen Çözüm:** Tüm `async void` işleyicilerini `try/catch` veya `AppLogger.RunSafeAsync` ile sar ve kullanıcıya anlaşılır hata mesajı göster.

- [x] **`DEF-02` [Yüksek] Açılış ve Global Çökme Kurtarma Akışı Eksikliği**
  - **Konum:** `src/Notum.App/App.xaml.cs` (`L25-88`).
  - **Kök Neden:** `AppCompositionRoot.Create()` veya `_trayService.Initialize()` sırasında DB bozulması/kilitlenmesi gibi bir hata çıkarsa kullanıcı dostu kurtarma ekranı (log yolu, yedekten dönme, salt-okunur deneme) açılmıyor; `DispatcherUnhandledException` yalnızca log yazıp `args.Handled` atamadığı için uygulama sessizce kapanıyor.
  - **Önerilen Çözüm:** Başlangıç akışını `try/catch` içine alıp kurtarma diyaloğu sun; kritik olmayan UI hatalarında `app.log` kaydı ve güvenli kullanıcı bildirimi yap.

- [x] **`DEF-03` [Yüksek] `AutoSaveService` Eşzamanlılık ve `Dispose` Yarışları**
  - **Konum:** `src/Notum.App/Services/AutoSaveService.cs` (`L55-56`, `L150-162`, `L228-269`).
  - **Kök Neden:** `RunClaimedSaveAsync` içindeki `await _saveLock.WaitAsync()` bloğu `try` dışında kalıyor; `FlushAsync` ile `Dispose` eşzamanlı çağrıldığında `SemaphoreSlim` kullanım yarışı veya iptal edilmiş `CancellationTokenSource` üzerinde erken `Dispose()` oluşabilir.
  - **Önerilen Çözüm:** `WaitAsync()` çağrısını `try` bloğuna al, `ObjectDisposedException` durumunu deterministik yönet ve CTS ömrünü görev tamamlandıktan sonra kapat (veya tek uzun ömürlü timer/channel tabanlı kuyruk yapısına geç).

- [x] **`DEF-04` [Yüksek] Eksik Transaction ve Atomiklik**
  - **Konum:**
    - `src/Notum.App/Services/ExportService.cs` (`ImportJsonBackupAsync`)
    - `src/Notum.App/ViewModels/SettingsViewModel.cs` (`EnableDashboardLockAsync`, `ChangeDashboardLockPasswordAsync`, `DisableDashboardLockAsync`)
    - `src/Notum.App/ViewModels/MainViewModel.cs` (`BulkMoveNotesAsync`, `BulkTagNotesAsync`, `BulkArchiveNotesAsync`, `BulkDeleteNotesAsync`)
    - `src/Notum.App/Services/ReminderNotificationService.cs` (`RefreshAsync`)
    - `src/Notum.App/Data/DatabaseInitializer.cs` (v3–v5 geçişleri)
  - **Kök Neden:** Çoklu DB yazımlarında ara bir adımda hata olursa (ör. `DashboardLockEnabled='true'` yazılıp `Hash` yazılamazsa veya toplu işlemin yarısı tamamlanırsa) veri tutarsız kalıyor.
  - **Önerilen Çözüm:** İlgili çoklu yazımları tek `SqliteTransaction` içine al; `SettingsRepository`'ye `SetManyAsync` ekle.

- [x] **`DEF-05` [Yüksek] Kaynak Tüketimi ve Boyut Sınırı Korumasızlığı**
  - **Konum:** `src/Notum.App/Services/MarkdownImportService.cs`, `src/Notum.App/ViewModels/SettingsViewModel.cs` (`L552`), `src/Notum.App/Services/ExportService.cs` (`L175`), `src/Notum.App/Views/NoteEditorView.xaml.cs` (`L198-221`), `src/Notum.App/Services/AppLogger.cs`.
  - **Kök Neden:**
    1. `MarkdownImportService` dosya boyutu sınırı ve dosya bazlı hata izolasyonu (bir bozuk dosya tüm aktarımı durdurur) içermiyor.
    2. `ImportMarkdownFolderAsync` (`L552`) UI thread'inde senkron `Directory.GetFiles(..., AllDirectories)` çağırıyor; büyük klasörlerde UI donar ve erişim reddedilen tek alt klasörde tüm işlem patlar.
    3. `ImportJsonBackupAsync` dosya boyutu sınırı olmadan tüm JSON'u belleğe okuyor (`ReadAllTextAsync`).
    4. `TryPasteClipboardImageAsync` dev bitmap/boyut kontrolü ve `COMException` (pano kilitli) yeniden denemesi içermiyor.
    5. `AppLogger` log dosyalarında (`app.log`, `crash.log`) boyut limiti veya rotasyon yapmıyor.
  - **Önerilen Çözüm:** Dosya/JSON için üst boyut sınırı (örn. 50–100 MB) ve akış (`Stream`) okuma ekle; klasör taramayı `Task.Run` + `EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true }` ile yap; pano yapıştırmada `COMException` yakala; `AppLogger` için 5 MB boyut limiti + en fazla 3 arşiv dosyası rotasyonu ekle.

- [ ] **`DEF-06` [Orta] Yarış Koşulları ve Veri Koruma Muhafızları**
  - **Konum:** `src/Notum.App/ViewModels/CalendarAgendaViewModel.cs`, `src/Notum.App/Services/ReminderNotificationService.cs`, `src/Notum.App/ViewModels/NoteEditorViewModel.cs`, `src/Notum.App/Data/NoteRepository.cs` (`L470-484`), `src/Notum.App/Services/AttachmentService.cs` (`L37-59`).
  - **Kök Neden:**
    1. `CalendarAgendaViewModel`: Hızlı ay/gün geçişlerinde önceki async sorgu sonrakinin UI durumunu ezebiliyor (versiyon sayacı yok).
    2. `ReminderNotificationService`: Timer tick'i çalışırken önceki `RefreshAsync` bitmemişse aynı alarm iki kez bildirilebilir (re-entrancy kilidi yok).
    3. `NoteEditorViewModel`: `AttachDroppedFileAsync` / `ToggleLockAsync` sırasında not değiştirilirse yanlış nota ek/kilit uygulanabilir; ayrıca `RefreshBacklinksAsync` sonrası `_loadVersion` kontrolü her yolda eksiksiz olmalı.
    4. `NoteRepository.UpdateContentAsync`: `WHERE Id = $id` ifadesinde `AND IsLocked = 0` muhafızı yok; yarış durumunda kilitli notun şifreli içeriği düz metinle ezilebilir.
    5. `AttachmentService`: Boyut kontrolü ile `File.Copy` arasında TOCTOU ve büyük dosyalarda UI thread'inde senkron `File.Copy` donması var.
  - **Önerilen Çözüm:** `CalendarAgendaViewModel`'e sorgu versiyonu, `ReminderNotificationService`'e `SemaphoreSlim(1,1)` / re-entrancy koruması, `UpdateContentAsync`'e `AND IsLocked = 0` şartı ve `AttachmentService`'e akış tabanlı asenkron + boyut limitli kopyalama ekle.

- [ ] **`DEF-07` [Orta] Onay, Yol Doğrulama ve Kullanıcı Dostu Hata Katmanı**
  - **Konum:** `src/Notum.App/Views/Dialogs/TemplatePickerDialog.xaml.cs` (`L48`), `src/Notum.App/MainWindow.xaml.cs` (`L440`), `src/Notum.App/ViewModels/SettingsViewModel.cs` (`L349`, `L379`).
  - **Kök Neden:** Özel şablon silmede onay diyaloğu yok; `MainWindow.TitleBar_OnMouseLeftButtonDown` içindeki `DragMove()` çağrısı `try/catch (InvalidOperationException)` içinde değil; `AutoBackupFolder` yazma izni/geçerlilik doğrulaması yapılmıyor; birçok yerde teknik `ex.Message` doğrudan kullanıcıya gösteriliyor.
  - **Önerilen Çözüm:** Şablon silmeye `ConfirmDialog` ekle; `TitleBar` sürüklemeyi `DialogDragHelper.TryDragMove` ile birleştir; yedek klasörü seçimi/kayıt sırasında erişim ve yazılabilirlik testi yap; kullanıcı mesajları ile teknik log ayrıntılarını ayır.

- [ ] **`DEF-08` [Orta] Kaynak Sızıntıları ve Olay Abonelik Temizliği**
  - **Konum:** `src/Notum.App/Services/TrayNotificationService.cs` (`L62-103`), `src/Notum.App/MainWindow.xaml.cs` (`L51-57`), `src/Notum.App/Views/NoteListView.xaml.cs`, `src/Notum.App/AppCompositionRoot.cs`, `src/Notum.App/Converters/ValueConverters.cs` (`L126`).
  - **Kök Neden:** `TrayNotificationService.CreateAppTrayIcon` fallback kolunda `bmp.GetHicon()` sonrası `DestroyIcon` çağrılmıyor ve `ContextMenuStrip` ile `Icon` dispose edilmiyor. `MainWindow` kapanışta `HwndSource.RemoveHook` ve VM `PropertyChanged` aboneliklerini çözmüyor. `HexToTintedBrushConverter` catch kolunda dönen `SolidColorBrush` `Freeze()` edilmiyor.
  - **Önerilen Çözüm:** `TrayNotificationService`'te `ContextMenuStrip`, `Icon` ve unmanaged icon handle'ını düzgün temizle; `MainWindow` `Closed` olayında event/hook aboneliklerini çöz; fallback fırçayı `Freeze()` edilmiş statik instance yap.

---

## 6. Yapısal, Mimari, Frontend, Backend ve API/Entegrasyon Değerlendirmesi (`ARC-01` – `ARC-07`)

- [ ] **`ARC-01` [Yüksek] God ViewModel Ayrıştırması ve Diyalog Soyutlaması**
  - **Konum:** `MainViewModel.cs` (**1.126 satır**), `SettingsViewModel.cs` (**1.011 satır**), `NoteEditorViewModel.cs` (**909 satır**), `MainWindow.xaml.cs` (`L88-173`).
  - **Sorun:** Ana iş akışları, toplu işlemler, şablon/wikilink yönetimi, güvenlik kilidi ve diyalog yönlendirmesi üç büyük ViewModel'de toplanmış. `MainWindow`, 10+ `Func<>`/`Action<>` hook'u ile ViewModel'lere bağlanıyor ve `ExportDialog` / `SettingsDialog` içinde servis çağrıları tekrarlanıyor.
  - **Önerilen Çözüm:** `IDialogService` ve `IFileDialogService` arayüzleri tanımla; `MainViewModel` içindeki toplu işlemleri `BulkNoteOperationsService`, kilit/güvenlik durumunu `DashboardLockCoordinator`, `SettingsViewModel` sekmelerini ise odaklanmış alt ViewModel'lere (`GeneralSettingsVm`, `ThemeSettingsVm`, `FolderSettingsVm`, `TagSettingsVm`, `BackupSettingsVm`, `SecuritySettingsVm`) böl.

- [ ] **`ARC-02` [Yüksek] Performans ve Ölçeklenebilirlik İyileştirmeleri**
  - **Konum:** `WikiLinkService.cs` (`L45`), `MainViewModel.cs` (`L979`), `NoteEditorViewModel.cs` (`L305-310`), `NoteListView.xaml` (`L154-159`), `NoteEditorView.xaml` (`L606-688`), `SqliteConnectionFactory.cs` (`L59-69`).
  - **Sorunlar:**
    1. `WikiLinkService.FindBacklinksAsync` ve `OpenOrCreateWikiLinkAsync` her çağrıda `GetAllForExportAsync()` ile **tüm veritabanındaki not içeriklerini** belleğe çekiyor (büyük arşivlerde ciddi yavaşlama ve bellek kullanımı).
    2. `NoteEditorViewModel.OnContentChanged` her tuş vuruşunda senkron olarak metrik, kontrol listesi ve `[[WikiLink]]` regex taraması yapıyor.
    3. `NoteListView.xaml` Kart Görünümü (`ScrollViewer` + `ItemsControl` + `UniformGrid`) sanallaştırmasız; binlerce notta UI donması yaşanabilir.
    4. `NoteEditorView.xaml` içinde Ekler ve Hatırlatıcılar listelerinde `MaxHeight` + `ScrollViewer` yok; çok sayıda ek/hatırlatıcı ana editör alanını sıkıştırabilir.
    5. `SqliteConnectionFactory.CreateConnection()` senkron `Open()` yapıyor ve her sorguda `PRAGMA` çalıştırıyor.
  - **Önerilen Çözüm:** `NoteLinks(SourceNoteId, TargetTitle)` tablosunu not kaydında güncelleyerek geri bağlantıları indeksli SQL ile getir; `OnContentChanged` analizine 150–250 ms debounce uygula; kart görünümünde sanallaştırılmış wrap/grid panel kullan; ekler/hatırlatıcılar şeritlerine `MaxHeight` + `ScrollViewer` ekle; `Microsoft.Data.Sqlite` havuzlu bağlantı ve asenkron açılış kullan.

- [ ] **`ARC-03` [Orta] Ölü Kod, Yarım Kalmış Akış ve Dokümantasyon Tutarsızlıkları**
  - **Konum:** `Views/Dialogs/ExportDialog.xaml(.cs)`, `MainViewModel.ShowExportDialog`, `SidebarViewModel.RequestExportCommand`, `NoteEditorViewModel.ResolveAttachmentPath`, `DatabaseInitializer.cs` (`WritingActivity`), `README.md` (`L11`, `L14`, `L51`).
  - **Sorunlar:**
    - `4c919cb` commit'iyle `MarkdownFlowDocumentRenderer.cs` silinmiş; buna rağmen `README.md` ve kod tabanı `attachment:` görsellerini hâlâ eklemeye devam ediyor ancak görüntüleyecek bir önizleyici yok.
    - `ExportDialog.xaml(.cs)`, `MainViewModel.ShowExportDialog` ve `SidebarViewModel.RequestExportCommand` artık kullanılmıyor (Ayarlar > Yedekle/Dışa Aktar sekmesine taşındı).
    - `NoteEditorViewModel.ResolveAttachmentPath` hiçbir UI bileşeni tarafından çağrılmıyor.
    - `WritingActivity` tablosu ve `GetDashboardStatsAsync` / `GetWeeklyActivityAsync` metotları UI'da kullanılmadığı halde her not kaydında ek DB yazma maliyeti üretiyor.
  - **Önerilen Çözüm:** Kullanılmayan diyalog ve komutları temizle; `README.md` dosyasını gerçek özellik durumuyla senkronize et; `WritingActivity` ya bir istatistik paneliyle kullanılsın ya da sadeleştirilsin.

- [ ] **`ARC-04` [Orta] Frontend (WPF) Erişilebilirlik, Klavye Navigasyonu ve Yerelleştirme**
  - **Konum:** `src/Notum.App/Views/*.xaml`, `src/Notum.App/Views/Dialogs/*.xaml`, `src/Notum.App/Controls/NoteCard.xaml`.
  - **Sorun:** İkon butonlarında ve özel şablonlu kontrollerde `AutomationProperties.Name` / `HelpText` tanımları eksik; ekran okuyucu desteği, tutarlı `FocusVisualStyle` ve `TabIndex` düzeni yok. Tüm UI metinleri doğrudan XAML/C# içine gömülü.
  - **Önerilen Çözüm:** Tüm etkileşimli kontrollere `AutomationProperties.Name` ve görünür klavye odak halkası ekle; metinleri `.resx` veya `ResourceDictionary` tabanlı çoklu dil (TR/EN) altyapısına taşımak için temel hazırla.

- [ ] **`ARC-05` [Orta] Backend (SQLite / FTS5) İyileştirmeleri**
  - **Konum:** `src/Notum.App/Data/NoteRepository.cs` (`L238-321`, `L561`), `src/Notum.App/Data/DatabaseInitializer.cs` (`L600-618`).
  - **Sorunlar:**
    1. `SearchAdvancedAsync` operatörlü aramalarda (`tag:... metin`) FTS5 yerine yalnızca `LIKE` kullanıyor.
    2. `NotesFts` tetikleyicileri kilitli notların `ENCv1:...` base64 şifreli içeriklerini indeksleyerek FTS indeksini gereksiz şişiriyor.
    3. Veritabanı için `PRAGMA integrity_check`, `VACUUM` veya `NotesFts` `rebuild` bakım aracı yok.
    4. `NoteRepository.DuplicateAsync` içinde `new TagRepository(_factory)` doğrudan oluşturuluyor (DI / sorumluluk sınırı ihlali).
  - **Önerilen Çözüm:** `SearchAdvancedAsync`'e FTS5 CTE desteği ekle; `Notes_AI`/`Notes_AU` tetikleyicilerinde `WHEN new.IsLocked = 0` filtresi uygula ve kilitlendiğinde FTS'ten sil; Ayarlar'a veritabanı bakım/sağlık kontrolü ekle; `DuplicateAsync` için `ITagRepository` enjekte et.

- [ ] **`ARC-06` [Orta] Uzak API ve Bulut Senkronizasyon Hazırlığı (İleriye Dönük Mimari)**
  - **Mevcut Durum:** Uygulamada henüz bir HTTP/REST API istemcisi veya arka uç servisi bulunmuyor; tüm veri yerel SQLite dosyasında yaşıyor.
  - **Gelecekteki API Entegrasyonu İçin Gereken Defansif Yapı Taşları:**
    - Her tablo için küresel benzersiz `SyncId` (GUID / UUIDv7), `RowVersion` / `ETag` ve UTC `LastModifiedUtc`.
    - Kalıcı silmeleri cihazlar arasında yaymak için **tombstone** (silme kaydı) tablosu.
    - Çevrimdışı değişiklikler için yerel **Outbox kuyruğu** ve çakışma çözümleme (conflict copy / LWW) stratejisi.
    - `IHttpClientFactory` + timeout + jitter'lı yeniden deneme (retry) + devre kesici (circuit breaker / `Polly`) ve token/gizli anahtarlar için **Windows DPAPI / Credential Manager** saklama.

- [ ] **`ARC-07` [Düşük] Test Kapsamı ve CI/CD Eksiklikleri**
  - **Konum:** `tests/Notum.Tests/`, proje kök dizini.
  - **Sorun:** Path Traversal, Zip Slip, Zip Bomb, fail-closed ek açma, sealed-note erişim kısıtları, Türkçe karakterli arama/değiştirme, `ImportJsonBackupAsync` kilitli not testi, `AutoSaveService` dispose yarışı ve 5.000+ notluk stres testi eksik. Depoda `.github/workflows/` CI hattı ve merkezi paket yönetimi (`Directory.Packages.props`) bulunmuyor.
  - **Önerilen Çözüm:** Güvenlik ve regresyon test sınıfları (`SecurityAndPathTests`, `BackupIntegrityTests`, `TurkishSearchTests`, `ConcurrencyStressTests`) ekle; Windows runner'lı GitHub Actions CI (`dotnet build` + `dotnet test`) ve `Directory.Packages.props` kur.

---

## 7. Aşamalı Uygulama Yol Haritası

| Faz | Kapsam | Öncelik | İlgili Maddeler | Durum |
| :--- | :--- | :--- | :--- | :---: |
| **Faz 1** | Güvenlik & Veri Bütünlüğü (Acil) | Kritik | `SEC-01`, `SEC-02`, `SEC-03`, `SEC-04`, `SEC-06`, `BUG-01`, `BUG-02` | `[x]` Tamamlandı |
| **Faz 2** | Kararlılık, Eşzamanlılık & Defansif Programlama | Yüksek | `DEF-01` – `DEF-05`, `BUG-03` – `BUG-06`, `SEC-05`, `SEC-07` | `[x]` Tamamlandı |
| **Faz 3** | İşlevsel Hatalar, Türkçe Arama & UX Cilası | Orta/Yüksek | `BUG-07` – `BUG-14`, `DEF-06` – `DEF-08`, `SEC-08`, `SEC-09` | `[ ]` Onay Bekliyor |
| **Faz 4** | Mimari Yeniden Yapılandırma, Performans & Ölü Kod | Orta | `ARC-01` – `ARC-05` | `[ ]` Onay Bekliyor |
| **Faz 5** | Güvenlik/Stres Testleri, CI/CD & API Hazırlığı | Planlı | `ARC-06`, `ARC-07` | `[ ]` Onay Bekliyor |

---

## 8. Uygulamaya Eklenebilecek Yeni Özellikler (Ayrı Liste)

### A. Editör & Bilgi Yönetimi (PKM)
- [ ] **1. Canlı Markdown Önizleme & Bölünmüş Editör (Split Preview):** İsteğe bağlı açılıp kapanabilen, `attachment:` görsellerini ve `[[WikiLinks]]` tıklanabilir bağlantılarını gerçekten görüntüleyen hafif önizleme paneli (HTML/WebView2 yerine güvenli WPF/FlowDocument veya sandboxed WebView2).
- [ ] **2. `[[WikiLink]]` Otomatik Tamamlama (Autocomplete):** Editörde `[[` yazıldığında mevcut not başlıklarını filtreleyip anında bağlantı ekleyen açılır liste.
- [ ] **3. Not Sürüm Geçmişi (Revision History):** Otomatik/manuel kayıt anlarında önceki sürümleri saklama, fark (diff) görüntüleme ve tek tıkla eski sürüme dönme.
- [ ] **4. Görsel Bilgi Grafiği (Note Graph View):** Notlar, etiketler ve `[[WikiLinks]]` arasındaki ilişkileri gösteren etkileşimli ağ görünümü.
- [ ] **5. Slash Komut Menüsü (`/`):** Editörde `/` yazarak hızlıca tablo, kod bloğu, çağrı kutusu (callout), tarih/saat veya kontrol listesi ekleme.
- [ ] **6. Yapışık Kod Bloğu Söz Dizimi Vurgulama (Syntax Highlighting):** C#, SQL, Python, JS, JSON, YAML ve Bash blokları için temaya uyumlu renklendirme.
- [ ] **7. Sesli Not & Ek Dosya İçi Metin Önizleme:** Küçük `.txt`/`.md`/`.json`/`.png`/`.jpg` eklerini uygulama dışına çıkmadan hızlıca önizleme ve opsiyonel ses kaydı eki.
- [ ] **8. Özel Şablon Yönetimi Sekmesi:** Ayarlar içinde özel şablon oluşturma, düzenleme, kategori atama, `{{DATE}}`/`{{TIME}}`/`{{TITLE}}` değişkenleri ve silme.

### B. Güvenlik & Gizlilik
- [ ] **9. Gerçek Veritabanı Şifrelemesi (SQLCipher / At-Rest Encryption):** Tüm `notum.db` dosyasını ve ek dosyalarını diskte ana parola ile şifreleme; gerçek kriptografik kurtarma anahtarı (recovery key) desteği.
- [ ] **10. Windows Hello / Biyometrik Kilit Açma:** Dashboard Kilidi ve Gizlilik Kasası için parmak izi / yüz tanıma / PIN desteği.
- [ ] **11. Boşta Kalınca Otomatik Kilitleme (Idle Auto-Lock):** Belirlenen süre (1/5/15/30 dk) etkileşim olmadığında veya Windows ekranı kilitlendiğinde (`SessionSwitch`) otomatik kilitleme.
- [ ] **12. Pano Güvenliği (Clipboard Auto-Clear):** Şifreli bir nottan kopyalanan hassas verinin 30–60 sn sonra panodan otomatik temizlenmesi.
- [ ] **13. Şifreli ZIP Yedeği:** Dışa aktarılan `.zip` yedeklerinin parola korumalı AES-256 ile şifrelenmesi.

### C. Üretkenlik, Ajanda & Görev Yönetimi
- [ ] **14. Tüm Notlardan Birleşik Görev Görünümü (Global Task Center):** Tüm aktif notlardaki `- [ ]` maddelerini tek bir ekranda toplama, öncelik/son tarih filtreleme ve doğrudan buradan işaretleme.
- [ ] **15. Yazma İstatistikleri & Isı Haritası Paneli:** Halihazırda DB'de tutulan `WritingActivity` verilerini kullanarak haftalık/aylık kelime grafiği, yazma serisi (streak) ve hedef takibi.
- [ ] **16. Odak Modu (Zen Mode) & Pomodoro Zamanlayıcı:** Sol menüyü ve araç çubuklarını gizleyip tam ekran dikkat dağıtmayan yazma alanı + entegre çalışma sayacı.
- [ ] **17. Gelişmiş Hatırlatıcılar & Windows Toast Bildirimleri:** Eski WinForms balonları yerine aksiyon butonlu (`Tamamlandı`, `+15 dk Ertele`, `Notu Aç`) modern Windows 10/11 Toast bildirimleri ve özel tekrar kuralları (hafta içi her gün, her ayın 1'i vb.).
- [ ] **18. Çöp Kutusu Otomatik Temizleme:** Çöp kutusunda 30/60/90 günden eski notları isteğe bağlı otomatik temizleme politikası.

### D. Senkronizasyon, Bulut & API Entegrasyonları
- [ ] **19. Yerel Ağ / WebDAV / S3 / OneDrive Uyumlu Uçtan Uca Şifreli Senkronizasyon:** İsteğe bağlı olarak kullanıcı kendi bulut hesabına veya sunucusuna E2EE (uçtan uca şifreli) senkronizasyon yapabilsin.
- [ ] **20. Yerel CLI / URI Protokolü (`notum://`) & Hızlı Yakalama API'si:** `notum://open?id=...` bağlantıları, sistem genelinde global kısayol (`Win+Shift+N` hızlı not yakalama penceresi) ve isteğe bağlı yerel entegrasyon.
- [ ] **21. İçe / Dışa Aktarım Format Genişletmesi:** Evernote (`.enex`), Notion Markdown+CSV arşivi ve Obsidian Vault içe aktarma; HTML ve DOCX dışa aktarma.
- [ ] **22. İsteğe Bağlı Yerel Yapay Zeka (Ollama / Lokal LLM) Entegrasyonu:** Veriyi cihaz dışına çıkarmadan özet çıkarma, otomatik etiket önerisi, başlık üretme ve anlamsal (semantic) arama.

### E. Görünüm, UX & Masaüstü Entegrasyonu
- [ ] **23. Çoklu Sekme / Sabitlenmiş Editör Sekmeleri (Tabs):** Birden fazla notu aynı anda açık tutup aralarında `Ctrl + Tab` ile hızlı geçiş.
- [ ] **24. Klasör İç İçe Hiyerarşisi (Alt Klasörler):** `İş / Projeler / 2026` şeklinde ağaç yapısında klasörleme ve sürükle-bırak sıralama.
- [ ] **25. Özel Klavye Kısayolu Yöneticisi & Çoklu Dil (TR / EN):** Ayarlar üzerinden kısayolları özelleştirme ve Türkçe/İngilizce dil seçimi.
- [ ] **26. Sistem Temasını Takip Etme & Otomatik Güncelleme Kontrolü:** Windows açık/koyu moduna göre otomatik tema değiştirme ve imzalı sürüm güncelleme bildirimi.
