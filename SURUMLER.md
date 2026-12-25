# Notum Sürümleri

Sürüm numarası üç bölümdür: **büyük.küçük.düzeltme**.

- **Büyük** (2.0.0): kullanım şeklini değiştiren yenilikler
- **Küçük** (1.1.0): yeni özellikler
- **Düzeltme** (1.0.1): yalnızca hata düzeltmeleri

## 1.8.0 - 25.12.2026

- **Notum artık İngilizce de kullanılabilir.** Ayarlar > **Genel & Editör** sekmesinin başındaki **Dil / Language** kutusundan seçin; Notum notunuzu kaydedip yeni dilde yeniden açılır.
- Menüler, mesajlar, bildirimler, kısayol adları, hazır tema ve şablonlar, tarihler, yazdırma ve PDF seçilen dile geçer. Notlarınız, klasörleriniz, etiketleriniz ve kendi şablonlarınız çevrilmez.
- Yazım denetimi de seçilen dilde yapılır. Notlarınızı başka bir dilde yazıyorsanız araç çubuğundan kapatabilirsiniz.
- Şu an Notum kullananlar Türkçe devam eder. Yeni kurulumda Windows Türkçeyse Türkçe, değilse İngilizce açılır; kurulum sihirbazı da aynı dili kullanır.

**English:** Notum is now available in English. Choose it in Ayarlar (Settings) > Genel & Editör > **Dil / Language**; Notum saves your note and reopens in English. Your notes, folders and tags are not translated.

## 1.7.1 - 25.12.2026

- Düzeltme: bilgisayar Notum'un internete çıkmasını engellediğinde güncelleme denetimi artık "internet bağlantınızı denetleyin" demiyor; güvenlik yazılımının engelliyor olabileceğini söyleyip indirme sayfasına yönlendiriyor. Engelin kendisini Notum kaldıramaz; bunun için bilgi işlem biriminizden izin isteyin.
- **Güncellemeleri denetle** düğmesinde oluşan hatalar günlüğe de yazılır.

## 1.7.0 - 24.12.2026

- Kilitli notların ekleri de artık notun parolasıyla şifrelenir; diskte ve yedekte içerikleri okunamaz. Not açıkken görseller, yazdırma ve PDF eskisi gibi çalışır, kilit kaldırılınca dosyalar geri gelir.
- **Daha önce kilitlediğiniz notları bir kez parolasıyla açın.** Parolanız saklanmadığı için ekleri ancak o anda şifrelenebilir. Notum bunu bir kez hatırlatır; bekleyen notların kilit ekranında da yazar.
- Kilitli notun eki başka programda salt okunur bir kopya olarak açılır. Dosyayı değiştirirseniz farklı kaydedip nota yeniden ekleyin. Kopya, not kilitlenince veya Notum kapanınca silinir; dosya hâlâ açıksa kapatıldıktan sonra silinir.
- Şifreleme yarıda kesilirse eski dosyalar korunur. Bir ek şifrelenemez ya da çözülemezse notun kilit durumu değişmez ve hangi dosya olduğu söylenir.
- Eski yedekler geri yüklenebilir. Daha önce alınmış yedeklerin içindeki ekler ise şifresiz kalır; gerekmiyorsa o yedekleri silin. 1.7.0 yedeğindeki şifreli ekler daha eski sürümlerde açılmaz.
- Ek dosyalarının adları, not başlığı gibi şifrelenmez.

## 1.6.0 - 24.12.2026

- Bilgisayarda kopyalanan dosya ve görseller artık nota yapıştırılabilir (sağ tık, `Ctrl + V` veya sürükle bırak). Görseller notun içinde genişliğe sığdırılarak, belgeler tıklanabilir dosya adıyla görünür.
- Boyut sınırını aşan görsellerin nota eklenen kopyası küçültülür; bilgisayarınızdaki asıl dosya değişmez. Telefon fotoğrafları doğru yönde gösterilir.
- Eklenemeyen ya da notta gösterilemeyen dosyalar, nedenleriyle birlikte tek mesajda bildirilir.
- Not başına ek sayısı 5'ten 10'a çıktı (toplam yine 50 MB). Kilitli nota dosya eklerken, eklerin şifrelenmediği hatırlatılır.
- Yeni **Yazdır** penceresi: gerçek sayfa önizlemesi, yazıcı, yön, renk, sayfa aralığı, kopya sayısı ve PDF. Varsayılan dikey ve siyah beyazdır; son yazıcı hatırlanır.
- Biçim araç çubuğu iki satır oldu; bütün düğmeler görünür, ⋯ menüsünde yalnızca nota ait işlemler kaldı.
- Düzeltme: aynı adlı iki görselde ikisi de aynı resmi gösteriyordu.

## 1.5.0 - 24.12.2026

- Ayarlar'da **Hakkında** sekmesi var: sürüm, yapan kişi, lisans ve kullanılan açık kaynak bileşenler.
- Notum yeni sürümü GitHub'dan günde bir kez denetler ve üst çubukta haber verir; bu denetim Hakkında sekmesinden kapatılabilir. Notlarınız ve bilgileriniz gönderilmez.
- **Güncelle** düğmesi notlarınızı yedekler, kurulum dosyasını indirip doğrular ve Notum'u güncellenmiş olarak yeniden açar. Siz istemeden güncelleme indirilmez.
- Notum artık MIT lisansıyla açık kaynaktır. Kurulum dosyaları GitHub'daki Releases sayfasında yayımlanır.
- 1.4.1 ve öncesinde bu özellik olmadığı için 1.5.0 bir kez elle kurulmalıdır.

## 1.4.1 - 24.12.2026

- Kurulum türü yalnızca ilk kurulumda sorulur; güncellemeler sormadan önceki türle devam eder. Türü değiştirmek için Notum kaldırılıp yeniden kurulur, notlar silinmez.

## 1.4.0 - 24.12.2026

- Not editörü artık gerçek bir metin editörü: yazdığınız kalın, renkli veya başlıklı görünür, işaret (`**`, `#`) görünmez. Geri al/yinele, altı ve üstü çizili, yazı boyutu, yazı ve vurgu rengi, madde/numara/görev listesi, girinti, hizalama, alıntı, kod, bağlantı ve biçimi temizle eklendi.
- Kaydet'in yanında **Yazdır** var (Ctrl+P): yazıcıya gönderir ya da PDF olarak kaydeder. Kilidi açılmamış not yazdırılamaz.
- Türkçe yazım denetimi, Word ve web'den biçimli yapıştırma, düz yapıştırma (Ctrl+Shift+V), metnin içinde görsel ve seçili metnin kelime sayısı.
- Görev kutuları metnin içinde tıklanır; editörün altındaki ayrı kontrol listesi bu yüzden kalktı.
- Daha kompakt yerleşim: tek satırlık araç çubuğu, başlıkla yan yana etiketler, listede sayfa başına 6 not. Pencere 1080×650 açılır ve sonra sizin verdiğiniz boyutu hatırlar.
- Eski notlar olduğu gibi açılır. İlk açılışta veritabanının bir kopyası alınır (`notum.pre-editor-*.db`).
- Arama, renk ve boyut gibi biçim bilgilerini sonuç saymaz.
- PDF artık ek paket kullanmadan üretilir; metni seçilebilir ve aranabilir.

## 1.3.0 - 24.12.2026

- Kurulumun başında tür seçilir: **Standart kurulum** (Program Files, tüm kullanıcılar, yönetici izni ister) ya da **Yalnızca benim için** (kullanıcı klasörü, izin istemez).
- Kullanıcı klasöründe kuruluyken standart kurulum seçilirse kurulum eski kopyayı kaldırmayı önerir; notlar korunur.
- Standart kurulumda Notum tüm kullanıcılarda Windows ile açılır; her kullanıcı Ayarlar'dan yalnızca kendisi için kapatabilir.
- Windows ile başlatma kısayolu oluşturulamazsa kurulum bunu açıkça söyler ve adımları gösterir. "Başlangıca ekle" düğmesi önce kendisi bir kez daha dener.

## 1.2.0 - 23.12.2026

- Güvenlik yazılımı Windows ile başlatmayı engellerse kurulumda tek düğme yeter: "Başlangıca ekle" kısayolu panoya kopyalar ve Başlangıç klasörünü açar, siz Ctrl+V'ye basarsınız. Sonuç kendiliğinden görünür.
- Aynı düğme, ayar engellendiğinde Ayarlar > Genel & Editör'de de çıkar.

## 1.1.0 - 23.12.2026

- Kurulumda "Windows açıldığında Notum'u başlat" seçeneği (işaretli gelir); aynı ayar Ayarlar > Genel & Editör'de de var. Yönetici izni gerekmez.
- Güvenlik yazılımı bu ayarı engellerse kurulum, kısayolu elle eklemenin adımlarını gösterir.
- Windows ile açıldığında Notum pencereyi öne getirmez, görev çubuğunda bekler.
- Yeni kurulum tamamen boş başlar; örnek notlar, klasörler, etiketler ve hatırlatıcılar kaldırıldı.

## 1.0.0 - 23.12.2026

- İlk sürüm ve kurulum dosyası.
- Klasör, etiket, şablon, tema, hatırlatıcı, dosya eki ve not uzunluğu için üst sınırlar.
- Çöp kutusundaki notlar 30 gün sonra kalıcı olarak silinir; Ayarlar'dan kapatılabilir.
