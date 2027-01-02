<p align="center"><img src="Assets/Toolbelt-512.png" width="128" alt="Toolbelt"></p>

# Toolbelt

[English](README.md) · **Türkçe**

Toolbelt, ekranın kenarında duran küçük bir dock ve içinde her gün işe yarayan sekiz araç: pano geçmişi, QR ve yazı
tarayıcı, dosyalar için bir raf, renk seçici, hazır metinler, telefona aktarma, sesle yazma ve RAM temizleme. Her yerden **Alt+Q**'ya bas, aracı seç; işin bitince yine kaybolur.

![Pano](docs/tr-1-clipboard.png)

## Özellikler

- **Tek kısayol, tek dock** – Alt+Q dock'u ekranın kenarından kaydırarak çıkarır (sağ, sol ya da alt; sürükleyerek yerini
  değiştirebilirsin). Bir araca tıkla ya da numarasına bas (1, 2, 3…); dock'ta hangi araçların duracağını Ayarlar'dan seçersin, numaralar yeniden sıralanır. Alt+Q'ya tekrar basınca hepsi kaybolur. Araç penceresi
  içeriği kadar büyür ve başka yere tıklayınca kapanır (raf açık kalır, böylece başka pencerelerden dosya
  sürükleyebilirsin). Tek gezinme dock'tur: sekme yok, ana pencere yok.
- **Pano** – kopyalanan metinler, bağlantılar, dosyalar ve görseller geçmiş olarak saklanır:
  - görseller yan yana küçük resimler, metin ve bağlantılar sade satırlar olarak görünür; görsele tıklayınca büyük
    önizleme açılır;
  - bir öğe seçince bulunduğun pencereye doğrudan yapıştırılır (istersen sadece kopyalanır);
  - arama, sık kullandıklarını sabitleme, *Son* ve *Sabitlenen* ayrı görünüm, sabitlenenler kalarak ya da hepsiyle
    temizleme;
  - geçmişin ne kadar saklanacağı: bilgisayar kapanana kadar, 1 / 7 / 30 gün ya da sen silene kadar; öğe sayısı ve
    görsellerin kaplayacağı yer için sınır;
  - gizlilik: şifre yöneticilerinin işaretlediği kopyalar hiç kaydedilmez; kart numarası, IBAN ve şifreye benzeyen
    metinler gizlenir ve 1 dakika sonra silinir (ya da hiç kaydedilmez); seçtiğin uygulamalar yok sayılır; geçmiş
    10 dakika duraklatılabilir.
- **Tara** – tek bir *Alan seç* düğmesi: seçtiğin yerde QR kod varsa okunur, yoksa yazı kopyalanır (Windows'un kendi
  yazı tanıma motoruyla, internetsiz). Bütün ekranı, panodaki görseli, bir görsel dosyasını ya da sürüklenen görseli
  de okur. QR kodlu bir ekran görüntüsü kopyaladığında kendiliğinden fark edilir. Bağlantılar açılmadan önce nereye
  gittiğini gösterir; Wi-Fi kodlarında ağ adı görünür ve şifre kopyalanır. *QR oluştur* metni, bağlantıyı ya da Wi-Fi
  bilgilerini QR koda çevirir.
- **Raf** – dosyaları dock'a (ya da rafa) bırak, sen pencereler arasında gezerken beklesinler; sonra onları bir
  e-postaya, klasöre, siteye ya da herhangi bir uygulamaya sürükle. Bir dosyayı ekranın kenarına götürünce, dock gizli
  olsa bile raf dili dock'un altından kayarak çıkar. Resim, video ve belgelerin önizlemesi görünür; kutu çizerek, Ctrl ya
  da Shift ile seçebilirsin;
  sürüklerken dosyalar imlecin peşinden gelir. Raf hiçbir dosyayı taşımaz ya da kopyalamaz.
- **Renk** – büyüteçle ekrandaki herhangi bir pikselin rengini al (HEX, RGB, HSL, son renkler) ya da bütün ekrandan,
  bir alandan veya bir görselden 10 ana rengi, yani temayı çıkar; her rengin alanın ne kadarını kapladığı da görünür.
  Bir kodu, hepsini, CSS değişkenlerini ya da JSON'u kopyala veya paleti PNG olarak kaydet.
- **Hazır metin** – sık kullandığın metinler (adres, IBAN, hazır bir cevap): bir kez yaz, sonra listeyi açıp tıkla,
  bulunduğun yere yapışsın. Hiçbir şey klavyeni dinlemez; metinler bilgisayarında `snippets.json` dosyasında durur.
- **Telefon** – QR kodu telefonunun kamerasıyla okut, sayfa tarayıcıda açılsın; uygulama gerekmez. Fotoğraf, dosya ve
  yazıyı bilgisayara gönder (*İndirilenler\Toolbelt*), bilgisayarda bıraktığın dosyaları telefona indir. Kendi Wi-Fi'n
  üzerinden doğrudan gider; internete çıkmaz ama şifrelenmez, bu yüzden güvendiğin bir ağda kullan. Sayfanın adresi her
  seferinde yeni ve gizlidir, pencereyi kapatınca sayfa da kapanır. Windows'ta ayrıca:
  - **bilgisayarı telefondan yönet** (Android ve iPhone, aynı sayfa, uygulama yok): ekranı gör; dokun, kaydır, yakınlaştır, sürükle
    ve yaz ya da telefonu dokunmatik fare yap. Önce bilgisayar sorar; yönetilirken küçük bir çubuk bunu söyler, *Kes* düğmesi
    de oradadır. Görüntü, dokunmalar ve yazdıkların, yalnızca QR kodda bulunan bir anahtarla şifrelenir. Sayfanın kendisi
    düz http ile geldiği için öneri aynı: güvendiğin bir ağda kullan. Kilit ekranına, yönetici izni sorularına ve yönetici
    olarak açılmış programlara erişilemez.
  - **Android telefonun ekranını bilgisayarda gör ve kullan** (Android 11+, geliştirici seçeneklerinde *Kablosuz hata ayıklama*,
    bir kez QR kodla eşleştirilir). Telefona bir şey kurulmaz. Bunun için [scrcpy](https://github.com/Genymobile/scrcpy)
    ilk kullanımda kendi GitHub sayfasından iner (yaklaşık 11 MB).
- **Sesle yaz** – Alt+W'ye bas, konuş, yeniden bas: söylediğin, bulunduğun yere yazılır. Ses modeli (Whisper, 181 ya da
  547 MB) bir kez Hugging Face'ten iner; sonrasında internetsiz çalışır ve sesin bilgisayardan çıkmaz.
- **RAM temizle** (Windows) – tek tıkla belleği boşaltır, ne kadar boşaldığını küçük bir bildirimle söyler. Neyin boşaltılacağını
  Ayarlar'dan seç: programların belleği, Windows'un önbelleği, yazılmayı bekleyenler. Windows, Toolbelt her açıldığında bir kez yönetici izni ister.
- **English / Türkçe** – ilk açılışta Windows'un diline göre seçilir; Ayarlar'dan değiştirilebilir.

![Görsel önizleme](docs/tr-2-preview.png)
![Tara](docs/tr-3-scan.png)
![Raf](docs/tr-4-shelf.png)
![Renk](docs/tr-5-color.png)
![Ayarlar](docs/tr-6-settings.png)

*Ekran görüntülerinde README için hazırlanmış örnek veriler var, gerçek kişisel dosyalar değil.*

## Sistem gereksinimleri

- Windows 10 (1809 ve sonrası) ya da 11, 64 bit
- .NET 10 Desktop Runtime (eksikse kurulum programı indirip kurar)
- Bellek, ekran görüntülerindeki geçmişle ölçüldü:

  | Durum | Çalışma kümesi | Özel bellek |
  |---|---|---|
  | Tepside beklerken (yalnız dock) | **~10 MB** | ~95 MB |
  | Bir araç açıkken | ~90–100 MB | ~130 MB |
  | Araç kapandıktan sonra | ~13 MB | ~125 MB |

  Bir aracın penceresi açınca kurulur, kapanınca bellekten atılır; QR ve yazı okuma bileşenleri ancak ilk
  gerektiklerinde yüklenir.

## Kurulum

1. Sürüm sayfasından `Toolbelt-0.0.4-Setup.exe`'yi indirip çalıştır.
2. Kurulum programı dijital olarak imzalı değil, bu yüzden Windows SmartScreen *"Windows bilgisayarınızı korudu"*
   diyebilir. **Ek bilgi → Yine de çalıştır**'a tıkla.
3. Toolbelt, Ayarlar'dan açmadıkça Windows'la birlikte başlamaz (pano geçmişinin sürekli çalışması için gerekir).
   Windows'la başladığında sadece tepside durur: Alt+Q'ya basana kadar ekranda bir şey görünmez.
4. Kaldırmak için *Ayarlar → Uygulamalar*. Ayarların ve geçmişin de silinip silinmeyeceğini sen seçersin.
5. Güncellemeler: Toolbelt günde bir kez GitHub'da yeni sürüm olup olmadığına bakar (Ayarlar → *Genel*, varsayılan
   olarak açık) ve varsa yenilikleriyle birlikte küçük bir kartta sunar. *Güncelle* indirir, doğrular, kurar ve
   Toolbelt'i yeniden açar. Yalnızca sürüm sorgusu gönderilir; başka hiçbir şey gönderilmez.

## Mac'te Toolbelt

- Sürüm sayfasından `Toolbelt-<sürüm>-Mac-arm64.dmg` (Apple Silicon: M1 ve sonrası) ya da `Toolbelt-<sürüm>-Mac-x64.dmg` (Intel) dosyasını indir,
  aç ve Toolbelt'i Uygulamalar'a sürükle. macOS 14 veya sonrası gerekir.
- Toolbelt'in henüz ücretli Apple sertifikası yok, bu yüzden macOS ilk açılışta durdurur: **Bitti**'yi seç, sonra
  **Sistem Ayarları → Gizlilik ve Güvenlik → Yine de Aç**. macOS güncellemeden sonra yeniden sorabilir.
- ⌃⌥Q; Pano, Tara, Raf ve Renk araçlarının olduğu çubuğu açıp kapatır. Toolbelt menü çubuğunda durur, kısayol ayarlarından değişir.
- İki izin var, yalnız işine yarayacaksa ver: **Erişilebilirlik**, seçtiğin öğeyi bulunduğun yere yapıştırır; **Ekran Kaydı**, ekrandaki yazıyı,
  kodu ve rengi okur. Hiçbir şey Mac'inden çıkmaz. Güncellemeden sonra macOS bunları unutabilir: orada Toolbelt'i kapatıp yeniden aç.
- Yazıyı macOS'in kendisi okur (Vision), internet gerekmez.
- Ayarlar: `~/Library/Application Support/Creaps/Toolbelt`. Mac sürümü `Mac/` klasöründe (Avalonia, .NET 10); `Mac/package.sh` onu Mac'te paketler.

## Ayarlar nerede?

- Ayarlar: `%APPDATA%\Creaps\Toolbelt\settings.json`
- Pano geçmişi: `%APPDATA%\Creaps\Toolbelt\clipboard` (`history.json`, görseller PNG ve küçük önizlemeler olarak)
- Hata günlüğü: `%APPDATA%\Creaps\Toolbelt\error.log`
- Hiçbir şey bilgisayarından çıkmaz: hesap yok, bulut yok, kullanım verisi toplanmaz.

## Kaynaktan derleme

Gerekenler: .NET 10 SDK; kurulum dosyası için ayrıca Creaps Installer'ın `creaps-pack.exe`'si (`CREAPS_PACK` ile göster
ya da CreapsInstaller reposunu bunun yanında tut).

- `Build.cmd` – derler ve uygulamayı `App\Toolbelt.exe`'ye koyar (Toolbelt açıkken de çalışır). Günlük: `build.log`.
- `Package.cmd` – sürüm derlemesi yapar ve Creaps Installer ile `Dist\Toolbelt-0.0.4-Setup.exe` ile `.sha256`
  dosyasını üretir (ayarlar `Installer\manifest.json`'da). Günlük: `package.log`.

Ya da elle: `dotnet build Toolbelt.csproj -c Release`.

## Üçüncü parti bileşenler

- [ZXing.Net](https://github.com/micjahn/ZXing.Net) – QR ve 2B kod okuma ve oluşturma (Apache License 2.0).
- [scrcpy](https://github.com/Genymobile/scrcpy) – Android ekranı (Apache License 2.0); pakette yok, ilk kullanımda iner.
- [Whisper.net](https://github.com/sandrohanea/whisper.net) ve [whisper.cpp](https://github.com/ggml-org/whisper.cpp) – konuşma tanıma (MIT lisansı); modeller OpenAI'ın Whisper'ı (MIT lisansı).
- Yazı okuma, Windows'un kendi yazı tanıma motorunu (`Windows.Media.Ocr`) kullanır; hangi dilleri okuyacağı Windows'ta
  yüklü dillere bağlıdır.
- Kurulum programı Creaps Installer'dır.
- Mac sürümü: .NET çalışma ortamı, Avalonia, SkiaSharp ve HarfBuzzSharp (MIT lisansı) ile Inter yazı tipi (SIL Open Font License 1.1).

## Lisans

© 2026 Onur AVCI. Tüm hakları saklıdır. Bkz. [LICENSE](LICENSE). Bu yazılımı kullanmak istersen lütfen izin iste.
