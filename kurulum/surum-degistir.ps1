<#
  Uygulamanın sürümünü değiştirir ve SURUMLER.md dosyasına yeni bir başlık açar.
  Kullanım:  powershell -ExecutionPolicy Bypass -File kurulum\surum-degistir.ps1 1.4.0
#>
[CmdletBinding()]
param([Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$YeniSurum)

$ErrorActionPreference = 'Stop'
$kok = Split-Path -Parent $PSScriptRoot
$utf8 = New-Object System.Text.UTF8Encoding($false)

$ayarDosyasi = Join-Path $kok 'Directory.Build.props'
$ayar = [IO.File]::ReadAllText($ayarDosyasi)
$eski = [regex]::Match($ayar, '<Version>(\d+\.\d+\.\d+)</Version>').Groups[1].Value
if (-not $eski) { throw 'Directory.Build.props içinde sürüm bulunamadı.' }
if ([version]$YeniSurum -le [version]$eski) { throw "Yeni sürüm $eski sürümünden büyük olmalı." }

$notDosyasi = Join-Path $kok 'SURUMLER.md'
$notlar = [IO.File]::ReadAllText($notDosyasi)
$ilkBaslik = $notlar.IndexOf('## ')
if ($ilkBaslik -lt 0) { throw 'SURUMLER.md içinde sürüm başlığı bulunamadı.' }
$baslik = "## $YeniSurum - $(Get-Date -Format 'dd.MM.yyyy')`n`n- `n`n"

[IO.File]::WriteAllText($ayarDosyasi, $ayar.Replace("<Version>$eski</Version>", "<Version>$YeniSurum</Version>"), $utf8)
[IO.File]::WriteAllText($notDosyasi, $notlar.Insert($ilkBaslik, $baslik), $utf8)
Write-Host "Sürüm $eski -> $YeniSurum. Yenilikleri SURUMLER.md dosyasına yazın, sonra kurulum-olustur.ps1 betiğini çalıştırın."
