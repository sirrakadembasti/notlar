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
AppPublisher=Notum
VersionInfoVersion={#Surum}
; Yönetici izni istemez; yalnızca bu kullanıcı için kurar.
PrivilegesRequired=lowest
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

[Code]
// Windows ile başlatma yönetici izni istemez. Önce hazır kısayol kullanıcının Başlangıç klasörüne kopyalanır;
// olmazsa kullanıcının kendi Run kaydı denenir. Kurumun güvenlik yazılımı ikisini de reddederse engel aşılmaya
// çalışılmaz: kısayol panoya konur, kullanıcı onu açılan Başlangıç klasörüne kendi eliyle yapıştırır. Adlar AutoStartService.cs ile aynı olmalıdır.
const
  CalistirAnahtari = 'Software\Microsoft\Windows\CurrentVersion\Run';
  OnayAnahtari = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved';
  KaldirmaAnahtari = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#StringChange(SetupSetting("AppId"), "{{", "{")}_is1';
  DosyaListesi = 15;       // CF_HDROP: Dosya Gezgini'nde Ctrl+C ile aynı biçim
  TasinabilirBellek = 2;   // GMEM_MOVEABLE

var
  GorevAyarlandi: Boolean;
  ElleSayfasi: TWizardPage;
  DurumYazisi: TNewStaticText;
  DenetimSayaci: LongWord;
  YapistirmaBekleniyor: Boolean;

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

function BaslangicKisayolu: String;
begin
  Result := ExpandConstant('{userstartup}\Notum.lnk');
end;

function HazirKisayol: String;
begin
  Result := ExpandConstant('{app}\Baslangic\Notum.lnk');
end;

function BaslangicAcik: Boolean;
begin
  Result := FileExists(BaslangicKisayolu) or RegValueExists(HKCU, CalistirAnahtari, 'Notum');
end;

procedure BaslangiciKaldir;
begin
  DeleteFile(BaslangicKisayolu);
  RegDeleteValue(HKCU, CalistirAnahtari, 'Notum');
end;

procedure BaslangiciEkle;
begin
  // Kısayol zaten varsa dokunulmaz: güvenlik yazılımı yenisini eklemeyi reddedebilir.
  if FileExists(BaslangicKisayolu) then Exit;
  if FileCopy(HazirKisayol, BaslangicKisayolu, False) then
    RegDeleteValue(HKCU, CalistirAnahtari, 'Notum')
  else
  begin
    Log('Başlangıç klasörüne kopyalanamadı; Run kaydı deneniyor.');
    if not RegWriteStringValue(HKCU, CalistirAnahtari, 'Notum', '"' + ExpandConstant('{app}\Notum.exe') + '" --baslangic') then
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
    RegWriteStringValue(HKCU, KaldirmaAnahtari, 'Inno Setup CodeFile: BaslangicEklendi', '1');
  end
  else
  begin
    DurumYazisi.Font.Color := clWindowText;
    if YapistirmaBekleniyor then
      DurumYazisi.Caption := 'Bekleniyor: açılan klasörde boş bir yere tıklayıp Ctrl+V''ye basın.'
    else
      DurumYazisi.Caption := '';
    WizardForm.NextButton.Caption := 'Şimdi değil';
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
  if not DosyayiPanoyaKoy(HazirKisayol) then
  begin
    // Pano kullanılamıyorsa kullanıcı kısayolu bu klasörden kendisi kopyalar.
    MsgBox('Kısayol panoya kopyalanamadı. Açılacak ilk klasördeki Notum kısayolunu Ctrl+C ile kopyalayıp ikinci klasöre Ctrl+V ile yapıştırın.',
      mbInformation, MB_OK);
    ShellExec('open', ExtractFileDir(HazirKisayol), '', '', SW_SHOWNORMAL, ewNoWait, Kod);
  end;
  YapistirmaBekleniyor := True;
  if DenetimSayaci = 0 then
    DenetimSayaci := SetTimer(0, 0, 500, CreateCallback(@DenetimSayaciCaldi));
  DurumuGoster;
  ForceDirectories(ExtractFileDir(BaslangicKisayolu));
  ShellExec('open', ExtractFileDir(BaslangicKisayolu), '', '', SW_SHOWNORMAL, ewNoWait, Kod);
end;

procedure InitializeWizard;
var
  Yazi: TNewStaticText;
  Dugme: TNewButton;
begin
  ElleSayfasi := CreateCustomPage(wpInfoAfter, 'Son bir adım: Windows ile başlatma',
    'Notum kuruldu. Bu bilgisayarın güvenlik ayarları son adımı sizin yapmanızı istiyor.');
  Yazi := TNewStaticText.Create(ElleSayfasi);
  Yazi.Parent := ElleSayfasi.Surface;
  Yazi.AutoSize := False;
  Yazi.WordWrap := True;
  Yazi.Width := ElleSayfasi.SurfaceWidth;
  Yazi.Height := ScaleY(40);
  Yazi.Caption := 'Aşağıdaki düğmeye basın, açılan klasörde Ctrl+V''ye basın. Hepsi bu kadar.' + #13#10
    + 'Bunu daha sonra Notum''un Ayarlar penceresinden de yapabilirsiniz.';
  Dugme := TNewButton.Create(ElleSayfasi);
  Dugme.Parent := ElleSayfasi.Surface;
  Dugme.Top := ScaleY(52);
  Dugme.Width := ScaleX(180);
  Dugme.Height := ScaleY(30);
  Dugme.Caption := 'Başlangıca ekle';
  Dugme.OnClick := @BaslangicaEkleTiklandi;
  DurumYazisi := TNewStaticText.Create(ElleSayfasi);
  DurumYazisi.Parent := ElleSayfasi.Surface;
  DurumYazisi.Top := ScaleY(96);
end;

procedure DeinitializeSetup;
begin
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
    RegDeleteValue(HKCU, OnayAnahtari + '\StartupFolder', 'Notum.lnk');
    RegDeleteValue(HKCU, OnayAnahtari + '\Run', 'Notum');
  end;
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent
     and FileExists(ExpandConstant('{localappdata}\Notum\notum.db')) then
    MsgBox('Notlarınız silinmedi. Notum''u yeniden kurarsanız kaldığınız yerden devam edersiniz.' + #13#10#13#10
      + 'Notların bulunduğu klasör:' + #13#10 + ExpandConstant('{localappdata}\Notum'), mbInformation, MB_OK);
end;
