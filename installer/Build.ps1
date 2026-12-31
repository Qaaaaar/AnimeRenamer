[CmdletBinding()]
param([string]$Cache = (Join-Path (Split-Path $PSScriptRoot) 'build\setup-cache'))

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path $PSScriptRoot
$Cache = [IO.Path]::GetFullPath($Cache)
function Get-PinnedPackage([string]$Name, [string]$Url, [string]$Hash) {
    $path = Join-Path $Cache $Name
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) {
        Write-Host "Downloading $Name"
        Invoke-WebRequest -UseBasicParsing -Uri $Url -OutFile $path -TimeoutSec 600
    }
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $Hash) {
        throw "SHA-256 mismatch: $Name. Remove the cached file and check the upstream release."
    }
    return $path
}
function Invoke-WixTool([string]$Tool) {
    & (Join-Path $tools $Tool) -nologo @args
    if ($LASTEXITCODE) { throw "$Tool returned $LASTEXITCODE" }
}
Push-Location -LiteralPath $root
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    New-Item -ItemType Directory -Force -Path $Cache,'build\setup','dist' | Out-Null
    $zip = Get-PinnedPackage 'wix314-binaries.zip' 'https://github.com/wixtoolset/wix3/releases/download/wix3141rtm/wix314-binaries.zip' '6AC824E1642D6F7277D0ED7EA09411A508F6116BA6FAE0AA5F2C7DAA2FF43D31'
    $netfx = Get-PinnedPackage 'NDP48-x86-x64-AllOS-ENU.exe' 'https://download.microsoft.com/download/f/3/a/f3a6af84-da23-40a5-8d1c-49cc10c8e76f/NDP48-x86-x64-AllOS-ENU.exe' '0A3A390C47E639D0F7FC65B21195FEE6B7F65B066F80F70C60FAB191D14B7E40'
    $signature = Get-AuthenticodeSignature -LiteralPath $netfx
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '^CN=Microsoft Corporation,') {
        throw 'Cannot verify the Microsoft .NET Framework signature.'
    }
    $tools = Join-Path $root 'build\setup\tools'
    Expand-Archive -LiteralPath $zip -DestinationPath $tools -Force
    & .\build.ps1
    $version = (Get-Item -LiteralPath 'AnimeRenamer.exe').VersionInfo.ProductVersion
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Unexpected program version' }

    # The app icon contains a single PNG image. Reuse it for the native installer.
    $ico = [IO.File]::ReadAllBytes((Join-Path $root 'src\App.ico'))
    $offset = [BitConverter]::ToInt32($ico,18)
    if ($ico[$offset] -ne 137) { throw 'Expected a PNG icon' }
    [IO.File]::WriteAllBytes((Join-Path $root 'build\setup\logo.png'),$ico[$offset..($ico.Length-1)])

    Invoke-WixTool candle.exe -arch x64 "-dVersion=$version" "-dTools=$tools" -out build\setup\App.wixobj installer\App.wxs
    Invoke-WixTool light.exe -out build\setup\AnimeRenamer.msi build\setup\App.wixobj
    # The permanent runtime deliberately has no repair/uninstall command (CNDL1136).
    Invoke-WixTool candle.exe -sw1136 -ext WixBalExtension -ext WixUtilExtension "-dVersion=$version" "-dNetFx=$netfx" -out build\setup\Bundle.wixobj installer\Bundle.wxs
    Invoke-WixTool light.exe -ext WixBalExtension -ext WixUtilExtension -out dist\AnimeRenamer-Setup.exe -pdbout build\setup\Bundle.wixpdb build\setup\Bundle.wixobj
    Copy-Item -LiteralPath AnimeRenamer.exe -Destination dist\AnimeRenamer.exe
    & .\installer\Test.ps1
    $sums = foreach ($name in 'AnimeRenamer-Setup.exe','AnimeRenamer.exe') {
        $hash=(Get-FileHash -LiteralPath (Join-Path 'dist' $name) -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $name"
    }
    $sums | Set-Content -LiteralPath dist\SHA256SUMS.txt -Encoding ascii
    $sums
} finally {
    Pop-Location
}
