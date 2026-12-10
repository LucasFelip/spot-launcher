# Uso pessoal: cria o certificado, guarda a senha gerada em cert\pfx.pwd (ignorado pelo git) e confia no .cer no usuario atual.
$ErrorActionPreference = "Stop"
$dir = Join-Path $PSScriptRoot "cert"; New-Item -ItemType Directory -Force $dir | Out-Null
$cert = New-SelfSignedCertificate -Type Custom -Subject "CN=Spot Dev" -KeyUsage DigitalSignature -FriendlyName "Spot (uso pessoal)" `
  -CertStoreLocation "Cert:\CurrentUser\My" -NotAfter (Get-Date).AddYears(3) `
  -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
$plain = [Convert]::ToBase64String((1..18 | ForEach-Object { Get-Random -Maximum 256 }) -as [byte[]])
Set-Content (Join-Path $dir "pfx.pwd") $plain -NoNewline
Export-PfxCertificate -Cert $cert -FilePath (Join-Path $dir "spot.pfx") -Password (ConvertTo-SecureString $plain -AsPlainText -Force) | Out-Null
Export-Certificate -Cert $cert -FilePath (Join-Path $dir "spot.cer") | Out-Null
Import-Certificate -FilePath (Join-Path $dir "spot.cer") -CertStoreLocation "Cert:\CurrentUser\TrustedPeople" | Out-Null
"ok " + $cert.Thumbprint
