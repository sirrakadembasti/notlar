# Geliştiriciler için

[← Ana sayfa](../../README.md) · [English](../en/gelistirme.md)

Notum; .NET 9, WPF ve yerel SQLite (WAL + FTS5) ile yazılmıştır. Mimari kararlar, güvenlik ayrıntıları ve bilinen tuzaklar [yol-haritam.md](../../yol-haritam.md) dosyasındadır.

## Derleme

Windows ve [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) gerekir. Komutlar ana klasörde çalıştırılır:

```powershell
dotnet build
dotnet run
dotnet test
```

## Proje yapısı

| Konum | İçerik |
| --- | --- |
| `src/Notum.App/` | Uygulama: görünümler, ViewModel'ler, veri katmanı, servisler |
| `tests/Notum.Tests/` | xUnit birim, güvenlik ve WPF arayüz testleri |
| `kurulum/` | Inno Setup betiği, sürüm ve kurulum betikleri |
| `.github/workflows/` | `ci.yml` derleme ve test, `release.yml` yayın |
| `Directory.Build.props` | Sürüm numarasının tek kaynağı |
| `Directory.Packages.props` | NuGet paket sürümleri |
| `docs/` | Dillere göre belgeler; çeviri için [CEVIRI.md](../CEVIRI.md) |

## Veri ve şifreleme

- Veriler `%LocalAppData%\Notum` klasöründedir. Not metni Markdown'dır; renk, boyut, vurgu ve hizalama `<span>` ile yazılır.
- Kilitli notlar AES-256-GCM ile şifrelenir; anahtar paroladan PBKDF2-SHA256 (600.000 yineleme) ve HKDF ile türetilir. Ekler ayrı `.notumek` dosyalarıdır.
- Şifreli tam yedekler (`.notumbak`) aynı yöntemleri kullanır.
- Şema geçişinden ve uygulama içi güncellemeden önce veritabanının kopyası alınır.

## Kurulum dosyası

```powershell
powershell -ExecutionPolicy Bypass -File kurulum\kurulum-olustur.ps1
```

.NET 9 SDK ve Inno Setup 6 gerekir; dosya `dagitim` klasörüne yazılır.

- **Standart kurulum** `C:\Program Files\Notum`, **Yalnızca benim için** `%LocalAppData%\Programs\Notum` klasörüne kurar. Güncelleme aynı türle sürer.
- Sessiz kurulum: `/VERYSILENT` ile birlikte `/ALLUSERS` ya da `/CURRENTUSER`.

## Yeni sürüm yayımlama

1. `powershell -ExecutionPolicy Bypass -File kurulum\surum-degistir.ps1 X.Y.Z`
2. Yenilikleri `SURUMLER.md` dosyasına yazın, commit edip gönderin.
3. GitHub testleri geçince etiketi gönderin: `git tag vX.Y.Z`, sonra `git push origin vX.Y.Z`.

`release.yml` testleri çalıştırır, kurulum dosyasını üretir ve [Releases](https://github.com/sirrakadembasti/notlar/releases) sayfasında yayımlar. Etiket uygulama sürümüyle aynı değilse yayın durur. Uygulama içi güncelleme bu sayfayı ve dosyanın SHA-256 kodunu kullanır.
