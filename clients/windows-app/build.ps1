$ErrorActionPreference = "Stop"
$Here = $PSScriptRoot
$OutDir = Join-Path $Here "bin"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$Fx = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$Csc = Join-Path $Fx "csc.exe"
if (-not (Test-Path -LiteralPath $Csc)) {
  throw "Built-in C# compiler not found at $Csc"
}

$Refs = @(
  "$Fx\WPF\PresentationFramework.dll",
  "$Fx\WPF\PresentationCore.dll",
  "$Fx\WPF\WindowsBase.dll",
  "$Fx\WPF\System.Speech.dll",
  "$Fx\WPF\UIAutomationClient.dll",
  "$Fx\WPF\UIAutomationTypes.dll",
  "$Fx\System.Xaml.dll",
  "$Fx\System.Windows.Forms.dll",
  "$Fx\System.Drawing.dll",
  "$Fx\System.Web.Extensions.dll",
  "$Fx\System.Core.dll",
  "$Fx\System.dll"
)

$Src = Get-ChildItem -Path (Join-Path $Here "src") -Filter "*.cs" | ForEach-Object { $_.FullName }
$OutExe = Join-Path $OutDir "Skydrop.exe"
$IconPath = Join-Path $Here "freefall.ico"

Write-Host "Building Skydrop.exe (C# / WPF)..." -ForegroundColor Cyan
$ArgsList = @(
  "/nologo",
  "/target:winexe",
  "/optimize+",
  "/out:$OutExe"
)
if (Test-Path -LiteralPath $IconPath) {
  $ArgsList += "/win32icon:$IconPath"
  $IconCopy = Join-Path $OutDir "freefall.ico"
  if (-not (Test-Path -LiteralPath $IconCopy)) {
    Copy-Item -LiteralPath $IconPath -Destination $IconCopy
  }
}
$ArgsList += ($Refs | ForEach-Object { "/reference:$_" }) + $Src

& $Csc @ArgsList
if ($LASTEXITCODE -ne 0) {
  throw "csc.exe failed with exit code $LASTEXITCODE"
}
Write-Host "Built: $OutExe" -ForegroundColor Green
