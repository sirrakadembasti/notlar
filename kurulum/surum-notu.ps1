<#
  Bir sürümün SURUMLER.md içindeki notlarını yazar; GitHub yayın sayfası bu metni kullanır.
  Kullanım:  powershell -ExecutionPolicy Bypass -File kurulum\surum-notu.ps1 1.5.0
#>
[CmdletBinding()]
param([Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Surum)

$ErrorActionPreference = 'Stop'
$notlar = [IO.File]::ReadAllText((Join-Path (Split-Path -Parent $PSScriptRoot) 'SURUMLER.md')) -replace "`r", ''
$eslesme = [regex]::Match($notlar, "(?ms)^## $([regex]::Escape($Surum)) .*?\n(.*?)(?=^## |\z)")
$metin = $eslesme.Groups[1].Value.Trim()
if ($metin.Trim('-', ' ', "`n") -eq '') { throw "SURUMLER.md içinde $Surum sürümünün notu yok." }
$metin
