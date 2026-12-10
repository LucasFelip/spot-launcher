<#
 Instala o Spot a partir dos arquivos baixados da release (Spot.msix + Spot.cer na mesma pasta).
 Precisa de PowerShell como Administrador: o certificado vai para "Pessoas Confiaveis" deste computador.
#>
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$msix = Join-Path $here "Spot.msix"
$cer = Join-Path $here "Spot.cer"
foreach ($f in $msix, $cer) { if (-not (Test-Path $f)) { throw "Arquivo nao encontrado: $f" } }

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { throw "Execute este script no PowerShell como Administrador." }

$c = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 $cer
Write-Host "Certificado: $($c.Subject)  (impressao digital $($c.Thumbprint))"
Import-Certificate -FilePath $cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
Add-AppxPackage -Path $msix -ForceUpdateFromAnyVersion
Write-Host "Spot instalado. Procure por 'Spot' no menu Iniciar."
