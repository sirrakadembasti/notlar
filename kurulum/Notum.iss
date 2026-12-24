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

[Languages]
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"

[Messages]
PrivilegesRequiredOverrideTitle=Notum - Kurulum türü
PrivilegesRequiredOverrideInstruction=Notum nasıl kurulsun?
PrivilegesRequiredOverrideText1=Notlarınız iki seçenekte de yalnızca sizin hesabınızda saklanır. Seçiminiz sonraki güncellemelerde de kullanılır.
PrivilegesRequiredOverrideAllUsersRecommended=&Standart kurulum (önerilir)%nProgram Files klasörüne kurulur, bu bilgisayardaki herkes kullanabilir. Yönetici izni gerekir.
PrivilegesRequiredOverrideCurrentUser=&Yalnızca benim için%nKullanıcı klasörünüze kurulur. Yönetici izni gerekmez; kurum bilgisayarları ve kısıtlı hesaplar için uygundur.
SetupAppRunningError=Notum şu anda çalışıyor.%n%nPencereyi kapatmak yetmeyebilir: görev çubuğunun sağındaki Notum simgesine sağ tıklayıp Çıkış'ı seçin. Sonra devam etmek için Tamam'ı seçin.
UninstallAppRunningError=Notum şu anda çalışıyor.%n%nPencereyi kapatmak yetmeyebilir: görev çubuğunun sağındaki Notum simgesine sağ tıklayıp Çıkış'ı seçin. Sonra devam etmek için Tamam'ı seçin.

[Tasks]
Name: "masaustu"; Description: "Masaüstüne kısayol ekle"
Name: "baslangic"; Description: "Windows açıldığında Notum'u başlat"

[Files]
Source: "{#YayinKlasoru}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Notum"; Filename: "{app}\Notum.exe"
Name: "{autodesktop}\Notum"; Filename: "{app}\Notum.exe"; Tasks: masaustu

; Başlangıç klasörüne kopyalanacak hazır kısayol. Uygulama da (AutoStartService.cs) bunu kullanır.
Name: "{app}\Baslangic\Notum"; Filename: "{app}\Notum.exe"; Parameters: "--baslangic"; WorkingDir: "{app}"

[Run]
Filename: "{app}\Notum.exe"; Description: "Notum'u şimdi aç"; Flags: nowait postinstall skipifsilent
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
    DurumYazisi.Caption := 'Tamam, Notum Windows ile birlikte açılacak.';
    WizardForm.NextButton.Caption := SetupMessage(msgButtonNext);
    // Kullanıcı ayarı sonradan kapatırsa bir sonraki güncelleme yeniden açmasın.
    RegWriteStringValue(HKA, KaldirmaAnahtari, EklendiKaydi, '1');
  end
  else
  begin
    DurumYazisi.Font.Color := clWindowText;
    if YapistirmaBekleniyor then
      DurumYazisi.Caption := 'Bekleniyor: açılan klasörde boş bir yere tıklayıp Ctrl+V''ye basın.'
    else
      DurumYazisi.Caption := '';
    WizardForm.NextButton.Caption := 'Şimdi değil';
    if YapistirmaBekleniyor and BaskaHesap then
    begin
      // Kurulum başka bir yönetici hesabıyla çalışıyor; kullanıcının klasörünü göremez.
      DurumYazisi.Caption := 'Açılan klasörde Ctrl+V''ye bastıktan sonra Sonraki''yi seçin.';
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
    MsgBox('Kısayol panoya kopyalanamadı. Açılacak ilk klasördeki Notum kısayolunu Ctrl+C ile kopyalayıp ikinci klasöre Ctrl+V ile yapıştırın.',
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
      SuppressibleMsgBox('Notum bu bilgisayarda standart kurulumla zaten kurulu; Başlat menüsünden açabilirsiniz.' + #13#10#13#10
        + 'Güncellemek için kurulumu yeniden açın; tür sorulursa "Standart kurulum" seçeneğini seçin.', mbInformation, MB_OK, IDOK);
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
  case TaskDialogMsgBox('Notum kullanıcı klasörünüzde de kurulu',
      'Standart kurulum yeni bir kopya kurar. Eskisi ne yapılsın? Notlarınız iki seçenekte de korunur.', mbConfirmation, MB_YESNOCANCEL, [
       'Eski kopyayı kaldır (önerilir)' + #10 + 'Yeni kopya kurulduktan sonra kullanıcı klasörünüzdeki kopya kaldırılır.',
       'İkisi de kalsın' + #10 + 'Bilgisayarda iki Notum olur; ikisi de aynı notları açar.'], 0) of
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
    MsgBox('Bu klasörde kaldırılacak eski kopya var. Lütfen başka bir klasör seçin.', mbError, MB_OK);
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
    MsgBox('Notum kuruldu, ancak kullanıcı klasörünüzdeki eski kopya kaldırılamadı.' + #13#10#13#10
      + 'Windows Ayarlar > Uygulamalar bölümünden kaldırabilirsiniz. Notlarınız silinmez.', mbInformation, MB_OK);
end;

procedure InitializeWizard;
var
  Yazi: TNewStaticText;
  Dugme: TNewButton;
begin
  ElleSayfasi := CreateCustomPage(wpInfoAfter, 'Windows ile başlatma kısayolu oluşturulamadı',
    'Notum kuruldu, ancak Windows ile başlatma kısayolu otomatik oluşturulamadı.');
  Yazi := TNewStaticText.Create(ElleSayfasi);
  Yazi.Parent := ElleSayfasi.Surface;
  Yazi.AutoSize := False;
  Yazi.WordWrap := True;
  Yazi.Width := ElleSayfasi.SurfaceWidth;
  Yazi.Height := ScaleY(112);
  Yazi.Caption := 'Bu bilgisayarın güvenlik ayarları engellemiş olabilir. Kısayolu kendiniz ekleyebilirsiniz:' + #13#10#13#10
    + '1.  Aşağıdaki "Başlangıca ekle" düğmesine basın. Başlangıç klasörü açılır.' + #13#10
    + '2.  Açılan klasörde boş bir yere tıklayıp Ctrl+V''ye basın.' + #13#10
    + '3.  Bu pencereye dönüp Sonraki''yi seçin.' + #13#10#13#10
    + 'Bunu daha sonra Notum''un Ayarlar penceresinden de yapabilirsiniz.';
  Dugme := TNewButton.Create(ElleSayfasi);
  Dugme.Parent := ElleSayfasi.Surface;
  Dugme.Top := ScaleY(124);
  Dugme.Width := ScaleX(180);
  Dugme.Height := ScaleY(30);
  Dugme.Caption := 'Başlangıca ekle';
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
    MsgBox('Notlarınız silinmedi. Notum''u yeniden kurarsanız kaldığınız yerden devam edersiniz.' + #13#10#13#10
      + 'Notların bulunduğu klasör:' + #13#10 + ExpandConstant('{localappdata}\Notum'), mbInformation, MB_OK);
end;
