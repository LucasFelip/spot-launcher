<#
 Publica o Spot (x64, autocontido, ReadyToRun) e empacota em MSIX.
   .\build-msix.ps1                         -> gera Spot.msix SEM assinatura (nao instala; serve para validar o manifesto)
   .\build-msix.ps1 -Pfx cert\spot.pfx      -> assina (pede a senha) e gera o MSIX instalavel
 Atualizacoes: publique Spot.msix + Spot.appinstaller numa pasta (OneDrive pessoal ou release privada) e use -AppInstallerUri.
#>
param(
    [string]$Pfx,
    [string]$Version = "1.0.0.0",
    [string]$AppInstallerUri,
    [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$stage = Join-Path $PSScriptRoot "stage"
$out = Join-Path $PSScriptRoot "out"
Remove-Item $stage, $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $stage, $out | Out-Null

# 1) publicar
dotnet publish "$root\src\Spot.App\Spot.App.csproj" -c $Configuration -r win-x64 -p:Platform=x64 `
    --self-contained true -p:PublishReadyToRun=true -o $stage
if ($LASTEXITCODE -ne 0) { throw "dotnet publish falhou" }

# 1b) pacote MSIX carrega os recursos de resources.pri (o build sem pacote gera Spot.pri)
Copy-Item "$stage\Spot.pri" "$stage\resources.pri" -Force

# 2) manifesto (com a versao pedida) e icones
(Get-Content "$PSScriptRoot\AppxManifest.xml" -Raw) -replace 'Version="1\.0\.0\.0"', "Version=`"$Version`"" |
    Set-Content "$stage\AppxManifest.xml" -Encoding utf8
New-Item -ItemType Directory -Force "$stage\Assets" | Out-Null
Add-Type -AssemblyName System.Drawing
foreach ($a in @(@("StoreLogo", 50), @("Square44x44Logo", 44), @("Square150x150Logo", 150))) {
    $size = $a[1]
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = "AntiAlias"; $g.TextRenderingHint = "AntiAliasGridFit"
    $g.Clear([System.Drawing.Color]::FromArgb(255, 0, 103, 192))
    $font = New-Object System.Drawing.Font("Segoe UI Variable Display", [single]($size * 0.55), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $fmt = New-Object System.Drawing.StringFormat; $fmt.Alignment = "Center"; $fmt.LineAlignment = "Center"
    $g.DrawString("S", $font, [System.Drawing.Brushes]::White, (New-Object System.Drawing.RectangleF 0, 0, $size, $size), $fmt)
    $bmp.Save("$stage\Assets\$($a[0]).png", [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
}

# 3) makeappx / signtool vem do pacote Microsoft.Windows.SDK.BuildTools (ja restaurado pelo projeto)
$tools = Get-ChildItem "$env:USERPROFILE\.nuget\packages\microsoft.windows.sdk.buildtools" -Recurse -Filter makeappx.exe |
    Where-Object { $_.FullName -match "\\x64\\" } | Sort-Object FullName -Descending | Select-Object -First 1
if (-not $tools) { throw "makeappx.exe nao encontrado (restaure o projeto Spot.App primeiro)." }
$msix = Join-Path $out "Spot.msix"
& $tools.FullName pack /d $stage /p $msix /o
if ($LASTEXITCODE -ne 0) { throw "makeappx falhou" }

if ($Pfx) {
    $signtool = Join-Path $tools.DirectoryName "signtool.exe"
    $plain = $env:SPOT_PFX_PWD
    if (-not $plain) { $pwd = Read-Host "Senha do .pfx" -AsSecureString; $plain = [System.Net.NetworkCredential]::new("", $pwd).Password }
    & $signtool sign /fd SHA256 /f $Pfx /p $plain $msix
    if ($LASTEXITCODE -ne 0) { throw "signtool falhou" }
    Write-Host "Assinado: $msix"
} else {
    Write-Host "Pacote SEM assinatura: $msix (nao instala ate ser assinado)."
}

# 4) .appinstaller para atualizacoes automaticas
if ($AppInstallerUri) {
    $ai = @"
<?xml version="1.0" encoding="utf-8"?>
<AppInstaller xmlns="http://schemas.microsoft.com/appx/appinstaller/2018" Version="$Version" Uri="$AppInstallerUri/Spot.appinstaller">
  <MainPackage Name="Spot.Launcher" Publisher="CN=Spot Dev" Version="$Version" ProcessorArchitecture="x64" Uri="$AppInstallerUri/Spot.msix" />
  <UpdateSettings><OnLaunch HoursBetweenUpdateChecks="12" /></UpdateSettings>
</AppInstaller>
"@
    $ai | Set-Content (Join-Path $out "Spot.appinstaller") -Encoding utf8
    Write-Host "Gerado Spot.appinstaller apontando para $AppInstallerUri"
}
