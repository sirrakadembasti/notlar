# Notum — Yaz. Düzenle. Hatırla.

**Notum**, Windows için **.NET 9 WPF** ve yerel **SQLite (FTS5)** altyapısıyla geliştirilmiş cam efektli (glassmorphism) ve tam canlı temalı bir masaüstü not alma ve kişisel ajanda uygulamasıdır.

## Öne Çıkan Özellikler

- **Önizlemeli & Kartlı Görünüm:** Açılışta varsayılan olarak gelen **Önizlemeli Görünüm** (`Recycling` sanallaştırmalı sol not listesi + sağ editör) ve 1/2/3 sütunlu duyarlı **Kart Görünümü** arasında tek tıkla geçiş; görünüm başlığı, sıralama seçicisi, `Şablonlar`, `Seç` ve görünüm modlarını birleştiren kompakt tek satırlık dashboard üst çubuğu; otomatik kayıtta scroll konumunu koruyan yerinde liste fark güncellemesi; çoklu monitör çalışma alanı algılama, pencere boyutu/konumu ve `GridSplitter` genişliği kalıcılığı; çok boyutlu Windows görev çubuğu ve sistem tepsisi uygulama ikonu (`src/Notum.App/Assets/notum.ico`).
- **Akıllı Kayıt & Başlık Deneyimi:** Tıklama veya ilk tuş vuruşunda otomatik temizlenen **`Yeni Not Başlığı`** hayalet başlık alanı, değişikliklerden **10 saniye** sonra alt durum çubuğunda canlı geri sayımlı otomatik kayıt ve editörde anlık **Kaydet** (`Ctrl + S`) butonu.
- **Klasör, Şablon & Etiket Yönetimi:** Renkli klasörler, not şablonları (4 yerleşik + özel şablon CRUD), tek tıkla not çoğaltma, sabitlenenler, favoriler, arşiv / çöp kutusu görünümleri (çöp kutusunda tam salt-okunur koruma, kalıcı silme/boşaltma işlemlerinde onay diyaloğu), **Tümünü Seç / Seçimi Kaldır** toggle destekli çoklu seçimle toplu taşıma/etiketleme/arşivleme/Markdown dışa aktarma/silme, sol menüdeki klasörlere sürükleyip bırakma ve tek tıkla etiket filtreleme.
- **Takvim, Masaüstü Bildirimleri & Sistem Tepsisi:** Yalnızca açıkken yenilenen aylık takvim ve `ObservableObject` gün hücreleri üzerinden not/hatırlatıcı inceleme, ileri tarihli notta otomatik hatırlatıcı, `NotifiedAt` takibi, sesli Windows balon bildirimi, varsayılan olarak etkin gelen sistem tepsisine küçültme (`MinimizeToTray`), `+15 dk / +1 sa` erteleme (Snooze) ve `Günlük / Haftalık / Aylık` tekrarlı alarmlar.
- **Editör, `[[WikiLinks]]`, Gizlilik Kasası & Dashboard Kilidi:** Tam genişlikte sade Markdown editörü (biçimlendirme araç çubuğu, not içi Bul/Değiştir `Ctrl + F` / `Ctrl + H`, notlar arası `[[WikiLinks]]` ve Geri Bağlantılar, dosya sürükle-bırak, senkron `COMException`/boyut korumalı `Ctrl + V` ekran görüntüsü yapıştırma, Path Traversal korumalı ve fail-closed çalıştırılabilir/tehlikeli dosya uyarılı göreceli ekler — varsayılan **3 MB**), **AES-256-GCM + PBKDF2-SHA256 (600.000 iterasyon) + HKDF + AAD (`ENCv2:`, `ENCv1:` geriye uyumlu) + `ZeroMemory`** parolalı not şifreleme (**Gizlilik Kasası**) + parola gücü göstergesi, **brute-force hız sınırlaması** ve isteğe bağlı **parola hatırlatma notu** (yeni parolalar en az **8 karakter**; mühürlü notlarda başlık, klasör, etiket, kontrol listesi, hatırlatıcı ve ekler gizlenir/salt-okunur korunur; kalıcı kilit kaldırmada onay ve yeniden parola doğrulaması istenir); ayrıca tüm not listesi ve editörü arayüz düzeyinde gizleyen uygulama genelinde **Dashboard Kilidi** (açılışta/tepsiden dönüşte otomatik kilitleme, aktif kasa oturumunu anında mühürleme, kilitliyken bildirim içeriklerini gizleme, isteğe bağlı parola hatırlatma notu; veritabanını diskte şifrelemediği için hassas notlarda ayrıca Gizlilik Kasası önerilir).
- **Anlık Arama (`Ctrl + K`):** Noktalama ve özel karakterlere karşı güvenli, `bm25` alaka sıralamalı SQLite FTS5 + `LIKE` fallback destekli komut paletinde `tag:`, `folder:`, `is:pinned/favorite/locked` arama operatörleri, eşleşme vurgulama ve `>` ön ekiyle hızlı komut çalıştırma.
- **8 Yerleşik Canlı Tema & 6 Sekmeli Gelişmiş Ayarlar:** `DynamicResource`, tema uyumlu `CheckBox`/`RadioButton`/`Slider` + pasif durum stilleri ve açık temalar dahil rozetler için otomatik WCAG AA (>= 4.5:1) kontrast uyarlaması sunan **Gece Modu**, **Gündüz Modu**, **Sıcak Kağıt**, **Zümrüt Orman**, **Nord**, **Catppuccin Mocha**, **Kızıl Gece** ve **Saf Minimal** temaları; **Genel & Editör**, **Temalar** (yerleşik tema koruma/kopyalama, Hex doğrulama, özel tema CRUD), **Klasörler**, **Etiketler**, **Yedekle / Dışa Aktar** ve **Güvenlik** (Dashboard Kilidi yönetimi) sekmelerinden oluşan kapsamlı Yönetim Merkezi.
- **Yedekleme, `.md` İçe Aktarma, Güvenilirlik & Mimari:** Ayarlar > **Yedekle / Dışa Aktar** sekmesinden yönetilen Markdown (YAML kaçışlı), Markdig AST tabanlı zengin PDF, kilitli not meta verisini koruyan ve `50 MB` limitli akış okuma kullanan JSON ile ek dosyalarını yeni `Note.Id` eşlemesiyle, özel şablonları ve kilitli notları eksiksiz taşıyan Zip Slip / Zip Bomb korumalı tam ZIP (`notum.db` + `backup.json` + `Attachments/`) dışa/içe aktarma, zamanlanmış bulut/yedek klasör yedeklemesi ve dosya bazlı hata izolasyonlu/`10 MB` limitli YAML frontmatter destekli `.md` toplu içe aktarma. SQLite `busy_timeout`, atomik toplu `SqliteTransaction` işlemleri, UTC ISO-8601 tarih saklama, transactional `user_version` şema geçişleri (`v5`), Named Pipe destekli tek örnek (`Mutex`) koruması, tepsiye gizlenme/oturum kapanışı (`SessionEnding`) flush koruması, yarışsız `AutoSaveService`, global açılış/UI hata kurtarma, 5 MB/3 arşiv rotasyonlu `%LocalAppData%\Notum\crash.log` / `app.log` günlükleme ve arayüz tabanlı `AppCompositionRoot` mimarisi.

## Klavye Kısayolları

| Kısayol | İşlev |
| --- | --- |
| `Ctrl + N` | Yeni not oluştur |
| `Ctrl + K` | Hızlı arama & `>` komut paletini aç / kapat |
| `Ctrl + S` | Etkin notu hemen kaydet |
| `Ctrl + F` / `Ctrl + H` | Not içi bul / değiştir çubuğunu aç |
| `Ctrl + B` / `Ctrl + I` | Kalın / İtalik Markdown biçimlendirme |
| `Ctrl + Shift + K` / `Ctrl + Shift + L` | Kod bloğu / Kontrol listesi ekle |
| `Ctrl + V` | Panodaki ekran görüntüsünü görsel ek olarak yapıştır |
| `Ctrl + 1..6` | Sol menü görünümleri arasında hızlı geçiş |
| `Esc` | Arama paletini, bul çubuğunu, bildirimleri veya tam editörü kapat |

## Gereksinimler ve Kullanım

- **Gereksinim:** Windows ve [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)

Ana proje dizininden (`Notum.csproj` konumundan) doğrudan aşağıdaki komutları çalıştırabilirsiniz:

```powershell
# Projeyi derle
dotnet build

# Uygulamayı çalıştır
dotnet run

# Birim ve WPF arayüz testlerini çalıştır
dotnet test
```

## Proje Yapısı

- `Notum.csproj` — Ana dizinden `dotnet build`, `dotnet run` ve `dotnet test` komutlarını yönlendiren kök proje dosyası.
- `src/Notum.App/` — .NET 9 WPF masaüstü uygulaması (ViewModel, View, `ThemeService`, SQLite veri katmanı ve servisler).
- `tests/Notum.Tests/` — 116 adet xUnit birim, güvenlik, kriptografi/kararlılık, yedek bütünlüğü, WCAG AA kontrast ve STA WPF arayüz doğrulama testi.

## Veri Saklama

Tüm notlar, klasörler, etiketler, hatırlatıcılar, temalar ve ayarlar yerel olarak `%LocalAppData%\Notum\notum.db` SQLite veritabanında saklanır.
