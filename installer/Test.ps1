# Inspect the actual release files without installing or launching any package.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
function Assert-Setup([bool]$Ok, [string]$Description) {
    if (!$Ok) { throw "Setup verification failed: $Description" }
    Write-Host "PASS $Description"
}
function Read-SetupXml([string]$Path) {
    [xml](Get-Content -LiteralPath $Path -Encoding UTF8 -Raw)
}
Push-Location -LiteralPath $root
try {
    $dark = '.\build\setup\tools\dark.exe'
    $out = 'build\setup\inspect'
    & $dark -nologo -x $out dist\AnimeRenamer-Setup.exe
    if ($LASTEXITCODE) { throw 'Cannot extract the installer' }
    $bundle = (Read-SetupXml "$out\UX\manifest.xml").BurnManifest
    $reg = $bundle.RegistrySearch
    Assert-Setup ($reg.Root -eq 'HKLM' -and $reg.Key -eq 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full' -and
        $reg.Value -eq 'Release' -and $reg.Variable -eq 'NetFxRelease' -and $reg.Win64 -ne 'yes') '32-bit .NET release registry key'
    $packages = $bundle.Chain.ChildNodes
    $fx = $packages[0]
    $msi = $packages[1]
    Assert-Setup ($packages.Count -eq 2 -and $fx.Id -eq 'NetFx48' -and $msi.Id -eq 'AnimeRenamer' -and
        $fx.Vital -eq 'yes' -and $msi.Vital -eq 'yes') 'Required .NET package before app MSI'
    Assert-Setup ($fx.DetectCondition -eq 'NetFxRelease >= 528040') 'Skip .NET 4.8 and newer'
    Assert-Setup ($fx.Permanent -eq 'yes' -and !$fx.UninstallArguments -and $fx.InstallArguments -eq '/q /norestart /ChainingPackage AnimeRenamer') 'Preserve shared runtime and suppress automatic restart'
    foreach ($pair in @{'0'='success';'3010'='scheduleReboot';'1641'='forceReboot';'*'='error'}.GetEnumerator()) {
        $code = $fx.ExitCode | Where-Object { $_.Code -eq $pair.Key }
        Assert-Setup ($code.Type -eq $pair.Value) "Runtime exit $($pair.Key) -> $($pair.Value)"
    }
    Assert-Setup ($bundle.Payload.Count -eq 2 -and !($bundle.Payload | Where-Object {$_.Packaging -ne 'embedded'})) 'Both payloads embedded'
    $runtime = "$out\AttachedContainer\NDP48-x86-x64-AllOS-ENU.exe"
    Assert-Setup ((Get-FileHash -LiteralPath $runtime).Hash -eq '0A3A390C47E639D0F7FC65B21195FEE6B7F65B066F80F70C60FAB191D14B7E40') 'Official offline runtime SHA-256'
    $sig = Get-AuthenticodeSignature -LiteralPath $runtime
    Assert-Setup ($sig.Status -eq 'Valid' -and $sig.SignerCertificate.Subject -match '^CN=Microsoft Corporation,') 'Microsoft signature'
    $strings = (Read-SetupXml "$out\UX\thm.wxl").WixLocalization
    $theme = Get-Content -LiteralPath "$out\UX\thm.xml" -Raw -Encoding UTF8
    $missing = [regex]::Matches($theme, '#\(loc\.(\w+)\)') | Where-Object { $_.Groups[1].Value -notin $strings.String.Id }
    Assert-Setup ($strings.Culture -eq 'zh-cn' -and !$missing) 'Chinese installer theme strings'
    & $dark -nologo -x "$out\msi" "$out\AttachedContainer\AnimeRenamer.msi" -o "$out\App.wxs"
    if ($LASTEXITCODE) { throw 'Cannot extract the MSI' }
    $app = (Read-SetupXml "$out\App.wxs").Wix.Product
    $version = (Get-Item -LiteralPath 'dist\AnimeRenamer.exe').VersionInfo.ProductVersion
    Assert-Setup ($bundle.Registration.Version -eq $version -and $app.Version -eq $version -and
        $app.Package.Platform -eq 'x64') "x64 MSI and bundle match app v$version"
    $folder = ($app.Directory.Directory | Where-Object { $_.Id -eq 'ProgramFiles64Folder' }).Directory
    Assert-Setup ($folder.Name -eq 'AnimeRenamer' -and $folder.Component.Shortcut.Directory -eq 'ProgramMenuFolder') 'Program Files and Start menu'
    Assert-Setup ((Get-FileHash "$out\msi\File\AppExe").Hash -eq (Get-FileHash 'dist\AnimeRenamer.exe').Hash) 'Installed EXE identical to portable EXE'
} finally {
    Pop-Location
}
