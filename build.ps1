param([switch]$Test,[switch]$Online)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$opts = @('/nologo','/codepage:65001','/optimize+','/r:System.Web.Extensions.dll','/r:System.Xaml.dll','/r:System.Windows.Forms.dll',"/r:$framework\WPF\WindowsBase.dll","/r:$framework\WPF\PresentationCore.dll","/r:$framework\WPF\PresentationFramework.dll",'/resource:src\Main.xaml,Main.xaml','src\*.cs')
$opts += '/r:System.Security.dll'
& $compiler /target:winexe /win32icon:src\App.ico /out:AnimeRenamer.exe @opts
if ($LASTEXITCODE) { throw 'Build failed' }
if ($Test -or $Online) {
    New-Item -Type Directory -Force -Path build | Out-Null
    & $compiler /target:exe /main:Tests /out:build\Tests.exe @opts tests\Tests.cs
    if ($LASTEXITCODE) { throw 'Test build failed' }
    if ($Online) { & .\build\Tests.exe online } else { & .\build\Tests.exe }
    if ($LASTEXITCODE) { throw 'Tests failed' }
}
