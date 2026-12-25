# Kullanım kılavuzu

[← Ana sayfa](../../README.md) · [English](../en/kullanim.md)

## Dil

Windows Türkçeyse Notum Türkçe, değilse İngilizce açılır. Değiştirmek için Ayarlar > Genel & Editör > **Dil / Language** kutusundan seçip **Şimdi yeniden başlat** düğmesine basın; açık notunuz kaydedilir. 1.8.0'dan önce Notum kullananlarda dil Türkçe kalır.

Notlarınız, klasörleriniz, etiketleriniz ve kendi şablonlarınız çevrilmez. Yazım denetimi seçilen dilde yapılır; editör araç çubuğundan kapatabilirsiniz.

## Klavye kısayolları

Kısayolları Ayarlar > **Kısayollar** sekmesinden değiştirebilirsiniz. `Ctrl + V` ve `Esc` sabittir.

| Kısayol | İşlev |
| --- | --- |
| `Ctrl + N` | Yeni not |
| `Ctrl + K` | Hızlı arama |
| `Ctrl + S` | Hemen kaydet |
| `Ctrl + P` | Yazdır |
| `Ctrl + F` / `Ctrl + H` | Notta bul / değiştir |
| `Ctrl + B` / `I` / `U` | Kalın / italik / altı çizili |
| `Ctrl + Shift + X` | Üstü çizili |
| `Ctrl + L` / `E` / `R` / `J` | Sola / ortaya / sağa / iki yana hizala |
| `Ctrl + Shift + K` / `Ctrl + Shift + L` | Kod / görev listesi |
| `Tab` / `Shift + Tab` | Liste girintisini artır / azalt |
| `Ctrl + V` / `Ctrl + Shift + V` | Yapıştır / düz metin olarak yapıştır |
| `Ctrl + tıklama` | Bağlantıyı aç |
| `Ctrl + 1..6` | Sol menü görünümleri arasında geç |
| `Esc` | Açık pencereyi veya çubuğu kapat |

## Arama ve notları bağlama

- Hızlı aramada `klasör:"İş"`, `tag:proje`, `is:pinned`, `is:favorite` ve `is:locked` ile daraltabilirsiniz. `>` yazınca komutlar listelenir.
- Notta `[[` yazıp başka bir notun adını seçerek iki notu bağlayabilirsiniz.

## Kilitli notlar

- Notun metni ve ekleri parolanızla şifrelenir. Notun başlığı ve ek dosyalarının adları şifrelenmez.
- Kilitli notun eki başka programda salt okunur bir kopya olarak açılır. Değiştirirseniz farklı kaydedip nota yeniden ekleyin.
- 1.7.0'dan önce kilitlediğiniz notları bir kez parolasıyla açın; ekleri o zaman şifrelenir.
- **Dashboard Kilidi** uygulamanın ekranını gizler, notları şifrelemez. Hassas notları ayrıca kilitleyin.

## Sınırlar

| Ne | Sınır |
| --- | --- |
| Klasör / etiket | 10 / 10 |
| Özel şablon / özel tema | 20 / 20 |
| Not metni / not başlığı | 20.000 / 200 karakter |
| Etiket adı / diğer adlar | 32 / 60 karakter |
| Not başına etkin hatırlatıcı | 2 |
| Not başına ek | 10 dosya, toplam 50 MB |
| Otomatik yedek | 10 dosya, toplam 1 GB (en yeni 3 yedek her durumda kalır) |
| Çöp kutusu | 30 gün sonra kalıcı silinir (Ayarlar'dan kapatılabilir) |

Sınırlar yalnızca yeni eklemeleri engeller; var olan veya yedekten gelen kayıtlar silinmez.

## Notlarım nerede?

Notlar `%LocalAppData%\Notum\notum.db` dosyasında, ekler aynı yerdeki `attachments` klasöründedir. Notum'u kaldırınca silinmezler.

## Sorun giderme

- **Güncelleme denetlenemiyor:** Kurum bilgisayarlarında güvenlik yazılımı Notum'u engelleyebilir. Yeni sürümü [indirme sayfasından](https://github.com/sirrakadembasti/notlar/releases/latest) elle kurun ya da bilgi işlem biriminizden izin isteyin.
- **Notum Windows ile açılmıyor:** Ayarlar > **Genel & Editör** bölümünden açın. Güvenlik yazılımı engellerse Notum kısayolu elle eklemenize yardım eder.
- **Kurulum türünü değiştirmek:** Notum'u kaldırıp yeniden kurun; notlarınız silinmez.
