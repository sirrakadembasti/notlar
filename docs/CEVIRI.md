# Belgelere yeni dil ekleme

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

Ekran görüntüleri `docs/gorseller/` klasöründedir ve bütün diller aynı dosyaları kullanır. Yenilerken gerçek notlarınızı değil, örnek notları gösterin.

Uygulama arayüzünün dili ayrı bir iştir; bu belge yalnızca GitHub'daki metinleri kapsar.
