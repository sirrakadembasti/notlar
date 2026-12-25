# Yeni dil ekleme

## Belgeler

Türkçe asıl metindir. GitHub ana sayfada `README.md` dosyasını gösterir; diğer diller oradan bağlanır.

| Dil | Ana sayfa | Belgeler |
| --- | --- | --- |
| Türkçe (`tr`) | `README.md` | `docs/tr/` |
| İngilizce (`en`) | `README.en.md` | `docs/en/` |
| Yeni dil | `README.<kod>.md` | `docs/<kod>/` |

1. `README.md` dosyasını `README.<kod>.md`, `docs/tr/` klasörünü `docs/<kod>/` adıyla kopyalayıp çevirin. Dosya adlarını değiştirmeyin.
2. Yeni dosyalardaki `docs/tr/` bağlantılarını `docs/<kod>/`, `../../README.md` bağlantılarını `../../README.<kod>.md` yapın.
3. Bütün README dosyalarının ve belgelerin başındaki dil satırına yeni dili ekleyin. README'de bulunulan dil kalın, diğerleri bağlantı olur.
4. Türkçe metin değişince çevirileri aynı commit'te güncelleyin.

Ekran görüntüleri `docs/gorseller/` klasöründedir: Türkçe için `editor.png`, diğer diller için `editor.<kod>.png`. Yenilerken gerçek notlarınızı değil, örnek notları gösterin.

## Uygulama

Metinler kodda Türkçe yazılır: C# içinde `L.T("Kaydet")` ve `L.F($"{n} not")`, XAML içinde `{l:T 'Kaydet'}`. Diğer diller `src/Notum.App/Languages/<kod>.json` dosyasındadır: solda Türkçe metin, sağda çevirisi.

1. `en.json` dosyasını `<kod>.json` adıyla kopyalayıp sağdaki metinleri çevirin. `{0}` gibi yer tutucuları ve baştaki, sondaki boşlukları koruyun.
2. Tekil ve çoğulu farklı olan metinleri `{0} note || {0} notes` biçiminde yazın; ilk sayı 1 ise soldaki kullanılır.
3. `src/Notum.App/Languages/L.cs` içindeki `Languages` listesine dili ekleyin.
4. `kurulum/Notum.iss` dosyasında `[Languages]`, `[Messages]` ve `[CustomMessages]` bölümlerine aynı kodla ekleyin.
5. `dotnet test` çalıştırın. `LanguageTests` çevrilmemiş, artık kullanılmayan ya da yer tutucusu uymayan metni adıyla bildirir.

Yeni bir ekran metni eklerken de aynı kural geçerlidir: çevirisi `en.json` içine yazılmadan testler geçmez.
