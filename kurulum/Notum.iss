; Notum kurulum sihirbazı (Inno Setup 6). Doğrudan derlemeyin: kurulum-olustur.ps1 sürümü ve klasörleri verir.
#ifndef Surum
  #error Surum verilmedi. kurulum-olustur.ps1 betigini calistirin.
#endif

; AppId değişirse güncelleme, eski kurulumun üzerine değil yanına kurulur. Değiştirmeyin.
[Setup]
AppId={{8E0D3E0B-5B0C-4C39-9F0E-6B7B1D2C4A51}
AppName=Notum
AppVersion={#Surum}
AppVerName=Notum {#Surum}
AppPublisher=sirrakadembasti
AppPublisherURL=https://github.com/sirrakadembasti/notlar
VersionInfoVersion={#Surum}
; Kurulum türünü kullanıcı seçer: Program Files (yönetici izni ister) ya da kendi klasörü (istemez). Seçim sihirbazdan önce sorulur,
; çünkü Windows yönetici iznini yalnızca program başlarken verir. Güncellemede sorulmaz, önceki tür kullanılır; türü değiştirmek
; için Notum kaldırılıp yeniden kurulur (ya da kurulum /ALLUSERS veya /CURRENTUSER ile açılır).
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
UsePreviousPrivileges=yes
DefaultDirName={autopf}\Notum
DisableProgramGroupPage=yes
DisableWelcomePage=no
ShowLanguageDialog=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
; Uygulamanın tek örnek kilidi (App.xaml.cs). Notum açıkken dosyalar değiştirilmez.
AppMutex=Local\Notum_SingleInstance_Mutex_v1
SetupIconFile=..\src\Notum.App\Assets\notum.ico
UninstallDisplayIcon={app}\Notum.exe
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir={#CiktiKlasoru}
OutputBaseFilename=Notum-Kurulum-{#Surum}

; Dil sorulmaz: Windows'un dili kullanılır, listede yoksa ilk dil (İngilizce). Güncellemede önceki kurulumun dili korunur.
; Adlar uygulamadaki dil kodlarıyla (Languages/L.cs) aynıdır. Yeni dil: buraya bir satır, aşağıya o dilin iletileri.
[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"

[Messages]
tr.PrivilegesRequiredOverrideTitle=Notum - Kurulum türü
tr.PrivilegesRequiredOverrideInstruction=Notum nasıl kurulsun?
tr.PrivilegesRequiredOverrideText1=Notlarınız iki seçenekte de yalnızca sizin hesabınızda saklanır. Seçiminiz sonraki güncellemelerde de kullanılır.
tr.PrivilegesRequiredOverrideAllUsersRecommended=&Standart kurulum (önerilir)%nProgram Files klasörüne kurulur, bu bilgisayardaki herkes kullanabilir. Yönetici izni gerekir.
tr.PrivilegesRequiredOverrideCurrentUser=&Yalnızca benim için%nKullanıcı klasörünüze kurulur. Yönetici izni gerekmez; kurum bilgisayarları ve kısıtlı hesaplar için uygundur.
tr.SetupAppRunningError=Notum şu anda çalışıyor.%n%nPencereyi kapatmak yetmeyebilir: görev çubuğunun sağındaki Notum simgesine sağ tıklayıp Çıkış'ı seçin. Sonra devam etmek için Tamam'ı seçin.
tr.UninstallAppRunningError=Notum şu anda çalışıyor.%n%nPencereyi kapatmak yetmeyebilir: görev çubuğunun sağındaki Notum simgesine sağ tıklayıp Çıkış'ı seçin. Sonra devam etmek için Tamam'ı seçin.

en.PrivilegesRequiredOverrideTitle=Notum - Setup Type
en.PrivilegesRequiredOverrideInstruction=How should Notum be installed?
en.PrivilegesRequiredOverrideText1=Either way, your notes are stored only in your own account. Your choice is also used for later updates.
en.PrivilegesRequiredOverrideAllUsersRecommended=&Standard installation (recommended)%nInstalled in the Program Files folder; everyone on this computer can use it. Requires administrator permission.
en.PrivilegesRequiredOverrideCurrentUser=&Only for me%nInstalled in your user folder. No administrator permission needed; suitable for work computers and restricted accounts.
en.SetupAppRunningError=Notum is running.%n%nClosing the window may not be enough: right-click the Notum icon on the right of the taskbar and choose Exit. Then choose OK to continue.
en.UninstallAppRunningError=Notum is running.%n%nClosing the window may not be enough: right-click the Notum icon on the right of the taskbar and choose Exit. Then choose OK to continue.

[CustomMessages]
tr.Masaustu=Masaüstüne kısayol ekle
tr.Baslangic=Windows açıldığında Notum'u başlat
tr.SimdiAc=Notum'u şimdi aç
tr.BaslangicTamam=Tamam, Notum Windows ile birlikte açılacak.
tr.Bekleniyor=Bekleniyor: açılan klasörde boş bir yere tıklayıp Ctrl+V'ye basın.
tr.SimdiDegil=Şimdi değil
tr.YapistirSonraki=Açılan klasörde Ctrl+V'ye bastıktan sonra Sonraki'yi seçin.
tr.PanoOlmadi=Kısayol panoya kopyalanamadı. Açılacak ilk klasördeki Notum kısayolunu Ctrl+C ile kopyalayıp ikinci klasöre Ctrl+V ile yapıştırın.
tr.ZatenKurulu=Notum bu bilgisayarda standart kurulumla zaten kurulu; Başlat menüsünden açabilirsiniz.%n%nGüncellemek için kurulumu yeniden açın; tür sorulursa "Standart kurulum" seçeneğini seçin.
tr.EskiBaslik=Notum kullanıcı klasörünüzde de kurulu
tr.EskiSoru=Standart kurulum yeni bir kopya kurar. Eskisi ne yapılsın? Notlarınız iki seçenekte de korunur.
tr.EskiKaldir=Eski kopyayı kaldır (önerilir)
tr.EskiKaldirAciklama=Yeni kopya kurulduktan sonra kullanıcı klasörünüzdeki kopya kaldırılır.
tr.IkisiKalsin=İkisi de kalsın
tr.IkisiKalsinAciklama=Bilgisayarda iki Notum olur; ikisi de aynı notları açar.
tr.KlasorDolu=Bu klasörde kaldırılacak eski kopya var. Lütfen başka bir klasör seçin.
tr.EskiKalmis=Notum kuruldu, ancak kullanıcı klasörünüzdeki eski kopya kaldırılamadı.%n%nWindows Ayarlar > Uygulamalar bölümünden kaldırabilirsiniz. Notlarınız silinmez.
tr.ElleBaslik=Windows ile başlatma kısayolu oluşturulamadı
tr.ElleAltBaslik=Notum kuruldu, ancak Windows ile başlatma kısayolu otomatik oluşturulamadı.
tr.ElleYazi=Bu bilgisayarın güvenlik ayarları engellemiş olabilir. Kısayolu kendiniz ekleyebilirsiniz:%n%n1.  Aşağıdaki "Başlangıca ekle" düğmesine basın. Başlangıç klasörü açılır.%n2.  Açılan klasörde boş bir yere tıklayıp Ctrl+V'ye basın.%n3.  Bu pencereye dönüp Sonraki'yi seçin.%n%nBunu daha sonra Notum'un Ayarlar penceresinden de yapabilirsiniz.
tr.BaslangicaEkle=Başlangıca ekle
tr.NotlarDuruyor=Notlarınız silinmedi. Notum'u yeniden kurarsanız kaldığınız yerden devam edersiniz.%n%nNotların bulunduğu klasör:

en.Masaustu=Add a desktop shortcut
en.Baslangic=Start Notum when Windows starts
en.SimdiAc=Open Notum now
en.BaslangicTamam=Done, Notum will open with Windows.
en.Bekleniyor=Waiting: click an empty spot in the folder that opened and press Ctrl+V.
en.SimdiDegil=Not now
en.YapistirSonraki=Press Ctrl+V in the folder that opened, then choose Next.
en.PanoOlmadi=The shortcut could not be copied to the clipboard. In the first folder that opens, copy the Notum shortcut with Ctrl+C, then paste it into the second folder with Ctrl+V.
en.ZatenKurulu=Notum is already installed on this computer with the standard installation; you can open it from the Start menu.%n%nTo update it, open the setup again; if you are asked for the type, choose "Standard installation".
en.EskiBaslik=Notum is also installed in your user folder
en.EskiSoru=The standard installation installs a new copy. What should happen to the old one? Your notes are kept either way.
en.EskiKaldir=Remove the old copy (recommended)
en.EskiKaldirAciklama=After the new copy is installed, the copy in your user folder is removed.
en.IkisiKalsin=Keep both
en.IkisiKalsinAciklama=The computer will have two copies of Notum; both open the same notes.
en.KlasorDolu=This folder contains the old copy that will be removed. Please choose another folder.
en.EskiKalmis=Notum was installed, but the old copy in your user folder could not be removed.%n%nYou can remove it in Windows Settings > Apps. Your notes are not deleted.
en.ElleBaslik=The startup shortcut could not be created
en.ElleAltBaslik=Notum was installed, but the shortcut that starts it with Windows could not be created automatically.
en.ElleYazi=This computer's security settings may have blocked it. You can add the shortcut yourself:%n%n1.  Press the "Add to startup" button below. The Startup folder opens.%n2.  Click an empty spot in that folder and press Ctrl+V.%n3.  Return to this window and choose Next.%n%nYou can also do this later in the Settings window of Notum.
en.BaslangicaEkle=Add to startup
en.NotlarDuruyor=Your notes were not deleted. If you install Notum again, you can continue where you left off.%n%nThe folder with your notes:

[Tasks]
Name: "masaustu"; Description: "{cm:Masaustu}"
Name: "baslangic"; Description: "{cm:Baslangic}"

[Files]
Source: "{#YayinKlasoru}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Notum"; Filename: "{app}\Notum.exe"
Name: "{autodesktop}\Notum"; Filename: "{app}\Notum.exe"; Tasks: masaustu

; Başlangıç klasörüne kopyalanacak hazır kısayol. Uygulama da (AutoStartService.cs) bunu kullanır.
Name: "{app}\Baslangic\Notum"; Filename: "{app}\Notum.exe"; Parameters: "--baslangic"; WorkingDir: "{app}"

[Run]
Filename: "{app}\Notum.exe"; Description: "{cm:SimdiAc}"; Flags: nowait postinstall skipifsilent
; Uygulama içinden güncellemede yeni sürüm kendiliğinden, kullanıcının kendi izniyle açılır.
Filename: "{app}\Notum.exe"; Parameters: "--guncellendi"; Flags: nowait runasoriginaluser; Check: Guncelleme

[Code]
// Windows ile başlatma: önce hazır kısayol Başlangıç klasörüne kopyalanır, olmazsa Run kaydı denenir. Standart kurulumda
// ikisi de tüm kullanıcılar içindir (ortak klasör, HKLM), diğerinde yalnızca kuran kullanıcı içindir. Kurumun güvenlik yazılımı ikisini de reddederse engel aşılmaya
// çalışılmaz: kısayol panoya konur, kullanıcı onu kendi Başlangıç klasörüne kendi eliyle yapıştırır. Adlar AutoStartService.cs ile aynı olmalıdır.
// Uygulama içinden güncelleme (UpdateService.cs): Notum bu dosyayı /SILENT ve /GUNCELLEME=1 ile açar. Kurulum gereken izinleri
// aldıktan sonra Notum'a "hazırım" işareti verir; Notum notu kaydedip kapanır. Onay reddedilirse işaret gitmez, Notum açık kalır.
const
  NotumKilidi = '{#SetupSetting("AppMutex")}';
  HazirIsareti = 'Local\Notum_Guncelleme_Hazir_v1';
  CalistirAnahtari = 'Software\Microsoft\Windows\CurrentVersion\Run';
  OnayAnahtari = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved';
  KaldirmaAnahtari = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#StringChange(SetupSetting("AppId"), "{{", "{")}_is1';
  EklendiKaydi = 'Inno Setup CodeFile: BaslangicEklendi';
  UygulamaAnahtari = 'Software\Notum';
  KapatmaKaydi = 'BaslangictaAcma';   // Kullanıcı ortak başlatmayı Ayarlar'dan yalnızca kendisi için kapattı
  DosyaListesi = 15;       // CF_HDROP: Dosya Gezgini'nde Ctrl+C ile aynı biçim
  TasinabilirBellek = 2;   // GMEM_MOVEABLE

var
  GorevAyarlandi: Boolean;
  ElleSayfasi: TWizardPage;
  DurumYazisi: TNewStaticText;
  DenetimSayaci: LongWord;
  YapistirmaBekleniyor: Boolean;
  BaskaHesap: Boolean;          // Yönetici izni başka bir hesabın parolasıyla verildi
  EskiVar: Boolean;             // Standart kurulumdan sonra kullanıcı klasöründeki eski kopya kaldırılacak
  EskiBaslangicKapali: Boolean; // Kullanıcı eski kopyada Windows ile başlatmayı kapatmıştı
  EskiKaldirildi: Boolean;
  NotumKapandi: Boolean;        // Güncelleme için kapatıldı; kurulum yarıda kalırsa eski sürüm yeniden açılır
  Kuruldu: Boolean;

function OpenEvent(Erisim: LongWord; Miras: BOOL; Ad: String): LongWord; external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Isaret: LongWord): BOOL; external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(Tutamac: LongWord): BOOL; external 'CloseHandle@kernel32.dll stdcall';
function OpenClipboard(Pencere: HWND): BOOL; external 'OpenClipboard@user32.dll stdcall';
function EmptyClipboard: BOOL; external 'EmptyClipboard@user32.dll stdcall';
function SetClipboardData(Bicim: LongWord; Bellek: LongWord): LongWord; external 'SetClipboardData@user32.dll stdcall';
function CloseClipboard: BOOL; external 'CloseClipboard@user32.dll stdcall';
function GlobalAlloc(Tur, Boyut: LongWord): LongWord; external 'GlobalAlloc@kernel32.dll stdcall';
function GlobalLock(Bellek: LongWord): LongWord; external 'GlobalLock@kernel32.dll stdcall';
function GlobalUnlock(Bellek: LongWord): BOOL; external 'GlobalUnlock@kernel32.dll stdcall';
function GlobalFree(Bellek: LongWord): LongWord; external 'GlobalFree@kernel32.dll stdcall';
procedure BellegeYaz(Hedef: LongWord; const Kaynak: String; Boyut: LongWord); external 'RtlMoveMemory@kernel32.dll stdcall';
function SetTimer(Pencere: HWND; Kimlik, Aralik, Islev: LongWord): LongWord; external 'SetTimer@user32.dll stdcall';
function KillTimer(Pencere: HWND; Kimlik: LongWord): BOOL; external 'KillTimer@user32.dll stdcall';

// Kurulum türüne göre ortak ya da kişisel Başlangıç klasörü.
function BaslangicKisayolu: String;
begin
  Result := ExpandConstant('{autostartup}\Notum.lnk');
end;

function KisiselKisayol: String;
begin
  Result := ExpandConstant('{userstartup}\Notum.lnk');
end;

function HazirKisayol: String;
begin
  Result := ExpandConstant('{app}\Baslangic\Notum.lnk');
end;

// Standart kurulumda kullanıcının kendi eklediği kısayol da sayılır; birazdan kaldırılacak eski kopyanınki sayılmaz.
function KisiselBaslangicAcik: Boolean;
begin
  Result := (not EskiVar or EskiKaldirildi)
    and (FileExists(KisiselKisayol) or RegValueExists(HKCU, CalistirAnahtari, 'Notum'));
end;

function BaslangicAcik: Boolean;
begin
  Result := FileExists(BaslangicKisayolu) or RegValueExists(HKA, CalistirAnahtari, 'Notum') or KisiselBaslangicAcik;
end;

procedure BaslangiciKaldir;
begin
  DeleteFile(BaslangicKisayolu);
  RegDeleteValue(HKA, CalistirAnahtari, 'Notum');
  DeleteFile(KisiselKisayol);
  RegDeleteValue(HKCU, CalistirAnahtari, 'Notum');
end;

procedure BaslangiciEkle;
begin
  // Kısayol zaten varsa dokunulmaz: güvenlik yazılımı yenisini eklemeyi reddedebilir.
  if FileExists(BaslangicKisayolu) or (IsAdminInstallMode and KisiselBaslangicAcik) then Exit;
  if FileCopy(HazirKisayol, BaslangicKisayolu, False) then
    RegDeleteValue(HKA, CalistirAnahtari, 'Notum')
  else
  begin
    Log('Başlangıç klasörüne kopyalanamadı; Run kaydı deneniyor.');
    if not RegWriteStringValue(HKA, CalistirAnahtari, 'Notum', '"' + ExpandConstant('{app}\Notum.exe') + '" --baslangic') then
      Log('Run kaydı da yazılamadı.');
  end;
end;

function DosyayiPanoyaKoy(const Dosya: String): Boolean;
var
  Veri: String;
  Bellek, Adres: LongWord;
begin
  Result := False;
  // DROPFILES başlığı 20 bayttır: ilk alan dosya adının başladığı yer, son alan "adlar Unicode" bilgisidir.
  Veri := #20#0#0#0#0#0#0#0#1#0 + Dosya + #0#0;
  if not OpenClipboard(WizardForm.Handle) then Exit;
  try
    Bellek := GlobalAlloc(TasinabilirBellek, Length(Veri) * 2);
    if Bellek = 0 then Exit;
    Adres := GlobalLock(Bellek);
    if Adres <> 0 then
    begin
      BellegeYaz(Adres, Veri, Length(Veri) * 2);
      GlobalUnlock(Bellek);
      EmptyClipboard;
      Result := SetClipboardData(DosyaListesi, Bellek) <> 0;
    end;
    if not Result then GlobalFree(Bellek);
  finally
    CloseClipboard;
  end;
end;

procedure DurumuGoster;
begin
  if BaslangicAcik then
  begin
    DurumYazisi.Font.Color := clGreen;
    DurumYazisi.Caption := CustomMessage('BaslangicTamam');
    WizardForm.NextButton.Caption := SetupMessage(msgButtonNext);
    // Kullanıcı ayarı sonradan kapatırsa bir sonraki güncelleme yeniden açmasın.
    RegWriteStringValue(HKA, KaldirmaAnahtari, EklendiKaydi, '1');
  end
  else
  begin
    DurumYazisi.Font.Color := clWindowText;
    if YapistirmaBekleniyor then
      DurumYazisi.Caption := CustomMessage('Bekleniyor')
    else
      DurumYazisi.Caption := '';
    WizardForm.NextButton.Caption := CustomMessage('SimdiDegil');
    if YapistirmaBekleniyor and BaskaHesap then
    begin
      // Kurulum başka bir yönetici hesabıyla çalışıyor; kullanıcının klasörünü göremez.
      DurumYazisi.Caption := CustomMessage('YapistirSonraki');
      WizardForm.NextButton.Caption := SetupMessage(msgButtonNext);
    end;
  end;
end;

procedure DenetimSayaciCaldi(Pencere, Mesaj, Kimlik, Zaman: LongWord);
begin
  if WizardForm.CurPageID <> ElleSayfasi.ID then Exit;
  if YapistirmaBekleniyor and BaslangicAcik then
  begin
    YapistirmaBekleniyor := False;
    DurumuGoster;
  end;
end;

procedure BaslangicaEkleTiklandi(Sender: TObject);
var
  Kod: Integer;
begin
  // Engel geçici olabilir ya da bu arada kaldırılmış olabilir: elle ekletmeden önce bir kez daha denenir.
  BaslangiciEkle;
  if BaslangicAcik then
  begin
    DurumuGoster;
    Exit;
  end;
  if not DosyayiPanoyaKoy(HazirKisayol) then
  begin
    // Pano kullanılamıyorsa kullanıcı kısayolu bu klasörden kendisi kopyalar.
    MsgBox(CustomMessage('PanoOlmadi'),
      mbInformation, MB_OK);
    ShellExecAsOriginalUser('open', ExtractFileDir(HazirKisayol), '', '', SW_SHOWNORMAL, ewNoWait, Kod);
  end;
  YapistirmaBekleniyor := True;
  if DenetimSayaci = 0 then
    DenetimSayaci := SetTimer(0, 0, 500, CreateCallback(@DenetimSayaciCaldi));
  DurumuGoster;
  if not BaskaHesap then ForceDirectories(ExtractFileDir(KisiselKisayol));
  ShellExecAsOriginalUser('open', 'shell:startup', '', '', SW_SHOWNORMAL, ewNoWait, Kod);
end;

// Kurulumu başlatan kullanıcının kendi adına çalıştırır; standart kurulumda yönetici izni başka bir hesaptan gelmiş olabilir.
function KullaniciOlarak(const Dosya, Parametreler: String): Boolean;
var
  Kod: Integer;
begin
  Result := ExecAsOriginalUser(Dosya, Parametreler, '', SW_HIDE, ewWaitUntilTerminated, Kod) and (Kod = 0);
end;

function Guncelleme: Boolean;
begin
  Result := ExpandConstant('{param:GUNCELLEME|0}') = '1';
end;

procedure NotumunKapanmasiniBekle;
var
  Isaret: LongWord;
  Sayac: Integer;
begin
  Isaret := OpenEvent(2, False, HazirIsareti);   // EVENT_MODIFY_STATE
  if Isaret = 0 then Exit;
  SetEvent(Isaret);
  CloseHandle(Isaret);
  NotumKapandi := True;
  // Kapanmazsa Inno Setup'ın kendi "Notum çalışıyor" uyarısı çıkar.
  for Sayac := 1 to 150 do
  begin
    if not CheckForMutexes(NotumKilidi) then Exit;
    Sleep(200);
  end;
end;

function InitializeSetup: Boolean;
var
  Eklendi: String;
begin
  Result := True;
  if not IsAdminInstallMode then
  begin
    // İkinci bir kopya oluşmasın: standart kurulum, kurulu olduğu türle güncellenir.
    if RegKeyExists(HKLM64, KaldirmaAnahtari) then
    begin
      SuppressibleMsgBox(CustomMessage('ZatenKurulu'), mbInformation, MB_OK, IDOK);
      Result := False;
    end
    else if Guncelleme then NotumunKapanmasiniBekle;
    Exit;
  end;

  BaskaHesap := not KullaniciOlarak(ExpandConstant('{cmd}'),
    '/c if /i "%APPDATA%"=="' + ExpandConstant('{userappdata}') + '" (exit 0) else (exit 1)');
  if Guncelleme then NotumunKapanmasiniBekle;
  if WizardSilent then Exit;
  if not KullaniciOlarak(ExpandConstant('{sys}\reg.exe'), 'query "HKCU\' + KaldirmaAnahtari + '" /v UninstallString') then Exit;
  case TaskDialogMsgBox(CustomMessage('EskiBaslik'),
      CustomMessage('EskiSoru'), mbConfirmation, MB_YESNOCANCEL, [
       CustomMessage('EskiKaldir') + #10 + CustomMessage('EskiKaldirAciklama'),
       CustomMessage('IkisiKalsin') + #10 + CustomMessage('IkisiKalsinAciklama')], 0) of
    IDYES:
      begin
        EskiVar := True;
        EskiBaslangicKapali := not BaskaHesap and RegQueryStringValue(HKCU, KaldirmaAnahtari, EklendiKaydi, Eklendi)
          and (Eklendi = '1') and not FileExists(KisiselKisayol) and not RegValueExists(HKCU, CalistirAnahtari, 'Notum');
      end;
    IDCANCEL: Result := False;
  end;
end;

// Yeni kopya eskisinin klasörüne kurulursa eskisi kaldırılırken yenisi de silinirdi.
function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := (CurPageID <> wpSelectDir) or not EskiVar or RegKeyExists(HKLM64, KaldirmaAnahtari)
    or not FileExists(AddBackslash(WizardDirValue) + 'unins000.exe');
  if not Result then
    MsgBox(CustomMessage('KlasorDolu'), mbError, MB_OK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Kaldirici: String;
begin
  if CurStep = ssPostInstall then Kuruldu := True;
  if (CurStep <> ssPostInstall) or not EskiVar then Exit;
  // Eski kopya kullanıcınındır: yönetici olarak değil, kullanıcının kendisi olarak kaldırılır.
  if BaskaHesap then
    // Kullanıcının kayıt defteri buradan okunamaz; kaldırıcının yolunu onun adına çalışan komut bulur.
    EskiKaldirildi := KullaniciOlarak(ExpandConstant('{cmd}'), ExpandConstant('/c for /f "tokens=2,*" %a in (''{sys}\reg.exe query "HKCU\') + KaldirmaAnahtari
      + ExpandConstant('" /v UninstallString ^| {sys}\find.exe "REG_SZ"'') do @%b /VERYSILENT /SUPPRESSMSGBOXES /NORESTART'))
  else
    EskiKaldirildi := RegQueryStringValue(HKCU, KaldirmaAnahtari, 'UninstallString', Kaldirici)
      and KullaniciOlarak(RemoveQuotes(Kaldirici), '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART');
  if not EskiKaldirildi then
    MsgBox(CustomMessage('EskiKalmis'), mbInformation, MB_OK);
end;

procedure InitializeWizard;
var
  Yazi: TNewStaticText;
  Dugme: TNewButton;
begin
  ElleSayfasi := CreateCustomPage(wpInfoAfter, CustomMessage('ElleBaslik'),
    CustomMessage('ElleAltBaslik'));
  Yazi := TNewStaticText.Create(ElleSayfasi);
  Yazi.Parent := ElleSayfasi.Surface;
  Yazi.AutoSize := False;
  Yazi.WordWrap := True;
  Yazi.Width := ElleSayfasi.SurfaceWidth;
  Yazi.Height := ScaleY(112);
  Yazi.Caption := CustomMessage('ElleYazi');
  Dugme := TNewButton.Create(ElleSayfasi);
  Dugme.Parent := ElleSayfasi.Surface;
  Dugme.Top := ScaleY(124);
  Dugme.Width := ScaleX(180);
  Dugme.Height := ScaleY(30);
  Dugme.Caption := CustomMessage('BaslangicaEkle');
  Dugme.OnClick := @BaslangicaEkleTiklandi;
  DurumYazisi := TNewStaticText.Create(ElleSayfasi);
  DurumYazisi.Parent := ElleSayfasi.Surface;
  DurumYazisi.Top := ScaleY(168);
end;

procedure DeinitializeSetup;
var
  Klasor: String;
  Kod: Integer;
begin
  if NotumKapandi and not Kuruldu and RegQueryStringValue(HKA, KaldirmaAnahtari, 'InstallLocation', Klasor) then
    ExecAsOriginalUser(AddBackslash(Klasor) + 'Notum.exe', '', '', SW_SHOWNORMAL, ewNoWait, Kod);
  if DenetimSayaci <> 0 then KillTimer(0, DenetimSayaci);
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = ElleSayfasi.ID) and (BaslangicAcik or not WizardIsTaskSelected('baslangic'));
end;

// Güncellemede kutunun durumu: bu seçeneği içermeyen 1.0.0'dan gelenlerde işaretli (Inno Setup yeni görevleri
// kendiliğinden işaretlemez), ayarı sonradan kapatmış olanlarda boş, diğerlerinde önceki kurulumdaki seçimle aynı.
procedure BaslangicGoreviniAyarla;
var
  Onceki: String;
begin
  if GorevAyarlandi then Exit;
  GorevAyarlandi := True;
  if ExpandConstant('{param:TASKS|}{param:MERGETASKS|}') <> '' then Exit;
  if EskiBaslangicKapali then
  begin
    WizardSelectTasks('!baslangic');
    Exit;
  end;
  Onceki := GetPreviousData('BaslangicEklendi', '');
  if (Onceki = '') or BaslangicAcik then
    WizardSelectTasks('baslangic')
  else if Onceki = '1' then
    WizardSelectTasks('!baslangic');
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpSelectTasks then BaslangicGoreviniAyarla;
  if CurPageID = ElleSayfasi.ID then DurumuGoster;
end;

// Sessiz kurulumda görev sayfası hiç açılmaz; ayar burada yapılır.
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  BaslangicGoreviniAyarla;
  Result := '';
end;

// Dosyalar ve kısayollar yerleştirildikten sonra çalışır; sonuç bir sonraki güncelleme için saklanır.
procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  if WizardIsTaskSelected('baslangic') then BaslangiciEkle else BaslangiciKaldir;
  if BaslangicAcik then
    SetPreviousData(PreviousDataKey, 'BaslangicEklendi', '1')
  else
    SetPreviousData(PreviousDataKey, 'BaslangicEklendi', '0');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    BaslangiciKaldir;
    RegDeleteValue(HKA, OnayAnahtari + '\StartupFolder', 'Notum.lnk');
    RegDeleteValue(HKA, OnayAnahtari + '\Run', 'Notum');
    RegDeleteValue(HKCU, OnayAnahtari + '\StartupFolder', 'Notum.lnk');
    RegDeleteValue(HKCU, OnayAnahtari + '\Run', 'Notum');
    RegDeleteValue(HKCU, UygulamaAnahtari, KapatmaKaydi);
    RegDeleteKeyIfEmpty(HKCU, UygulamaAnahtari);
  end;
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent
     and FileExists(ExpandConstant('{localappdata}\Notum\notum.db')) then
    MsgBox(CustomMessage('NotlarDuruyor') + #13#10 + ExpandConstant('{localappdata}\Notum'), mbInformation, MB_OK);
end;
