<#
 Cria um certificado autoassinado de CODIGO para assinar o MSIX do Spot (uso pessoal) e o exporta.
 ATENCAO: confiar no certificado altera a maquina. Rode so se concordar:
   -Trust  importa o .cer em "Pessoas Confiáveis" do computador (exige PowerShell como Administrador).
 O Subject precisa ser igual ao Publisher do AppxManifest.xml.
#>
param(
    [string]$Subject = "CN=Spot Dev",
    [string]$OutDir = (Join-Path $PSScriptRoot "cert"),
    [switch]$Trust
)
$ErrorActionPreference = "Stop"
New-Item -ItemType Directory -Force $OutDir | Out-Null

$cert = New-SelfSignedCertificate -Type Custom -Subject $Subject -KeyUsage DigitalSignature `
    -FriendlyName "Spot (assinatura de codigo, uso pessoal)" -CertStoreLocation "Cert:\CurrentUser\My" `
    -NotAfter (Get-Date).AddYears(3) `
    -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")

$pwd = Read-Host "Senha para o .pfx" -AsSecureString
Export-PfxCertificate -Cert $cert -FilePath (Join-Path $OutDir "spot.pfx") -Password $pwd | Out-Null
Export-Certificate    -Cert $cert -FilePath (Join-Path $OutDir "spot.cer") | Out-Null
Write-Host "Gerado em $OutDir (spot.pfx = chave privada: NAO versionar; spot.cer = publico)."

if ($Trust) {
    Import-Certificate -FilePath (Join-Path $OutDir "spot.cer") -CertStoreLocation "Cert:\LocalMachine\TrustedPeople" | Out-Null
    Write-Host "Certificado marcado como confiavel neste computador."
} else {
    Write-Host "Para instalar o MSIX, confie no certificado (Administrador): .\new-dev-cert.ps1 -Trust  ou  Import-Certificate ... -CertStoreLocation Cert:\LocalMachine\TrustedPeople"
}
