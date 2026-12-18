# Notum — Yaz. Düzenle. Hatırla.

**Notum**, Windows için **.NET 9 WPF** ve yerel **SQLite (FTS5)** altyapısıyla geliştirilmiş cam efektli (glassmorphism) ve tam canlı temalı bir masaüstü not alma ve kişisel ajanda uygulamasıdır.

## Öne Çıkan Özellikler

- **Önizlemeli & Kartlı Görünüm:** Açılışta varsayılan olarak gelen **Önizlemeli Görünüm** (`Recycling` sanallaştırmalı sol not listesi + sağ editör) ve 1/2/3 sütunlu duyarlı **Kart Görünümü** arasında tek tıkla geçiş; otomatik kayıtta scroll konumunu koruyan yerinde liste fark güncellemesi; çoklu monitör çalışma alanı algılama, pencere boyutu/konumu ve `GridSplitter` genişliği kalıcılığı ile dar pencere boyutlarında tek satır kalan kırılmaz editör üst çubuğu.
- **Akıllı Kayıt & Başlık Deneyimi:** Tıklama veya ilk tuş vuruşunda otomatik temizlenen **`Yeni Not Başlığı`** hayalet başlık alanı, değişikliklerden **10 saniye** sonra alt durum çubuğunda canlı geri sayımlı otomatik kayıt ve editörde anlık **Kaydet** (`Ctrl + S`) butonu.
- **Klasör, Şablon & Etiket Yönetimi:** Renkli klasörler, not şablonları (4 yerleşik + özel şablon CRUD), tek tıkla not çoğaltma, sabitlenenler, favoriler, arşiv / çöp kutusu görünümleri (çöp kutusunda tam salt-okunur koruma, kalıcı silme/boşaltma işlemlerinde onay diyaloğu), çoklu seçimle toplu taşıma/etiketleme/arşivleme/Markdown dışa aktarma/silme, sol menüdeki klasörlere sürükleyip bırakma ve tek tıkla etiket filtreleme.
- **Takvim, Masaüstü Bildirimleri & Sistem Tepsisi:** Yalnızca açıkken yenilenen aylık takvim ve `ObservableObject` gün hücreleri üzerinden not/hatırlatıcı inceleme, ileri tarihli notta otomatik hatırlatıcı, `NotifiedAt` takibi, sesli Windows balon bildirimi, sistem tepsisine küçültme (`MinimizeToTray`), `+15 dk / +1 sa` erteleme (Snooze) ve `Günlük / Haftalık / Aylık` tekrarlı alarmlar.
- **Markdown Önizleme, `[[WikiLinks]]` & Gizlilik Kasası:** `Markdig` tabanlı **Yaz / Böl / Oku** modları (tablolar, alıntılar, kod renklendirme, kontrol listeleri, tıklanabilir bağlantılar, `attachment:` görselleri, notlar arası `[[WikiLinks]]` ve Geri Bağlantılar), not içi Bul/Değiştir (`Ctrl + F` / `Ctrl + H`), dosya sürükle-bırak, `Ctrl + V` ekran görüntüsü yapıştırma, çalıştırılabilir dosya uyarılı göreceli ekler (varsayılan **3 MB**, Ayarlar'dan değiştirilebilir) ve **AES-256-GCM + PBKDF2-SHA256** parolalı not şifreleme (Gizlilik Kasası).
- **Anlık Arama (`Ctrl + K`):** Noktalama ve özel karakterlere karşı güvenli, `bm25` alaka sıralamalı SQLite FTS5 + `LIKE` fallback destekli komut paletinde `tag:`, `folder:`, `is:pinned/favorite/locked` arama operatörleri, eşleşme vurgulama ve `>` ön ekiyle hızlı komut çalıştırma.
- **8 Yerleşik Canlı Tema & Gelişmiş Ayarlar:** `DynamicResource`, tema uyumlu `CheckBox`/`RadioButton`/`Slider` + pasif durum stilleri ve açık temalarda dahil rozetler için otomatik WCAG AA (>= 4.5:1) kontrast uyarlaması sunan **Gece Modu**, **Gündüz Modu**, **Sıcak Kağıt**, **Zümrüt Orman**, **Nord**, **Catppuccin Mocha**, **Kızıl Gece** ve **Saf Minimal** temaları; yerleşik tema koruma/kopyalama, Hex renk doğrulama, özel tema CRUD, canlı önizleme, yazı tipi/boyutu, otomatik kayıt, dosya eki boyutu limiti, seçim halkalı renk paletine sahip klasör/etiket CRUD yönetimi, sistem tepsisi + zamanlanmış yedekleme ayarları ve sürüklenebilir çerçevesiz modal diyaloglar.
- **Yedekleme, `.md` İçe Aktarma, Güvenilirlik & Mimari:** Notları **Markdown** (YAML kaçışlı), Markdig AST tabanlı zengin **PDF**, **JSON** ve ekleriyle birlikte tam **ZIP** (`notum.db` + `backup.json` + `Attachments/`) formatlarında dışa aktarma; zamanlanmış bulut/yedek klasör desteği, JSON/ZIP yedekten geri yükleme ve YAML frontmatter destekli `.md` toplu içe aktarma. SQLite `busy_timeout`, UTC ISO-8601 tarih saklama, `user_version` şema geçişleri (`v3`), tek örnek (`Mutex`) koruması, `%LocalAppData%\Notum\crash.log` / `app.log` günlükleme ve arayüz tabanlı `AppCompositionRoot` mimarisi.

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
- `tests/Notum.Tests/` — 87 adet xUnit birim, WCAG AA kontrast ve STA WPF arayüz doğrulama testi.

## Veri Saklama

Tüm notlar, klasörler, etiketler, hatırlatıcılar, temalar ve ayarlar yerel olarak `%LocalAppData%\Notum\notum.db` SQLite veritabanında saklanır.
