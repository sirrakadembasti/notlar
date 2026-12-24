# Notum — Yaz. Düzenle. Hatırla.

**Notum**, Windows için **.NET 9 WPF** ve yerel **SQLite (FTS5)** altyapısıyla geliştirilmiş cam efektli (glassmorphism) ve tam canlı temalı bir masaüstü not alma ve kişisel ajanda uygulamasıdır.

## Öne Çıkan Özellikler

- **Önizlemeli & Kartlı Görünüm:** Açılışta varsayılan olarak gelen **Önizlemeli Görünüm** (`Recycling` sanallaştırmalı sol not listesi + sağ editör) ve satır-gruplu **sanallaştırılmış** 1/2/3 sütunlu duyarlı **Kart Görünümü** arasında tek tıkla geçiş; görünüm başlığı, sıralama seçicisi, `Şablonlar`, `Seç` ve görünüm modlarını birleştiren kompakt tek satırlık dashboard üst çubuğu; otomatik kayıtta scroll konumunu koruyan yerinde liste fark güncellemesi; onar notluk **sayfalama** (liste ve kart görünümünün altında ortalı sayfa çubuğu); not kartında **sağ tık menüsü** (Sabitle / Notu Kopyala / Sil — çöp kutusuna); çoklu monitör çalışma alanı algılama, pencere boyutu/konumu ve `GridSplitter` genişliği kalıcılığı; klavye odak halkası (`FocusVisualStyle`), `AutomationProperties.Name` erişilebilirlik adları, TR/EN `ResourceDictionary` yerelleştirme temeli (`LocalizationService`) ve çok boyutlu Windows görev çubuğu/sistem tepsisi ikonu (`src/Notum.App/Assets/notum.ico`).
- **Akıllı Kayıt & Başlık Deneyimi:** Tıklama veya ilk tuş vuruşunda otomatik temizlenen **`Yeni Not Başlığı`** hayalet başlık alanı, değişikliklerden **10 saniye** sonra alt durum çubuğunda canlı geri sayımlı otomatik kayıt ve editörde anlık **Kaydet** (`Ctrl + S`) butonu.
- **Klasör, Şablon & Etiket Yönetimi:** Renkli klasörler (en fazla **10 klasör** ve **10 etiket**), not şablonları (4 yerleşik + özel şablon CRUD), tek tıkla not çoğaltma, sabitlenenler, favoriler, arşiv / çöp kutusu görünümleri (çöp kutusunda tam salt-okunur koruma, kalıcı silme/boşaltma işlemlerinde onay diyaloğu), **Tümünü Seç / Seçimi Kaldır** toggle destekli çoklu seçimle toplu taşıma/etiketleme/arşivleme/Markdown dışa aktarma/silme, sol menüdeki klasörlere sürükleyip bırakma ve tek tıkla etiket filtreleme.
- **Takvim, Masaüstü Bildirimleri & Sistem Tepsisi:** Yalnızca açıkken yenilenen, 42 günlük ızgarada önceki/sonraki ay taşma günlerinin de gerçek sayılarını gösteren aylık takvim ve `ObservableObject` gün hücreleri üzerinden not/hatırlatıcı inceleme, ileri tarihli notta otomatik hatırlatıcı, `NotifiedAt` takibi, sesli Windows balon bildirimi, GDI handle temizlikli ve kullanıcı tercihini koruyan (`INSERT OR IGNORE`) kapatınca sistem tepsisinde çalışmayı sürdürme (`MinimizeToTray`; küçültülen pencere görev çubuğunda kalır), `+15 dk / +1 sa` erteleme (Snooze) ve transaction korumalı, gecikmiş alarmları geleceğe ilerleten `Günlük / Haftalık / Aylık / Yıllık` tekrarlı alarmlar.
- **Editör, `[[WikiLinks]]`, Gizlilik Kasası & Dashboard Kilidi:** Yazarken biçimi gösteren metin editörü (geri al/yinele, kalın, italik, altı ve üstü çizili, yazı boyutu, yazı ve vurgu rengi, başlık, madde/numara/görev listesi, girinti, hizalama, alıntı, kod, bağlantı, metin içinde görsel, `tr-TR` yazım denetimi, Word'den biçimli yapıştırma; iki satırlık araç çubuğu), önizlemeli **Yazdır** penceresi (varsayılan dikey ve siyah beyaz; yön, renk, sayfa aralığı, kopya, PDF), 180 ms debounced metrik/bağlantı analizi (tek kaydırma çubuklu ekler/hatırlatıcılar şeridi, `tr-TR` Türkçe büyük/küçük harf duyarlı ve canlı sayaçlı Bul/Değiştir `Ctrl + F` / `Ctrl + H`, indeksli `NoteLinks` tablosuyla hızlı notlar arası `[[WikiLinks]]`, Geri Bağlantılar ve `[[` yazıldığında kilitli/silinmiş notları hariç tutarak Türkçe eşleşmeli öneri sunan imleç konumlu `[[WikiLink]]` otomatik tamamlama, dosya ve görselleri sağ tık, `Ctrl + V` veya sürükle-bırak ile ekleme (sınırı aşan görselin kopyası küçültülür, sorunlar tek mesajda bildirilir), asenkron akış kopyalamalı ve `FileMode.CreateNew` çarpışma korumalı ekler, not içi `attachment:` görselleri metnin içinde ve PDF'te görünür, Path Traversal korumalı ve fail-closed çalıştırılabilir/tehlikeli dosya uyarılı göreceli ekler — varsayılan **3 MB**), **AES-256-GCM + PBKDF2-SHA256 (600.000 iterasyon) + HKDF + AAD (`ENCv2:`, `ENCv1:` geriye uyumlu) + `ZeroMemory`** parolalı not şifreleme (**Gizlilik Kasası**; kilitleme sırasında eski düz metin FTS5 indeksinden, boş veritabanı sayfalarından ve WAL dosyasından temizlenir) + parola gücü göstergesi, kilitli notun eklerini aynı parolayla şifreleme (`AttachmentVault`; dosya adları hariç), **brute-force hız sınırlaması** ve isteğe bağlı **parola hatırlatma notu** (yeni parolalar en az **8 karakter**; mühürlü notlarda başlık, klasör, etiket, kontrol listesi, hatırlatıcı ve ekler gizlenir/salt-okunur korunur; kalıcı kilit kaldırmada onay ve yeniden parola doğrulaması istenir); ayrıca `DashboardLockCoordinator` ve `IdleLockMonitor` ile yönetilen, tüm not listesi ve editörü arayüz düzeyinde gizleyen uygulama genelinde **Dashboard Kilidi** (açılışta, tepsiden dönüşte, Windows oturumu kilitlendiğinde `Win + L` / `SessionSwitch` ve seçilebilir `1 / 5 / 15 / 30 dk` boşta kalma süresinde otomatik kilitleme, oturum kilidinde ve seçilen boşta kalma süresi dolduğunda, Dashboard Kilidi kapalı olsa bile aktif kasa oturumunu mühürleme, kilitliyken bildirim içeriklerini gizleme, isteğe bağlı parola hatırlatma notu; veritabanını diskte şifrelemediği için hassas notlarda ayrıca Gizlilik Kasası önerilir).
- **Anlık Arama (`Ctrl + K`):** Noktalama ve özel karakterlere karşı güvenli, `bm25` alaka sıralamalı SQLite FTS5 (kilitli not şifreli içerikleri hariç tutan `v6` tetikleyicili + operatörlü aramalarda da FTS5 CTE destekli) + özel Türkçe `TR_NOCASE` / `TR_CONTAINS` (`İ/i`, `I/ı`, `Ş/ş`) arama destekli komut paletinde tırnaklı `klasör:"..."`, çoklu `tag:` (AND mantığı), `folder:`/`notebook:`, `is:pinned/favorite/locked` arama operatörleri, eşleşme vurgulama ve `>` ön ekiyle Türkçe hızlı komut çalıştırma.
- **8 Yerleşik Canlı Tema & 8 Sekmeli Gelişmiş Ayarlar:** `DynamicResource`, tema uyumlu `CheckBox`/`RadioButton`/`Slider` + pasif durum stilleri ve açık temalar dahil rozetler için otomatik WCAG AA (>= 4.5:1) kontrast uyarlaması sunan **Gece Modu**, **Gündüz Modu**, **Sıcak Kağıt**, **Zümrüt Orman**, **Nord**, **Catppuccin Mocha**, **Kızıl Gece** ve **Saf Minimal** temaları; **Genel & Editör**, **Temalar** (yerleşik tema koruma/kopyalama, Hex doğrulama, özel tema CRUD), **Klasörler**, **Etiketler**, **Yedekle / Dışa Aktar** (+ **Veritabanı Bakım & Sağlık**: bütünlük denetimi, FTS5/bağlantı indeksi yenileme, `VACUUM` optimizasyonu), **Güvenlik** (Dashboard Kilidi yönetimi) ve **Kısayollar** sekmelerinden oluşan kapsamlı Yönetim Merkezi.
- **Yedekleme, `.md` İçe Aktarma, Senkronizasyon Hazırlığı, Güvenilirlik & Mimari:** Ayarlar > **Yedekle / Dışa Aktar** sekmesinden yönetilen Markdown (`\r`/`\n` ve tırnaklı etiket YAML kaçışlı), ek paket ve yazıcı gerektirmeyen, metni aranabilir PDF (listeler, tablolar, renkler, bağlantı adresleri ve gömülü `attachment:` görselleri), güvenlik anahtarlarını (`DashboardLock*`, `Secret_*`) sızdırmayan allowlist tabanlı, kilitli not meta verisini koruyan ve `50 MB` limitli akış okuma / ayar doğrulama kullanan JSON ile ek dosyalarını yeni `Note.Id` eşlemesiyle, özel şablonları ve kilitli notları eksiksiz taşıyan Zip Slip / Zip Bomb korumalı tam ZIP (güvenlik anahtarlarından arındırılmış `notum.db` + `backup.json` + `Attachments/`; oluşturma ve geri yükleme aynı sınırları kullanır) veya isteğe bağlı **AES-256-GCM şifreli `.notumbak` zarfı** (`BackupEncryptionService` — PBKDF2-SHA256 600.000 + HKDF + parçalı GCM, zamanlanmış yedek parolası Windows DPAPI `DpapiSecretStore` ile korunur, parola okunamazsa düz yedeğe düşmeden fail-closed durur) dışa/içe aktarma, veritabanı bozuksa durup mevcut yedekleri koruyan zamanlanmış bulut/yedek klasör yedeklemesi ve dosya bazlı hata izolasyonlu/`10 MB` limitli, çok satırlı YAML `tags:` destekli `.md` toplu içe aktarma. SQLite havuzlu/asenkron bağlantı (`Pooling=True`, `CreateConnectionAsync`), `busy_timeout`, atomik toplu `SqliteTransaction` işlemleri, UTC ISO-8601 tarih saklama, şema geçişi öncesi otomatik `notum.pre-v{N}-*.db` yedeği (son 2 kopya) ve açılışta `PRAGMA quick_check` veritabanı sağlık denetimi, transactional `user_version` şema geçişleri (`v8`: şifreli ekler; `v7`: `NoteLinks`, kilitli içerik hariç `NotesFts`, UUIDv7 `SyncId`, `RowVersion`, `LastModifiedUtc`, `SyncTombstones` ve `SyncOutbox`), ileriye dönük uyuyan senkronizasyon bileşenleri (`SyncOutboxRepository`, `SyncConflictResolver`, timeout + jitter retry + devre kesicili `ResilientSyncHttpClient`, Windows DPAPI `DpapiSecretStore`), kalıcı `InitialSeedCompleted` işaretlemesi, `IDialogService`/`WpfDialogService`, `BulkNoteOperationsService`, `DashboardLockCoordinator`, `IdleLockMonitor`, `DatabaseMaintenanceService`, Named Pipe destekli tek örnek (`Mutex`) koruması, tepsiye gizlenme/oturum kapanışı (`SessionEnding`) ve çöp kutusuna taşıma flush koruması, yarışsız `AutoSaveService`, global açılış/UI hata kurtarma, 5 MB/3 arşiv rotasyonlu `%LocalAppData%\Notum\crash.log` / `app.log` günlükleme ve arayüz tabanlı `AppCompositionRoot` mimarisi.

## Klavye Kısayolları

Aşağıdakiler varsayılan tuşlardır. **Ayarlar > Kısayollar** sekmesinden değiştirilebilir, kaldırılabilir veya varsayılana döndürülebilir; başka bir eylemde kullanılan bileşim uyarı verilerek engellenir. Ayarlar, Dashboard'ı Kilitle, Şablondan Yeni Not, Notu Çoğalt gibi varsayılan tuşu olmayan eylemlere de kısayol atanabilir. `Ctrl + V` ve `Esc` sabittir. Atamalar JSON ve ZIP yedekleriyle taşınır.

| Kısayol | İşlev |
| --- | --- |
| `Ctrl + N` | Yeni not oluştur |
| `Ctrl + K` | Hızlı arama & `>` komut paletini aç / kapat |
| `Ctrl + S` | Etkin notu hemen kaydet |
| `Ctrl + F` / `Ctrl + H` | Not içi bul / değiştir çubuğunu aç |
| `Ctrl + B` / `Ctrl + I` / `Ctrl + U` / `Ctrl + Shift + X` | Kalın / italik / altı çizili / üstü çizili |
| `Ctrl + L` / `E` / `R` / `J` | Sola / ortaya / sağa / iki yana hizala |
| `Tab` / `Shift + Tab` | Liste öğesinin girintisini artır / azalt |
| `Ctrl + P` | Notu yazdır |
| `Ctrl + Shift + K` / `Ctrl + Shift + L` | Kod / görev listesi |
| `Ctrl + V` | Panodaki ekran görüntüsünü görsel ek olarak yapıştır; metni biçimiyle yapıştır |
| `Ctrl + Shift + V` | Düz metin olarak yapıştır |
| `Ctrl + tıklama` | Metindeki bağlantıyı veya `[[Not]]` bağlantısını aç |
| `Ctrl + 1..6` | Sol menü görünümleri arasında hızlı geçiş |
| `Esc` | Arama paletini, bul çubuğunu, bildirimleri veya tam editörü kapat |

## Gereksinimler ve Kullanım

- **Kullanmak için:** Windows yeterlidir; kurulum dosyası .NET'i içinde taşır (aşağıdaki bölüme bakın).
- **Geliştirmek için:** Windows ve [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)

Ana proje dizininden (`Notum.csproj` konumundan) doğrudan aşağıdaki komutları çalıştırabilirsiniz:

```powershell
# Projeyi derle
dotnet build

# Uygulamayı çalıştır
dotnet run

# Birim ve WPF arayüz testlerini çalıştır
dotnet test
```

## Sürüm ve Kurulum Dosyası

- **Sürüm** yalnızca `Directory.Build.props` içinde yazılır; `Notum.exe`, Ayarlar penceresinin başlığı ve kurulum dosyası oradan okur. Yenilikler `SURUMLER.md` dosyasındadır.
- **Yeni sürüm numarası:** `powershell -ExecutionPolicy Bypass -File kurulum\surum-degistir.ps1 1.4.0` (numara şimdikinden büyük olmalı)
- **Kurulum dosyası:** `powershell -ExecutionPolicy Bypass -File kurulum\kurulum-olustur.ps1` → `dagitim\Notum-Kurulum-<sürüm>.exe` (.NET 9 SDK ve Inno Setup 6 gerekir).
- **Kurulum türü:** İlk kurulumda, sihirbazdan önce seçilir (Windows yönetici iznini yalnızca program başlarken verir); güncellemeler sormadan aynı türle devam eder. **Standart kurulum** `C:\Program Files\Notum` klasörüne, bilgisayardaki herkes için kurulur ve yönetici izni ister. **Yalnızca benim için** `%LocalAppData%\Programs\Notum` klasörüne kurulur ve izin istemez (kurum bilgisayarları, kısıtlı hesaplar). Notlar iki türde de kullanıcının kendi `%LocalAppData%\Notum` klasöründedir. Türü değiştirmek için Notum'u kaldırıp yeniden kurun; notlar silinmez. Kullanıcı klasöründeki kopya kaldırılmadan standart kurulum `/ALLUSERS` ile açılırsa kurulum eski kopyayı kaldırmayı önerir.
- **Sessiz kurulum:** `/VERYSILENT` ile birlikte `/ALLUSERS` (standart) ya da `/CURRENTUSER` (yalnızca kullanıcı) verin.
- Kurulum .NET'i içinde taşır. Yeni sürüm eskisinin üzerine kurulur; kaldırınca notlar silinmez. Yeni kurulum boş başlar; örnek veri içermez.
- **Windows ile başlatma:** Kurulumda işaretli gelir, sonradan **Ayarlar > Genel & Editör**'den değiştirilir. Başlangıç klasörüne kısayol konur, olmazsa `Run` kaydı denenir; standart kurulumda ikisi de tüm kullanıcılar içindir ve her kullanıcı Ayarlar'dan yalnızca kendisi için kapatabilir. Kurumun güvenlik yazılımı ikisini de engellerse kurulum bunu bildirir; **Başlangıca ekle** düğmesi bir kez daha dener, olmazsa kısayolu panoya kopyalayıp Başlangıç klasörünü açar; kullanıcı Ctrl+V ile yapıştırır (kurulumda ve Ayarlar'da). Kalıcı çözüm için bilgi işlem birimi Notum'u güvenilir uygulama olarak tanımlamalıdır.

## Sınırlar

| Ne | Sınır |
| --- | --- |
| Klasör / etiket | 10 / 10 |
| Özel şablon / özel tema | 20 / 20 |
| Not metni / not başlığı | 20.000 / 200 karakter |
| Etiket adı / diğer adlar | 32 / 60 karakter |
| Not başına etkin hatırlatıcı | 2 |
| Not başına dosya eki | 10 dosya, toplam 50 MB |
| Otomatik yedek | 10 dosya, toplam 1 GB (en yeni 3 yedek her durumda kalır) |
| Çöp kutusu | 30 gün sonra kalıcı silinir (Ayarlar'dan kapatılabilir) |

Sınırlar yalnızca yeni eklemeleri engeller; var olan veya yedekten geri yüklenen kayıtlar silinmez, kısaltılmaz.

## Güncelleme ve Yayımlama

- **Kullanıcı için:** Ayarlar > **Hakkında** sekmesi yeni sürümü denetler; **Güncelle** düğmesi veritabanını yedekler (`notum.pre-update-*.db`, son 2 kopya), kurulum dosyasını indirir, SHA-256 kodunu GitHub'ın bildirdiğiyle karşılaştırır ve kurar. Notum'un internete çıktığı tek yer budur; yalnızca sürüm bilgisi okunur. Güvenlik yazılımı engellerse indirme sayfası kullanılır.
- **Yeni sürüm yayımlamak için:** `kurulum\surum-degistir.ps1 1.7.0` çalıştırılır, yenilikler `SURUMLER.md` dosyasına yazılır ve commit push edilir. Ardından etiket gönderilir: `git tag v1.6.0`, `git push origin v1.6.0`. GitHub Actions (`release.yml`) testleri çalıştırır, kurulum dosyasını üretir ve [Releases](https://github.com/sirrakadembasti/notlar/releases) sayfasında yayımlar. Etiket uygulama sürümüyle aynı değilse yayın durur.

## Lisans

[MIT](LICENSE) © 2026 sirrakadembasti. Kullanılan bileşenlerin lisansları: [UCUNCU-TARAF-LISANSLARI.txt](UCUNCU-TARAF-LISANSLARI.txt).

## Proje Yapısı

- `Directory.Packages.props` & `.github/workflows/ci.yml` — Merkezi NuGet paket sürüm yönetimi (CPM) ve Windows runner'lı GitHub Actions CI (`Release -warnaserror` derleme + test) hattı.
- `Notum.csproj` — Ana dizinden `dotnet build`, `dotnet run` ve `dotnet test` komutlarını yönlendiren kök proje dosyası.
- `src/Notum.App/` — .NET 9 WPF masaüstü uygulaması (ViewModel, View, `ThemeService`, SQLite veri katmanı, senkronizasyon hazırlık modülleri ve servisler).
- `tests/Notum.Tests/` — 351 adet xUnit birim, güvenlik, kriptografi/kararlılık, şifreli yedek zarfı, oturum/boşta kilit, WikiLink otomatik tamamlama, şema geçişi yedeği & `quick_check`, Türkçe arama, mimari/performans, senkronizasyon/DPAPI/Circuit Breaker, 5.000 not stres/eşzamanlılık, erişilebilirlik, UX/regresyon, yedek bütünlüğü, kilitli not düz metin kalıntısı, ek şifreleme, büyük yedek geri yükleme, WCAG AA kontrast ve STA WPF arayüz doğrulama, biçimli editör, yazdırma ve PDF testi.

## Veri Saklama

Tüm notlar, klasörler, etiketler, hatırlatıcılar, temalar ve ayarlar yerel olarak `%LocalAppData%\Notum\notum.db` SQLite veritabanında saklanır. Not metni Markdown olarak tutulur; Markdown'da karşılığı olmayan renk, boyut, vurgu ve hizalama küçük `<span>` etiketleriyle yazılır. 1.4.0 ilk açılışta veritabanının bir kopyasını aynı klasöre alır (`notum.pre-editor-*.db`).

Ekler `%LocalAppData%\Notum\attachments` klasöründedir. Kilitli notun ekleri rastgele adlı `.notumek` dosyaları olarak, notun parolasıyla şifreli saklanır; parola unutulursa ekler de açılamaz. Başka programda açılan şifreli ekin geçici kopyası `acilan-ekler` klasörüne konur ve not kilitlenince silinir. Silinen şifresiz dosyalar, her silinen dosya gibi, özel kurtarma araçlarıyla bulunabilir.
