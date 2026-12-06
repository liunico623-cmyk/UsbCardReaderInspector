$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$projDir = $PSScriptRoot
$outExe = Join-Path $projDir "UsbCardReaderInspector.exe"

Write-Host "Compiling UsbCardReaderInspector.exe (x64, WPF, UTF-8)..."

& $csc `
    /nologo `
    /target:winexe `
    /platform:x64 `
    /optimize+ `
    /utf8output `
    /codepage:65001 `
    /out:"$outExe" `
    /r:"$wpfDir\PresentationFramework.dll" `
    /r:"$wpfDir\PresentationCore.dll" `
    /r:"$wpfDir\WindowsBase.dll" `
    /r:"System.Xaml.dll" `
    /r:"System.Core.dll" `
    /r:"System.dll" `
    (Join-Path $projDir "Models.cs") `
    (Join-Path $projDir "NativeMethods.cs") `
    (Join-Path $projDir "ChipDatabase.cs") `
    (Join-Path $projDir "UsbEnumerator.cs") `
    (Join-Path $projDir "ReportFormatter.cs") `
    (Join-Path $projDir "MainWindow.cs") `
    (Join-Path $projDir "Program.cs")

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

Write-Host "Build succeeded: $outExe"
