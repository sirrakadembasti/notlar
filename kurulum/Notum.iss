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

[Files]
Source: "{#YayinKlasoru}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Notum"; Filename: "{app}\Notum.exe"
Name: "{autodesktop}\Notum"; Filename: "{app}\Notum.exe"; Tasks: masaustu

[Run]
Filename: "{app}\Notum.exe"; Description: "Notum'u şimdi aç"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent
     and FileExists(ExpandConstant('{localappdata}\Notum\notum.db')) then
    MsgBox('Notlarınız silinmedi. Notum''u yeniden kurarsanız kaldığınız yerden devam edersiniz.' + #13#10#13#10
      + 'Notların bulunduğu klasör:' + #13#10 + ExpandConstant('{localappdata}\Notum'), mbInformation, MB_OK);
end;
