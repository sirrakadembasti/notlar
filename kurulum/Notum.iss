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
// çalışılmaz: kullanıcıya kısayolu kendi eliyle nasıl ekleyeceği gösterilir. Adlar AutoStartService.cs ile aynı olmalıdır.
const
  CalistirAnahtari = 'Software\Microsoft\Windows\CurrentVersion\Run';
  OnayAnahtari = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved';

var
  GorevAyarlandi: Boolean;
  ElleSayfasi: TWizardPage;
  DurumYazisi: TNewStaticText;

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

procedure DurumuGoster;
begin
  if BaslangicAcik then
  begin
    DurumYazisi.Font.Color := clGreen;
    DurumYazisi.Caption := 'Tamam: Notum, Windows ile birlikte açılacak.';
  end
  else
  begin
    DurumYazisi.Font.Color := clRed;
    DurumYazisi.Caption := 'Kısayol henüz Başlangıç klasöründe değil.';
  end;
end;

procedure KisayoluGoster(Sender: TObject);
var
  Kod: Integer;
begin
  ShellExec('open', ExtractFileDir(HazirKisayol), '', '', SW_SHOWNORMAL, ewNoWait, Kod);
end;

procedure BaslangicKlasorunuAc(Sender: TObject);
var
  Kod: Integer;
begin
  ShellExec('open', ExtractFileDir(BaslangicKisayolu), '', '', SW_SHOWNORMAL, ewNoWait, Kod);
end;

procedure DenetleTiklandi(Sender: TObject);
begin
  DurumuGoster;
end;

function DugmeEkle(const Yazi: String; Ust: Integer; Tiklama: TNotifyEvent): TNewButton;
begin
  Result := TNewButton.Create(ElleSayfasi);
  Result.Parent := ElleSayfasi.Surface;
  Result.Top := Ust;
  Result.Width := ScaleX(230);
  Result.Height := ScaleY(25);
  Result.Caption := Yazi;
  Result.OnClick := Tiklama;
end;

procedure InitializeWizard;
var
  Yazi: TNewStaticText;
begin
  ElleSayfasi := CreateCustomPage(wpInfoAfter, 'Windows ile başlatma',
    'Bu bilgisayarın güvenlik ayarları kurulumun bunu kendisinin yapmasına izin vermedi.');
  Yazi := TNewStaticText.Create(ElleSayfasi);
  Yazi.Parent := ElleSayfasi.Surface;
  Yazi.AutoSize := False;
  Yazi.WordWrap := True;
  Yazi.Width := ElleSayfasi.SurfaceWidth;
  Yazi.Height := ScaleY(92);
  Yazi.Caption := 'Notum kuruldu ve kullanılabilir. Windows ile birlikte açılmasını istiyorsanız:' + #13#10#13#10
    + '1. İlk düğmeyle açılan klasörde Notum kısayolunu seçip Ctrl+C''ye basın.' + #13#10
    + '2. İkinci düğmeyle açılan Başlangıç klasöründe Ctrl+V''ye basın.' + #13#10
    + '3. Denetle düğmesine basın. İstemiyorsanız bu adımı atlayabilirsiniz.';
  DugmeEkle('1. Notum kısayolunu göster', ScaleY(98), @KisayoluGoster);
  DugmeEkle('2. Başlangıç klasörünü aç', ScaleY(128), @BaslangicKlasorunuAc);
  DugmeEkle('3. Denetle', ScaleY(158), @DenetleTiklandi);
  DurumYazisi := TNewStaticText.Create(ElleSayfasi);
  DurumYazisi.Parent := ElleSayfasi.Surface;
  DurumYazisi.Top := ScaleY(194);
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
