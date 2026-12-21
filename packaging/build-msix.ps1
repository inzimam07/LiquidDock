<#
.SYNOPSIS
  Build the LiquidDock MSIX package for Microsoft Store upload (Windows).

.DESCRIPTION
  Publishes the app self-contained (so Store users need no .NET runtime
  install), stages it with packaging\Package.appxmanifest + Assets\Store,
  and packs it with makeappx.exe from the Windows SDK.

  BEFORE the Store upload: replace the three identity placeholders in
  packaging\Package.appxmanifest with the Partner Center values
  (Product management -> Product identity). Microsoft re-signs the
  package after certification; the .msixupload does not need your own
  code-signing certificate. For LOCAL sideload testing only, sign with
  a self-signed cert whose subject matches Identity/@Publisher:
      .\packaging\build-msix.ps1 -SignForLocalTest

  Alternative (Visual Studio): add a Windows Application Packaging
  Project, reference LiquidDock.csproj, copy this manifest's values into
  its Package.appxmanifest, right-click -> Publish -> Create App
  Packages -> Microsoft Store. That produces the .msixupload directly.

.EXAMPLE
  .\packaging\build-msix.ps1
  # -> packaging\out\LiquidDock_0.5.0.0_x64.msix  (upload this file, or
  #    rename/zip as .msixupload per Partner Center guidance)
#>
param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$SignForLocalTest
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$stage = Join-Path $PSScriptRoot "stage"
$out = Join-Path $PSScriptRoot "out"

if ((Get-Content (Join-Path $PSScriptRoot "Package.appxmanifest") -Raw) -match "PLACEHOLDER") {
    Write-Warning "Manifest still contains PLACEHOLDER identity values."
    Write-Warning "Fine for local testing; replace with Partner Center values before Store upload."
}

# 1. Publish self-contained (no runtime dependency for Store users)
dotnet publish (Join-Path $root "LiquidDock.csproj") `
    -c $Configuration -r $Runtime --self-contained true `
    -p:PublishSingleFile=false -o $stage
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

# 2. Stage manifest + Store assets
Copy-Item (Join-Path $PSScriptRoot "Package.appxmanifest") $stage -Force
New-Item -ItemType Directory -Force (Join-Path $stage "Assets\Store") | Out-Null
Copy-Item (Join-Path $root "Assets\Store\*.png") (Join-Path $stage "Assets\Store") -Force
# Remove publish leftovers not needed in the package
Remove-Item (Join-Path $stage "*.pdb") -ErrorAction SilentlyContinue

# 3. Pack with makeappx (Windows SDK)
$makeappx = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" |
    Sort-Object FullName -Descending | Select-Object -First 1
if (-not $makeappx) { throw "makeappx.exe not found - install the Windows 10/11 SDK." }
New-Item -ItemType Directory -Force $out | Out-Null
$msix = Join-Path $out "LiquidDock_0.5.0.0_x64.msix"
& $makeappx.FullName pack /d $stage /p $msix /o
if ($LASTEXITCODE -ne 0) { throw "makeappx pack failed" }
Write-Host "Packed: $msix"

# 4. Optional local-test signing (NOT needed for Store upload)
if ($SignForLocalTest) {
    $signtool = Join-Path (Split-Path $makeappx.FullName) "signtool.exe"
    $cert = New-SelfSignedCertificate -Type Custom `
        -Subject "CN=PLACEHOLDER-PUBLISHER-ID" `
        -KeyUsage DigitalSignature -FriendlyName "LiquidDock local test" `
        -CertStoreLocation "Cert:\CurrentUser\My" `
        -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
    $pfx = Join-Path $out "local-test.pfx"
    $pwd = ConvertTo-SecureString "liquiddock-local" -AsPlainText -Force
    Export-PfxCertificate -Cert $cert -FilePath $pfx -Password $pwd | Out-Null
    & $signtool sign /fd SHA256 /a /f $pfx /p "liquiddock-local" $msix
    Write-Host "Signed for local sideload test. Trust the cert (CurrentUser\Trusted People) before Add-AppxPackage."
}
