# Notum — Kapsamlı Teknik İnceleme, Güvenlik Denetimi ve Geliştirme Yol Haritası

> **Tarih:** 22 Aralık 2026 (son güncelleme 25 Aralık 2026, sürüm 1.8.0)  
> **Son Güncellenen Commit:** `3461867` (sürüm 1.2.0; ilk denetim `4c919cb` üzerinde yapıldı)  
> **Kapsam:** Git geçmişi, `README.md`, tüm kaynak kod (`src/Notum.App/`), test projesi (`tests/Notum.Tests/`), güvenlik açıkları, buglar, defansif programlama eksiklikleri, mimari/frontend/backend/API değerlendirmesi ve yeni özellik önerileri.  
> **Durum:** **Tüm 5 Faz (`SEC-01`–`SEC-09`, `BUG-01`–`BUG-14`, `DEF-01`–`DEF-08`, `ARC-01`–`ARC-07` — toplam 38/38 bulgu) ve Stabilite & Çekirdek Özellikler Fazı (`#2`, `#11`, `#13`, şema geçişi öncesi yedek, açılış `PRAGMA quick_check`) tamamlandı!** Güncel test sonucu: **211 / 211 test** başarıyla geçti (`0 Uyarı, 0 Hata`).

---

## 1. Uygulama Özeti ve Mimari Profil

- **Uygulama:** **Notum** — Windows için **.NET 9 WPF** ve yerel **SQLite (WAL + FTS5)** tabanlı cam efektli (glassmorphism) masaüstü not alma ve kişisel ajanda uygulaması.
- **Temel Bağımlılıklar (`src/Notum.App/Notum.App.csproj`):**
  - `CommunityToolkit.Mvvm` `8.4.0`
  - `Microsoft.Data.Sqlite` `9.0.3`
  - Windows Forms (`UseWindowsForms=true` — yalnızca `NotifyIcon` / sistem tepsisi) & Win32 P/Invoke (`user32.dll`)
- **Git Geçmişi (ilk denetime kadar 9 commit: `45106be` → `4c919cb`; sonraki sürümler `SURUMLER.md` dosyasında):**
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
  - `tests/Notum.Tests/` içinde **361 adet çalışan xUnit test metodu/vakası** mevcut (`Faz1SecurityAndBackupTests.cs` ile 13, `Faz2StabilityAndCryptoTests.cs` ile 7, `Faz3BugFixesAndUxTests.cs` ile 8, `Faz4ArchitectureAndPerformanceTests.cs` ile 4, `Faz5SyncAndResilienceTests.cs` ile 5, `ConcurrencyAndStressTests.cs` ile 3 `StabilityAndCoreFeaturesTests.cs` ile 5 ve `ResidueAndRestoreRegressionTests.cs` ile 7 yeni test vakası eklendi).
  - `Notum.App` ve `Notum.Tests` derlemesi `0 Uyarı, 0 Hata` (`-warnaserror`); `dotnet test --no-build --no-restore` sonucu: **361 / 361 başarılı (`0` başarısız, `0` atlanan)**.
- **Kısayol Yönetimi & Yerleşim:** Kısayollar tek kaynakta (`Services/KeyboardShortcuts.cs`, `ShortcutMap`) tanımlıdır; Ayarlar > Kısayollar sekmesinden değiştirilir ve `KeyboardShortcuts` ayarında yalnızca varsayılandan farklı olanlar JSON olarak saklanır. Editörün alt şeridi, metin alanına en az ~110 px kalacak biçimde sınırlanır ve tek kaydırma çubuğu kullanır; not kartlarının genişliği listenin görünen alanına bağlıdır (`ShortcutAndLayoutTests.cs`, 29 test).
- **Sayfalama, Kart Menüsü & Görev Çubuğu:** `NoteWorkspaceViewModel.Notes` etkin filtrenin tüm notlarını, `PagedNotes` ekrandaki 6 notluk sayfayı tutar; toplu seçim ve sayaçlar tüm notlar üzerinden çalışır. Filtre veya sıralama değişince ilk sayfaya dönülür, açılan notun sayfasına gidilir. Kart sağ tık menüsü sabitler, kopyalar ve çöp kutusuna taşır (çöp kutusundaki kartlarda açılmaz). Editördeki **Notlar** bağlantısı görünümü değiştirmez. Küçültülen pencere görev çubuğunda kalır; yalnızca kapatmak tepsiye gizler.
- **Klasör & Etiket Sınırı:** En fazla 10 klasör ve 10 etiket oluşturulabilir (`CollectionLimits`); denetim depo katmanında, ekleme sorgusunun içindedir. Mevcut kayıtlar silinmez. Yedekten geri yükleme sınırdan muaftır (veri kaybı olmasın diye); `.md` içe aktarma notları alır, sığmayan klasör ve etiketleri oluşturmadan sayısını bildirir (`CollectionLimitTests.cs`, 5 test).
- **Diğer Sınırlar & Otomatik Temizlik:** Tüm sınırlar `CollectionLimits` içindedir; hatırlatıcı, ek, şablon ve tema denetimi depo katmanında, metin uzunlukları arayüzde (`MaxLength`, yapıştırma denetimi) ve `.md` içe aktarmada yapılır. `RetentionService` açılışta ve 6 saatte bir 30 günü dolan çöp kutusu notlarını (`TrashAutoDeleteEnabled`) ve 90 günü dolan eşitleme kayıtlarını siler; veritabanı sağlıksızsa çalışmaz (`ContentLimitAndRetentionTests.cs`, 21 test).
- **Sürüm & Kurulum:** Sürüm tek kaynaktan (`Directory.Build.props`) gelir. `kurulum/` altında Inno Setup betiği ile sürüm ve kurulum betikleri vardır; kurulumdaki .NET sürümü `kurulum-olustur.ps1` içinde sabittir. Kurulum türü başta seçilir (`PrivilegesRequiredOverridesAllowed=dialog`); `UsePreviousPrivileges=yes` olduğu için tür yalnızca ilk kurulumda sorulur, güncelleme önceki türle devam eder (`/ALLUSERS` ve `/CURRENTUSER` bunu geçersiz kılar). Kullanıcı klasöründeki eski kopya, onay verilirse yenisi kurulduktan sonra kaldırılır. Inno Setup, çalışan kurulum dosyasının betikten yeniden başlatılmasını engeller. Kurulum imzasızdır ve .NET 9 ile üretilir (.NET 10 geçişi kullanıcı kararıyla ertelendi).
- **Güncelleme & Yayın (1.5.0):** `v*.*.*` etiketi `release.yml` iş akışını çalıştırır; test, kurulum ve GitHub yayını oradadır. `UpdateService` en son yayını okur, dosya adını, `github.com` adresini, boyutu ve GitHub'ın verdiği SHA-256 değerini denetler; doğrulanan dosya çalıştırılırken kilitli tutulur. Bu denetim bozuk ya da değiştirilmiş indirmeyi yakalar, GitHub hesabının ele geçirilmesine karşı korumaz (kurulum imzasızdır). Kurulum `/SILENT /GUNCELLEME=1` ile açılır; izinleri alınca `Local\Notum_Guncelleme_Hazir_v1` işaretini verir, Notum ancak o zaman kapanır. Onay reddedilirse Notum açık kalır; kurulum yarıda kesilirse eski sürüm yeniden açılır. Denetim için deponun herkese açık olması gerekir. Kaspersky Endpoint Security kurulu bir bilgisayarda imzasız programların ad çözmesi engellendi (hata `10108`; aynı kod Microsoft imzalı `dotnet.exe` içinde çalışır). Bu engel aşılmaz; kullanıcıya nedeni ve indirme sayfası söylenir, kalıcı çözüm kurum izni ya da kod imzasıdır. Durum `UpdateViewModel` içindedir; üst çubuk ve Ayarlar > Hakkında aynı nesneyi paylaşır (`UpdateTests.cs`).
- **Windows ile Başlatma:** `AutoStartService` ve `kurulum/Notum.iss` aynı adları kullanır: önce `{app}\Baslangic\Notum.lnk` Başlangıç klasörüne kopyalanır, olmazsa `Run` kaydı (standart kurulumda ortak klasör ve `HKLM`, diğerinde kullanıcının klasörü ve `HKCU`). Ortak kaydı kullanıcı silemez; Ayarlar'dan kapatınca `HKCU\Software\Notum\BaslangictaAcma` yazılır ve Notum oturum açılışında hemen kapanır. Kaspersky Endpoint Security kurulu bir kurum bilgisayarında ikisi de reddedildi; engel aşılmaz, kısayol panoya konur ve kullanıcı açılan klasöre kendisi yapıştırır (sihirbaz sayfası ve `PrepareManualAdd`). `--baslangic` ile açılan Notum görev çubuğunda bekler (`AutoStartServiceTests.cs`).
- **Biçimli Editör (1.4.0):** `Controls/NoteTextEditor.cs`, WPF `RichTextBox` üzerine kuruludur; not metninin her satırı bir paragraftır. Tür, girinti ve işaret paragrafa ekli özelliklerdedir (`NoteParagraphs.cs`); madde imleri, numaralar ve görev kutuları metne girmez, `NoteMarkerLayer` çizer. Kayıt biçimi Markdown olarak kaldı: `Services/NoteMarkdown.cs` satır satır okur ve yazar, Markdown'da olmayan renk, boyut, vurgu ve hizalama `<span style>` ile saklanır, yazılan `*` veya `#` gibi işaretler metin olarak korunur. Not açmak metni değiştirmez; yalnızca düzenleme yazar. Metin dışarıdan değişince (not değişimi, kilitleme) geri alma geçmişi silinir. Yalnızca web ve e-posta bağlantıları açılır.
- **Editör, WPF tuzakları:** WPF hızlı yazılan harfleri bekletir (`FlushTyping` önce onları yazdırır). Klavye dili belgeden farklıysa imleçte seçilen biçim kaybolur (`NoteLanguageSource` Türkçe bildirir). Ekli özellikler `AffectsRender` değilse değişiklik kaydedilmez.
- **Dosya ve görsel yapıştırma:** WPF, panoda yalnızca dosya varsa kendi yapıştırma komutunu çalıştırmaz; bu yüzden `PasteFromClipboard` önce `NoteEditorView.TryPaste` yöntemine sorar. Panoda metin varsa metin kazanır (Word metnin yanına resmini de koyar). `NoteImages` görseli açarak doğrular, yönünü düzeltir, sınırı aşanı JPEG olarak küçültür. Kilitli nota eklenen dosya diske yalnızca şifreli yazılır.
- **Ek şifreleme (1.7.0):** Metnin tuzu her kayıtta değiştiği için eklerin kendi rastgele anahtarı vardır; anahtar not parolasıyla sarılıp (PBKDF2-SHA256 600.000 + HKDF) her `.notumek` dosyasının başlığına yazılır, içerik 1 MB'lık AES-256-GCM parçalarıdır (`AttachmentVault`). Dosya kendi kendine yeter: yedek ve geri yükleme onu olduğu gibi kopyalar.
  - **Kesinti güvenliği:** `AttachmentService.RewriteAsync` yeni dosyaların hepsini yazar, geri okuyup doğrular; not ve ek kayıtları tek işlemde değişir, eskiler en son silinir. Artık dosyalar `AttachmentLeftovers` tablosunda izlenir (`AttachmentFileJournal`); listede olmayan ya da bir ekin kullandığı dosya silinmez. `SqliteConnectionFactory.AttachmentGate` bu işlerle yedek almayı sıraya koyar.
  - **Eski notlar:** 1.7.0'dan önce kilitlenen ya da eski yedekten gelen notun ekleri ilk kilit açılışında şifrelenir (`ProtectOlderAttachmentsAsync`).
  - **Dış program:** Çözülmüş kopya veritabanının yanındaki `acilan-ekler` klasöründe salt okunurdur; mühürlenince, not değişince, kapanışta ve açılışta silinir, silinemeyen 30 saniyede bir yeniden denenir.
  - **Sınırlar:** Dosya adları, sayısı ve boyutları şifrelenmez; silinen düz dosyalar diskten güvenli silinmez (SSD'de garanti edilemez); eski yedekler dönüştürülmez.
  - **Hız:** AES hızlandırması olmayan eski işlemcide (i3-2100) anahtar türetme yaklaşık 2,5 saniyedir; bu yüzden metnin ve eklerin anahtarı aynı anda türetilir. Testler: `AttachmentEncryptionTests.cs`.
- **Yazdırma & PDF:** `NotePrintDocument` yazıcı ve PDF için aynı A4 belgeyi kurar; `PdfWriter` sayfaları yazı tipi gömerek kendisi yazar. `PrintDialogWindow` önizlemede yazıcıya gidecek sayfaların kendisini gösterir (Windows'un kendi penceresi WPF'ten önizleme alamaz). Siyah beyaz baskıda renkler sürücüye bırakılmadan belgede griye çevrilir. Yazıcı nesneleri iş parçacığına bağlıdır ve ağ yazıcısı geç yanıt verebilir; bu yüzden `PrinterService` her işi ayrı STA iş parçacığında yapar, ayarları XML olarak taşır. Uygulama veya not kilitlenince önizleme kapanır. QuestPDF (kamu kurumlarında ücretli) ve Markdig kaldırıldı. Kilidi açılmamış not yazdırılamaz, toplu PDF'te yalnızca başlığı görünür.
- **Arama:** `NOTE_TEXT` SQLite işlevi biçim etiketlerini aramadan çıkarır.
- **İlk açılış (1.4.0):** `DatabaseInitializer.BackupBeforeRichEditorOnce` eski veritabanını bir kez `pre-editor` adıyla kopyalar ve kayıtlı pencere boyutunu siler; pencere 1080×650 açılır, sonra kullanıcının boyutunu hatırlar.
- **Örnek Veri:** Geliştirme dönemindeki örnek notlar, klasörler, etiketler, ekler, hatırlatıcılar ve yazma istatistikleri üründen çıkarıldı; yalnızca testlerde kullanılır (`tests/Notum.Tests/SampleData.cs`). Testler gerçek günlük klasörüne yazmaz (`TestLogFolder.cs`).
- **Katman Sınırları:**
  - **Frontend:** WPF XAML Views (`MainWindow`, `NoteEditorView`, `NoteListView`, `SidebarView`, `CalendarAgendaView`, `StatsHeaderView`, `NoteCard`, `AuroraBackground`, 8 dialog), Styles (`Colors.xaml`, `Controls.xaml`, `Icons.xaml`, `Typography.xaml`), `ValueConverters.cs` ve MVVM ViewModels (`MainViewModel`, `NoteEditorViewModel`, `NoteWorkspaceViewModel`, `SettingsViewModel`, `CommandPaletteViewModel`, `CalendarAgendaViewModel`, `SidebarViewModel`, `StatsHeaderViewModel`).
  - **Backend (Yerel Uygulama & Veri Katmanı):** `AppCompositionRoot`, `SqliteConnectionFactory`, `DatabaseInitializer` (şema `v8`, WAL, FTS5, şema geçişi öncesi otomatik yedek + açılış `PRAGMA quick_check`), 8 Repository (`Note`, `Notebook`, `Tag`, `Reminder`, `Attachment`, `Settings`, `Theme`, `Template`), çekirdek servisler (`AutoSaveService`, `NoteEncryptionService`, `BackupEncryptionService`, `BackupService`, `ExportService`, `AttachmentService`, `AttachmentVault`, `MarkdownImportService`, `ThemeService`, `TrayNotificationService`, `ReminderNotificationService`, `WikiLinkService`, `MarkdownMetricsService`, `DashboardLockCoordinator`, `IdleLockMonitor`, `BulkNoteOperationsService`, `DatabaseMaintenanceService`, `WpfDialogService`, `AppLogger`) ve `Services/Sync/` (`DpapiSecretStore` şifreli yedeklerde etkin; `SyncOutboxRepository`, `SyncConflictResolver`, `ResilientSyncHttpClient` Plan A uyuyan altyapı).
  - **API & Dış Entegrasyonlar:** Uygulama **yereldir ve çevrimdışı çalışır**; tek ağ erişimi, GitHub Releases üzerinden sürüm denetimi ve kurulum dosyası indirmedir (`UpdateService`). Mevcut dış sınır entegrasyonları işletim sistemi bileşenleridir: Win32 `user32.dll` (`FindWindow`, `ShowWindow`, `SetForegroundWindow`, `MonitorFromWindow`, `GetMonitorInfo`), Windows Shell (`Process.Start` + `UseShellExecute = true`), Clipboard API, Dosya Sistemi, WinForms `NotifyIcon`, Windows yazdırma hizmeti (`System.Printing`, `winspool.drv`) ve SQLite Backup API. Gelecekteki uzak API / bulut senkronizasyonu hazırlığı `ARC-06` altında ayrı değerlendirilmiştir.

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

- [x] **`SEC-08` [Orta] JSON Yedeklemede Hassas Ayar Sızıntısı ve Ayar Yolu Enjeksiyonu**
  - **Konum:** `src/Notum.App/Services/ExportService.cs` (`L41-53`, `L160`, `L281-286`).
  - **Çözüm:** `ExportJsonInternalAsync` yalnızca `ExportableSettingKeys` allowlist'ini dışa aktarıyor (`DashboardLock*` ve dahili anahtarlar hariç). `ImportJsonBackupAsync` `AutoBackupFolder` yolunu dış JSON'dan kabul etmiyor ve sayısal/boolean/enum ayarlarını `TrySanitizeRestorableSetting` ile doğrulayıp sınırlıyor.

- [x] **`SEC-09` [Orta] `explorer.exe` Çağrısında Tırnaksız Yol Geçişi**
  - **Konum:** `src/Notum.App/Views/Dialogs/SettingsDialog.xaml.cs` (`L63`).
  - **Çözüm:** `UseShellExecute = false` + `psi.ArgumentList.Add(dir)` ve `try/catch` + `AppLogger.LogError` + kullanıcı dostu hata bildirimi ile güvenli hale getirildi.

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

- [x] **`BUG-07` [Yüksek] `NoteCard` Sürükle-Bırak Sonrası İlk Tıklama Yutuluyor & Klavye Çoklu Seçim Hatası**
  - **Konum:** `src/Notum.App/Controls/NoteCard.xaml.cs` (`L107-119`, `L140-147`).
  - **Çözüm:** `DragDrop.DoDragDrop` çağrısı `try { ... } finally { _isDragging = false; }` içine alındı; `UserControl_OnKeyDown` (`Enter`/`Space`) çoklu seçim modunda `ToggleBulkSelectCommand` çalıştırıyor.

- [x] **`BUG-08` [Yüksek] `CommandPalette` Tırnaklı Arama Operatörü Ayrıştırma Hatası**
  - **Konum:** `src/Notum.App/ViewModels/CommandPaletteViewModel.cs` (`L173-206`), `src/Notum.App/Data/NoteRepository.cs`.
  - **Çözüm:** `key:"tırnaklı değer"` regex'i, çoklu `tag:` AND filtrelemesi (`SearchAdvancedAsync` opsiyonel `tagFilters`), Türkçe `tr-TR` hızlı komut filtresi ve `InitializeAsync` debounce bastırma eklendi.

- [x] **`BUG-09` [Orta] `NoteWorkspaceViewModel.AreNoteListFieldsEqual` Eksik Alanlar**
  - **Konum:** `src/Notum.App/ViewModels/NoteWorkspaceViewModel.cs` (`L201-235`).
  - **Çözüm:** `IsLocked`, `NextReminderAt` ve `LockHint` karşılaştırmaları eklendi.

- [x] **`BUG-10` [Orta] Tekrarlı Hatırlatıcı Çoğaltma ve Gecikmiş Alarm Hesabı**
  - **Konum:** `src/Notum.App/Data/ReminderRepository.cs` (`L173-222`, `L241-247`).
  - **Çözüm:** `ToggleCompleteAsync` tek `SqliteTransaction` içine alındı; gecikmiş alarmlar `ComputeNextFutureOccurrence` ile geleceğe sarılıyor ve `SELECT 1 ... LIMIT 1` ile mükerrer kayıt engelleniyor.

- [x] **`BUG-11` [Orta] Tüm Notlar ve Klasörler Silinince Demo Verilerinin Geri Gelmesi & Sahte Ek Boyutları**
  - **Konum:** `src/Notum.App/Data/DatabaseInitializer.cs` (`SeedIfEmpty`, `InsertAttachment`).
  - **Çözüm:** Kalıcı `InitialSeedCompleted = '1'` bayrağı eklendi (mevcut ve yeni DB'lerde bir kez işaretlenir); seed ek dosyaları `new FileInfo(path).Length` gerçek boyutuyla kaydediliyor.

- [x] **`BUG-12` [Orta] `MigrateToV4DefaultsAndSecurity` Kullanıcı Tercihini Eziyor**
  - **Konum:** `src/Notum.App/Data/DatabaseInitializer.cs` (`MigrateToV4DefaultsAndSecurity`).
  - **Çözüm:** `MinimizeToTray` için `INSERT OR IGNORE` kullanıldı; mevcut `"false"` tercihi korunurken eksik kayıtlarda `"true"` atanıyor.

- [x] **`BUG-13` [Orta] Türkçe Büyük/Küçük Harf Tutarsızlığı (Bul/Değiştir ve SQLite Arama)**
  - **Konum:** `src/Notum.App/Views/NoteEditorView.xaml.cs`, `src/Notum.App/Data/SqliteConnectionFactory.cs`, `src/Notum.App/Data/NoteRepository.cs`.
  - **Çözüm:** SQLite bağlantılarına `TR_NOCASE` collation ve `TR_CONTAINS` fonksiyonu kaydedilerek `SearchAsync`/`SearchAdvancedAsync` Türkçe kültür uyumlu hale getirildi; editörde Bul/Değiştir/Say `tr-TR` `CompareInfo` tabanlı ortak yardımcılara ve `TextChanged` eşleşme güncellemesine taşındı.

- [x] **`BUG-14` [Orta] Diğer İşlevsel Hatalar (Toplu Liste)**
  - **Çözüm:** Kilitli not `DuplicateAsync` etiket kopyalama; `MoveToTrashAsync` öncesi `FlushAsync`; Ayarlar içe aktarımlarından sonra tema/klasör/etiket listesi yenileme; Markdown YAML `\r`/`\n` ve tırnaklı etiket kaçışı; çok satırlı YAML `tags:` listesi ve hex/sayı/URL fragment filtreleyen `InlineTagRegex`; PDF çıktısında `---`, `~~üstü çizili~~`, iç içe liste girintisi, link URL ve `attachment:` görsel gömme; takvim 42 günlük ızgarada `GetCalendarDateRangeCountsAsync` ile taşma gün sayıları; `MainWindow.CalculateNormalMaxWidth` sabit `1280px` tavanının çalışma alanının `%90`'ına çıkarılması.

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

- [x] **`DEF-06` [Orta] Yarış Koşulları ve Veri Koruma Muhafızları**
  - **Konum:** `CalendarAgendaViewModel.cs`, `ReminderNotificationService.cs`, `NoteEditorViewModel.cs`, `NoteRepository.cs`, `AttachmentService.cs`.
  - **Çözüm:** `CalendarAgendaViewModel` sürüm/güncel-görev bekleme koruması, `ReminderNotificationService` `SemaphoreSlim(1,1)` non-overlapping kilidi, `NoteEditorViewModel` aynı açık kasa notu oturum koruma + `_loadVersion`/`noteId` muhafızları, `NoteRepository.UpdateContentAsync` `AND IsLocked = 0` koruması ve `AttachmentService` asenkron akış kopyalama + `FileMode.CreateNew` retry döngüsü eklendi.

- [x] **`DEF-07` [Orta] Onay, Yol Doğrulama ve Kullanıcı Dostu Hata Katmanı**
  - **Konum:** `TemplatePickerDialog.xaml.cs`, `MainWindow.xaml.cs`, `SettingsViewModel.cs`, `AppLogger.cs`.
  - **Çözüm:** Özel şablon silmeye `ConfirmDialog`, `MainWindow.TitleBar` `DragMove` için `InvalidOperationException` koruması, `SettingsViewModel.ValidateBackupFolder` yazılabilirlik/DB-ek çakışma doğrulaması ve `AppLogger.FormatUserFriendlyError` merkezi güvenli hata çeviricisi eklendi.

- [x] **`DEF-08` [Orta] Kaynak Sızıntıları ve Olay Abonelik Temizliği**
  - **Konum:** `TrayNotificationService.cs`, `MainWindow.xaml.cs`, `NoteListView.xaml.cs`, `ValueConverters.cs`.
  - **Çözüm:** `TrayNotificationService` içinde `DestroyIcon` + `ContextMenuStrip`/`Icon` dispose; `MainWindow` `Closed` olayında event ve `HwndSource.RemoveHook` temizliği; `NoteListView` simetrik `Loaded`/`Unloaded` yaşam döngüsü ve `HexToTintedBrushConverter` fallback fırça `Freeze()` eklendi.

---

## 6. Yapısal, Mimari, Frontend, Backend ve API/Entegrasyon Değerlendirmesi (`ARC-01` – `ARC-07`)

- [x] **`ARC-01` [Yüksek] God ViewModel Ayrıştırması ve Diyalog Soyutlaması**
  - **Konum:** `IDialogService.cs`, `WpfDialogService.cs`, `BulkNoteOperationsService.cs`, `DashboardLockCoordinator.cs`, `SettingsViewModel.Maintenance.cs`, `MainViewModel.cs`, `MainWindow.xaml.cs`.
  - **Çözüm:** `IDialogService`/`IFileDialogService` soyutlaması ve `WpfDialogService` implementasyonu eklendi; toplu işlemler `BulkNoteOperationsService`, dashboard kilidi/throttle yönetimi `DashboardLockCoordinator` servisine devredildi; veritabanı bakım komutları `SettingsViewModel.Maintenance.cs` partial dosyasına ayrıldı.

- [x] **`ARC-02` [Yüksek] Performans ve Ölçeklenebilirlik İyileştirmeleri**
  - **Konum:** `DatabaseInitializer.cs`, `NoteRepository.cs`, `WikiLinkService.cs`, `NoteEditorViewModel.cs`, `NoteListView.xaml(.cs)`, `NoteEditorView.xaml`, `SqliteConnectionFactory.cs`.
  - **Çözüm:** İndeksli `NoteLinks` tablosu ile `GetBacklinksAsync` ve `FindByTitleAsync` eklendi (`GetAllForExportAsync` taraması kaldırıldı); `NoteEditorViewModel.OnContentChanged` analizine 180 ms debounce + `FlushContentAnalysisNow` + `IDisposable` eklendi; Kart Görünümü satır-gruplu sanallaştırılmış `ListBox` (`CardGridListBox` + `CardRows`) yapısına taşındı; Ekler ve Hatırlatıcılar listelerine `MaxHeight="96"` + `ScrollViewer` eklendi; `SqliteConnectionFactory` bağlantı havuzlama (`Pooling=True`) ve `CreateConnectionAsync` desteği kazandı.

- [x] **`ARC-03` [Orta] Ölü Kod, Yarım Kalmış Akış ve Dokümantasyon Tutarsızlıkları**
  - **Konum:** `ExportDialog.xaml(.cs)` (silindi), `MainViewModel.cs`, `SidebarViewModel.cs`, `NoteEditorViewModel.cs`, `NoteRepository.cs`, `README.md`.
  - **Çözüm:** Kullanılmayan `ExportDialog.xaml(.cs)`, `MainViewModel.ShowExportDialog`, `SidebarViewModel.ExportRequested`/`RequestExportCommand` ve `NoteEditorViewModel.ResolveAttachmentPath` temizlendi; `UpsertTodayActivityAsync` no-op yazmalarını atlayacak şekilde sadeleştirildi; `README.md` gerçek özellik durumuyla senkronize edildi.

- [x] **`ARC-04` [Orta] Frontend (WPF) Erişilebilirlik, Klavye Navigasyonu ve Yerelleştirme**
  - **Konum:** `Styles/Controls.xaml`, `MainWindow.xaml`, `NoteEditorView.xaml`, `NoteListView.xaml`, `SettingsDialog.xaml`, `Languages/L.cs`, `Languages/en.json`.
  - **Çözüm:** `NotumFocusVisualStyle` odak halkası eklendi ve ana buton stillerine bağlandı; ana pencere, editör, ek/hatırlatıcı ve bakım butonlarına `AutomationProperties.Name` atandı; arayüz dili altyapısı 1.8.0 ile `Languages/L.cs` ve `Languages/<kod>.json` düzenine taşındı (eski `LocalizationService` ve `Strings.*.xaml` kaldırıldı); yeni dil için `docs/CEVIRI.md`.

- [x] **`ARC-05` [Orta] Backend (SQLite / FTS5) İyileştirmeleri**
  - **Konum:** `DatabaseInitializer.cs` (şema `v6`), `NoteRepository.cs`, `DatabaseMaintenanceService.cs`, `SettingsViewModel.Maintenance.cs`, `SettingsDialog.xaml`.
  - **Çözüm:** `SearchAdvancedAsync` operatörlü aramalara FTS5 CTE + `bm25` sıralaması eklendi; `NotesFts` standart FTS5 + `CASE WHEN new.IsLocked = 0 THEN new.Content ELSE '' END` tetikleyicileriyle kilitli not şifreli metninden arındırıldı; Ayarlar > Yedekle / Dışa Aktar altına `Bütünlük Denetimi`, `Arama İndeksini Yenile (FTS5)` ve `Veritabanını Sıkıştır (VACUUM)` araçları eklendi; `NoteRepository` içinde `ITagRepository` constructor DI ile enjekte edildi.

- [x] **`ARC-06` [Orta] Uzak API ve Bulut Senkronizasyon Hazırlığı (İleriye Dönük Mimari)**
  - **Konum:** `DatabaseInitializer.cs` (şema `v7`), `Note.cs`, `NoteRepository.cs`, `Services/Sync/SyncContracts.cs`, `SyncOutboxRepository.cs`, `SyncConflictResolver.cs`, `ResilientSyncHttpClient.cs`, `DpapiSecretStore.cs`.
  - **Çözüm:** Şema `v7` ile `Notes`, `Notebooks`, `Tags` ve `Reminders` tablolarına `SyncId` (UUIDv7), `RowVersion` ve UTC `LastModifiedUtc` sütunları + `SyncTombstones` ve `SyncOutbox` tabloları eklendi (`PermanentDeleteAsync`/`EmptyTrashAsync` otomatik tombstone ve `Delete` outbox kaydı üretiyor). `SyncConflictResolver` (`LastWriteWins` & `CreateConflictCopy`), timeout + üstel geri çekilme/jitter retry + thread-safe Circuit Breaker içeren `ResilientSyncHttpClient` ve Windows yerel `crypt32.dll` DPAPI tabanlı `DpapiSecretStore` oluşturuldu.

- [x] **`ARC-07` [Düşük] Test Kapsamı ve CI/CD Eksiklikleri**
  - **Konum:** `Directory.Packages.props`, `.github/workflows/ci.yml`, `tests/Notum.Tests/Faz5SyncAndResilienceTests.cs`, `tests/Notum.Tests/ConcurrencyAndStressTests.cs`.
  - **Çözüm:** Merkezi paket yönetimi (`Directory.Packages.props`) ve `windows-latest` runner'lı GitHub Actions CI hattı (`restore` + `Release -warnaserror build` + `test`) kuruldu. Önceki fazlarda eklenen güvenlik/yedek/Türkçe arama/kriptografi testlerine ek olarak senkronizasyon, DPAPI, Circuit Breaker, `AutoSaveService` yüksek eşzamanlılık, SQLite WAL paralel okuma/yazma ve **5.000 notluk stres testi** eklendi.

---

## 7. Aşamalı Uygulama Yol Haritası

| Faz | Kapsam | Öncelik | İlgili Maddeler | Durum |
| :--- | :--- | :--- | :--- | :---: |
| **Faz 1** | Güvenlik & Veri Bütünlüğü (Acil) | Kritik | `SEC-01`, `SEC-02`, `SEC-03`, `SEC-04`, `SEC-06`, `BUG-01`, `BUG-02` | `[x]` Tamamlandı |
| **Faz 2** | Kararlılık, Eşzamanlılık & Defansif Programlama | Yüksek | `DEF-01` – `DEF-05`, `BUG-03` – `BUG-06`, `SEC-05`, `SEC-07` | `[x]` Tamamlandı |
| **Faz 3** | İşlevsel Hatalar, Türkçe Arama & UX Cilası | Orta/Yüksek | `BUG-07` – `BUG-14`, `DEF-06` – `DEF-08`, `SEC-08`, `SEC-09` | `[x]` Tamamlandı |
| **Faz 4** | Mimari Yeniden Yapılandırma, Performans & Ölü Kod | Orta | `ARC-01` – `ARC-05` | `[x]` Tamamlandı |
| **Faz 5** | Güvenlik/Stres Testleri, CI/CD & API Hazırlığı | Planlı | `ARC-06`, `ARC-07` | `[x]` Tamamlandı |
| **Stabilite & Çekirdek** | Şifreli Yedek (`.notumbak`), Oturum/Boşta Kilit, WikiLink Autocomplete, Geçiş Öncesi Yedek & Açılış `quick_check` | Yüksek | `#13`, `#11`, `#2`, Stabilite | `[x]` Tamamlandı |

> **Senkronizasyon Altyapısı Notu (Plan A):** `SyncOutbox`, `SyncTombstones`, `SyncOutboxRepository`, `SyncConflictResolver` ve `ResilientSyncHttpClient` ileriye dönük **uyuyan altyapı** olarak korunur; `DpapiSecretStore` ise artık şifreli zamanlanmış yedek parolasını saklamak için üretim akışında etkin kullanılmaktadır.

---

## 8. Yeni Özellik Değerlendirmesi ve Kapsam Kararı

Notum'un *"hızlı, sade, yerel-öncelikli Windows masaüstü not ve kişisel ajanda"* kimliğini koruyarak gereksiz özellik şişkinliğinden kaçınmak amacıyla Bölüm 8 maddeleri eleştirel olarak gözden geçirilmiş ve aşağıdaki karar alınmıştır:

### Tamamlanan Çekirdek & Stabilite Maddeleri
- [x] **2. `[[WikiLink]]` Otomatik Tamamlama (Autocomplete):** Editörde `[[` yazıldığında kilitli ve silinmiş notları hariç tutarak Türkçe (`TR_CONTAINS`) eşleşmeli öneri sunan imleç konumlu açılır liste (`WikiLinkService`, `NoteRepository.SuggestTitlesForWikiLinkAsync`, `NoteEditorViewModel`, `NoteEditorView`).
- [x] **11. Oturum Kilidi & Boşta Kalınca Otomatik Kilitleme:** Windows oturum kilidinde (`Win + L` / `SessionSwitch`) açık Gizlilik Kasası oturumu her durumda mühürlenir, Dashboard Kilidi etkinse arayüz kilitlenir; `1 / 5 / 15 / 30 dk` boşta kalma eşiği (`IdleLockMonitor` + `DashboardLockCoordinator`).
- [x] **13. Şifreli Tam Yedek Zarfı (`.notumbak`):** Tam ve zamanlanmış yedeklerin PBKDF2-SHA256 (600.000) + HKDF + parçalı AES-256-GCM zarfıyla şifrelenmesi (`BackupEncryptionService`), zamanlanmış yedek parolasının `DpapiSecretStore` ile korunması ve parola okunamazsa fail-closed koruma.
- [x] **Stabilite 1 — Şema Geçişi Öncesi Otomatik Yedek:** `DatabaseInitializer` mevcut veritabanında `user_version` yükseltmesi yapmadan önce SQLite Backup API ile `notum.pre-v{N}-*.db` kopyası alır ve son 2 kopyayı saklar.
- [x] **Stabilite 2 — Açılışta `PRAGMA quick_check`:** `AppCompositionRoot` açılışta hızlı bütünlük denetimi çalıştırır; sorun tespit edilirse kullanıcıya yedekten geri yükleme yönlendirmesiyle uyarı gösterilir.

### Bağımsız İnceleme Sonrası Düzeltmeler (22 Aralık 2026)
- [x] **Kilitli not kalıntısı:** Kilitlenen notun eski düz metni FTS5 segmentlerinde, boş sayfalarda ve WAL'da kalıyordu. `LockNoteAsync` artık FTS5 `optimize` + `VACUUM` + WAL kısaltma çalıştırır; eski sürümlerde kilitlenen notlar için temizlik açılışta bir kez yapılır. Bu sürümden önce alınmış yedekler temizlenmez.
- [x] **Geri yüklenemeyen yedek:** 250 MB üstü yedekler oluşturulabiliyor ama geri yüklenemiyordu. Oluşturma ve geri yükleme ortak sınırları kullanır (sıkıştırılmamış toplam en fazla 5 GB); Zip Bomb oran denetimi korunur, boş disk alanı denetlenir.
- [x] **Yedekteki sırlar:** ZIP içindeki `notum.db` kopyasından `DashboardLock*` ve `Secret_*` anahtarları silinir.
- [x] **Bozuk veritabanında yedek rotasyonu:** Zamanlanmış yedek önce `quick_check` çalıştırır; bozulma varsa durur ve eski yedekleri silmez.
- [x] **Boşta kalma kilidi:** Dashboard Kilidi kapalıyken de seçilen sürede açık kasa oturumu mühürlenir.
- [x] **VACUUM ölçümü:** Kazanç, WAL checkpoint sonrasında ölçülür.
- [ ] **Açık:** .NET 9 desteği 10 Kasım 2026'da bitti; .NET 10 LTS geçişi ve SQLite `3.50.2+` (`CVE-2025-6965`) güncellemesi yapılmalı.

### Bilinçli Olarak Kapsam Dışı Bırakılanlar (Sadelik & Bakım İlkesi)
Aşağıdaki maddeler mevcut mimariye orantısız bakım yükü, yeni paket/TFM bağımlılığı veya ürün kimliğinden sapma getireceği için bilinçli olarak yapılmamasına karar verilmiştir:
- `1.` Canlı Markdown Önizleme (1.4.0'daki biçimli editörle gereksiz kaldı), `3.` Not Sürüm Geçmişi (sonraya bırakıldı; editörde tablo da öyle), `4.` Görsel Bilgi Grafiği, `5.` Slash Komut Menüsü, `6.` Kod Bloğu Sözdizimi Vurgulama, `7.` Ek Dosya Önizleme & Sesli Not, `8.` Özel Şablon Yönetimi Sekmesi, `9.` SQLCipher At-Rest Şifreleme, `10.` Windows Hello, `12.` Pano Otomatik Temizleme, `14.` Birleşik Görev Merkezi, `15.` Yazma İstatistikleri Isı Haritası, `16.` Odak Modu & Pomodoro, `17.` Windows Toast Bildirimleri, `18.` Çöp Kutusu Otomatik Temizleme, `19.` E2EE Uzak Senkronizasyon (uyuyan altyapı korunur), `20.` CLI / `notum://` URI & Global Hızlı Yakalama, `21.` Evernote/Notion/DOCX Format Genişletmesi, `22.` Yerel LLM (Ollama), `23.` Çoklu Editör Sekmeleri, `24.` İç İçe Klasör Hiyerarşisi, `25.` Kısayol Yöneticisi & Çoklu Dil (TR/EN — `tr-TR` sabit), `26.` Sistem Temasını Takip (otomatik güncelleme denetimi 1.5.0 ile kullanıcı isteğiyle eklendi).
