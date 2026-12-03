$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$wpf = Join-Path $framework 'WPF'
$root = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $PSScriptRoot
try {
    & "$framework\csc.exe" /nologo /optimize+ /target:winexe /codepage:65001 /win32icon:SoundBox.ico /resource:Main.xaml,Main.xaml "/out:$root\声匣.exe" "/r:$wpf\PresentationFramework.dll" "/r:$wpf\PresentationCore.dll" "/r:$wpf\WindowsBase.dll" /r:System.Xaml.dll /r:System.Windows.Forms.dll Audio.cs App.cs
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
} finally {
    Pop-Location
}
