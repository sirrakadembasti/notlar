# Notum — Yaz. Düzenle. Hatırla.

**Notum**, Windows için **.NET 9 WPF** ve yerel **SQLite (FTS5)** altyapısıyla geliştirilmiş modern koyu cam (glassmorphism) tasarımlı bir masaüstü not alma ve kişisel ajanda uygulamasıdır.

## Öne Çıkan Özellikler

- **Önizlemeli & Kartlı Görünüm:** Açılışta varsayılan olarak gelen **Önizlemeli Görünüm** (sol not listesi + sağ editör) ve 2 sütunlu duyarlı **Kart Görünümü** arasında tek tıkla geçiş.
- **Akıllı Kayıt Akışı:** Değişikliklerden **10 saniye** sonra alt durum çubuğunda canlı geri sayımla otomatik kayıt; editör üst araç çubuğunda ise anlık **Kaydet** (`Ctrl + S`) butonu.
- **Klasör ve Etiket Yönetimi:** Renkli klasörler, sabitlenenler, favoriler, arşiv / çöp kutusu görünümleri ve sol panelden tek tıkla etiket filtreleme.
- **Takvim & Ajanda + Hatırlatıcılar:** Aylık takvim üzerinden not ve hatırlatıcıları inceleme, görsel tarih/saat seçici ile zamanlı alarm ekleme ve üst bildirim zili üzerinden yaklaşan hatırlatıcıları takip etme.
- **Zengin Editör Desteği:** Başlık, kalın/italik, kod bloğu, alıntı, etkileşimli kontrol listeleri (checklist) ve dosya ekleri.
- **Anlık Arama (`Ctrl + K`):** SQLite FTS5 destekli komut paleti ile tüm not başlık ve içeriklerinde hızlı arama.
- **Gelişmiş Ayarlar & Canlı Temalar:** 4 sekmeli ayarlar penceresi üzerinden yazı tipi/boyutu, varsayılan görünüm/sıralama, yerleşik/özel tema CRUD, klasör CRUD ve etiket CRUD yönetimi.
- **Yedekleme & Dışa Aktarım:** Notları veya tüm arşivi **Markdown**, **PDF** ve **JSON** formatında dışa aktarma ve JSON yedekten geri yükleme.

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
- `src/Notum.App/` — .NET 9 WPF masaüstü uygulaması (ViewModel, View, SQLite veri katmanı ve servisler).
- `tests/Notum.Tests/` — xUnit birim ve STA WPF UI doğrulama testleri.

## Veri Saklama

Tüm notlar, klasörler, etiketler, hatırlatıcılar, temalar ve ayarlar yerel olarak `%LocalAppData%\Notum\notum.db` SQLite veritabanında saklanır.
