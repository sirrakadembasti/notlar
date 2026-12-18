# Notum — Yaz. Düzenle. Hatırla.

**Notum**, Windows için **.NET 9 WPF** ve yerel **SQLite (FTS5)** altyapısıyla geliştirilmiş cam efektli (glassmorphism) ve tam canlı temalı bir masaüstü not alma ve kişisel ajanda uygulamasıdır.

## Öne Çıkan Özellikler

- **Önizlemeli & Kartlı Görünüm:** Açılışta varsayılan olarak gelen **Önizlemeli Görünüm** (`Recycling` sanallaştırmalı sol not listesi + sağ editör) ve 1/2/3 sütunlu duyarlı **Kart Görünümü** arasında tek tıkla geçiş; otomatik kayıtta scroll konumunu koruyan yerinde liste fark güncellemesi; çoklu monitör çalışma alanı algılama, pencere boyutu/konumu ve `GridSplitter` genişliği kalıcılığı ile dar pencere boyutlarında tek satır kalan kırılmaz editör üst çubuğu.
- **Akıllı Kayıt & Başlık Deneyimi:** Tıklama veya ilk tuş vuruşunda otomatik temizlenen **`Yeni Not Başlığı`** hayalet başlık alanı, değişikliklerden **10 saniye** sonra alt durum çubuğunda canlı geri sayımlı otomatik kayıt ve editörde anlık **Kaydet** (`Ctrl + S`) butonu.
- **Klasör ve Etiket Yönetimi:** Renkli klasörler, sabitlenenler, favoriler, arşiv / çöp kutusu görünümleri (çöp kutusunda tam salt-okunur koruma, kalıcı silme/boşaltma işlemlerinde onay diyaloğu) ve sol panelden tek tıkla etiket filtreleme.
- **Takvim & Ajanda + Otomatik Hatırlatıcılar:** Yalnızca açıkken yenilenen aylık takvim ve `ObservableObject` gün hücreleri üzerinden not ve hatırlatıcıları inceleme, ileri tarihli bir günde `+ Yeni Not` tıklandığında otomatik hatırlatıcı oluşturup **Hatırlatıcılı Notlar** moduna geçme, `NotifiedAt` yaşam döngüsü ile mükerrer olmayan uyarı takibi ve geçmiş tarih/saat doğrulamalı görsel tarih/saat seçici ile zamanlı alarm ekleme.
- **Zengin Editör & Güvenli Dosya Ekleri:** Başlık, kalın/italik, kod bloğu, alıntı (`Ctrl + Z` geri alma geçmişini koruyan araç çubuğu), kaydırılabilir etkileşimli kontrol listeleri (checklist), göreceli dosya yolu saklama, çalıştırılabilir dosya açılışında güvenlik uyarısı ve varsayılan **3 MB** dosya boyutu limitine sahip ekleme desteği (limit **Ayarlar** içinden değiştirilebilir).
- **Anlık Arama (`Ctrl + K`):** Noktalama ve özel karakterlere karşı güvenli, `bm25` alaka sıralamalı SQLite FTS5 + `LIKE` fallback destekli komut paleti ile tüm not başlık ve içeriklerinde hızlı arama.
- **8 Yerleşik Canlı Tema & Gelişmiş Ayarlar:** `DynamicResource`, tema uyumlu `CheckBox`/`RadioButton`/`Slider` + pasif durum stilleri ve açık temalarda dahil rozetler için otomatik WCAG AA (>= 4.5:1) kontrast uyarlaması sunan **Gece Modu**, **Gündüz Modu**, **Sıcak Kağıt**, **Zümrüt Orman**, **Nord**, **Catppuccin Mocha**, **Kızıl Gece** ve **Saf Minimal** temaları; yerleşik tema koruma/kopyalama, Hex renk doğrulama, özel tema CRUD, canlı önizleme, yazı tipi/boyutu, otomatik kayıt, dosya eki boyutu limiti, seçim halkalı renk paletine sahip klasör/etiket CRUD yönetimi ve sürüklenebilir çerçevesiz modal diyaloglar.
- **Yedekleme, Güvenilirlik & Mimari:** Notları veya tüm arşivi **Markdown** (YAML kaçışlı), arka plan iş parçacığında üretilen **PDF** ve **JSON** formatında dışa aktarma; hatırlatıcı, özel tema, arşiv durumu ve orijinal tarihleri koruyup mükerrer kaydı önleyen JSON yedekten geri yükleme. SQLite `busy_timeout`, UTC ISO-8601 tarih saklama, `user_version` şema geçişleri, tek örnek (`Mutex`) koruması, `%LocalAppData%\Notum\crash.log` / `app.log` günlükleme ve arayüz tabanlı `AppCompositionRoot` mimarisi.

## Klavye Kısayolları

| Kısayol | İşlev |
| --- | --- |
| `Ctrl + N` | Yeni not oluştur |
| `Ctrl + K` | Hızlı arama komut paletini aç / kapat |
| `Ctrl + S` | Etkin notu hemen kaydet |
| `Esc` | Arama paletini, bildirimleri veya tam editörü kapat |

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
- `tests/Notum.Tests/` — 75 adet xUnit birim, WCAG AA kontrast ve STA WPF arayüz doğrulama testi.

## Veri Saklama

Tüm notlar, klasörler, etiketler, hatırlatıcılar, temalar ve ayarlar yerel olarak `%LocalAppData%\Notum\notum.db` SQLite veritabanında saklanır.
