<#
  Notum kurulum dosyasını oluşturur: dagitim\Notum-Kurulum-<sürüm>.exe
  Kullanım:  powershell -ExecutionPolicy Bypass -File kurulum\kurulum-olustur.ps1
  Gerekenler: .NET 9 SDK ve Inno Setup 6
#>
[CmdletBinding()]
param([string]$InnoDerleyici)

$ErrorActionPreference = 'Stop'
$kok = Split-Path -Parent $PSScriptRoot
$dagitim = Join-Path $kok 'dagitim'
$gecici = Join-Path $dagitim 'gecici'

# Kurulumun içine konan .NET sürümü. Yeni bir 9.0 güvenlik güncellemesi çıkınca yalnızca burayı değiştirin.
$dotnetSurumu = '9.0.23'

$surum = ([xml](Get-Content (Join-Path $kok 'Directory.Build.props') -Raw -Encoding UTF8)).Project.PropertyGroup.Version
if ($surum -notmatch '^\d+\.\d+\.\d+$') { throw "Directory.Build.props içindeki sürüm geçersiz: '$surum'" }

if (-not $InnoDerleyici) {
    $InnoDerleyici = @("${env:ProgramFiles(x86)}", $env:ProgramFiles, "$env:LOCALAPPDATA\Programs") |
        ForEach-Object { Join-Path $_ 'Inno Setup 6\ISCC.exe' } |
        Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $InnoDerleyici) { throw 'Inno Setup 6 bulunamadı. https://jrsoftware.org/inno-setup/downloads adresinden kurun.' }

if (Test-Path $gecici) { Remove-Item $gecici -Recurse -Force }
New-Item -ItemType Directory -Force $gecici | Out-Null
$yayin = Join-Path $gecici 'yayin'

Write-Host "Notum $surum yayımlanıyor (.NET $dotnetSurumu dahil)..."
# --artifacts-path, projenin kendi bin ve obj klasörlerine dokunulmamasını sağlar.
dotnet publish (Join-Path $kok 'src\Notum.App\Notum.App.csproj') -c Release -r win-x64 --self-contained true `
    "-p:RuntimeFrameworkVersion=$dotnetSurumu" -p:SatelliteResourceLanguages=tr -p:WarningsNotAsErrors=NU1900 -warnaserror `
    --artifacts-path (Join-Path $gecici 'derleme') -o $yayin --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Yayımlama başarısız oldu.' }

# Kurulumla birlikte dağıtılan bileşenlerin lisansları.
$lisanslar = New-Item -ItemType Directory -Force (Join-Path $yayin 'Lisanslar')
Copy-Item (Join-Path $kok 'LICENSE') (Join-Path $lisanslar 'Notum.txt')
Copy-Item (Join-Path $kok 'UCUNCU-TARAF-LISANSLARI.txt') $lisanslar
$paketler = ((dotnet nuget locals global-packages --list) -replace '^[^:]+:\s*', '').Trim()
$netPaketi = Join-Path $paketler "microsoft.netcore.app.runtime.win-x64\$dotnetSurumu"
Copy-Item (Join-Path $netPaketi 'LICENSE.TXT') (Join-Path $lisanslar 'NET.txt')
Copy-Item (Join-Path $netPaketi 'THIRD-PARTY-NOTICES.TXT') (Join-Path $lisanslar 'NET-bildirimler.txt')

Write-Host 'Kurulum dosyası hazırlanıyor...'
& $InnoDerleyici /Qp "/DSurum=$surum" "/DYayinKlasoru=$yayin" "/DCiktiKlasoru=$dagitim" (Join-Path $PSScriptRoot 'Notum.iss')
if ($LASTEXITCODE -ne 0) { throw 'Kurulum dosyası oluşturulamadı.' }

Remove-Item $gecici -Recurse -Force
$dosya = Get-Item (Join-Path $dagitim "Notum-Kurulum-$surum.exe")
Write-Host ("Hazır: {0} ({1:N1} MB)" -f $dosya.FullName, ($dosya.Length / 1MB))
Write-Host ("SHA-256: {0}" -f (Get-FileHash $dosya.FullName -Algorithm SHA256).Hash)
