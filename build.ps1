# Builds bin\Notch.exe with the C# compiler and WPF that ship with Windows (.NET Framework 4.8).
# Nothing to install. Usage:  powershell -ExecutionPolicy Bypass -File .\build.ps1
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$fw  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$wpf = Join-Path $fw 'WPF'
$wm  = Join-Path $env:WINDIR 'System32\WinMetadata'
$csc = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) { throw "C# compiler not found at $csc" }

# Stop a running copy so the exe can be replaced.
Get-Process Notch -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 400

$refs = @(
    "$wpf\PresentationCore.dll", "$wpf\PresentationFramework.dll", "$wpf\WindowsBase.dll", "$fw\System.Xaml.dll",
    "$fw\System.Web.Extensions.dll", "$fw\System.Management.dll", "$fw\System.Runtime.Serialization.dll",
    # Windows Runtime APIs (media sessions, radios) and the bridge assemblies they need
    "$wm\Windows.Foundation.winmd", "$wm\Windows.Media.winmd", "$wm\Windows.Devices.winmd", "$wm\Windows.Storage.winmd", "$wm\Windows.Networking.winmd",
    "$fw\System.Runtime.WindowsRuntime.dll", "$fw\System.Runtime.dll", "$fw\System.Runtime.InteropServices.WindowsRuntime.dll",
    "$fw\System.Threading.Tasks.dll"
) | ForEach-Object { "/r:$_" }

New-Item -ItemType Directory -Force bin | Out-Null
$sources = Get-ChildItem src -Recurse -Filter *.cs | ForEach-Object { $_.FullName }

# Images in assets\ are built into the exe (loaded with Ui.Asset("name.png")).
$resources = Get-ChildItem assets -Filter *.png -ErrorAction SilentlyContinue | ForEach-Object { "/resource:$($_.FullName),Notch.Assets.$($_.Name)" }
& $csc /nologo /target:winexe /optimize+ /platform:anycpu /out:bin\Notch.exe /win32manifest:app.manifest $refs $resources $sources
if ($LASTEXITCODE -ne 0) { throw "Build failed" }

Copy-Item App.config bin\Notch.exe.config -Force
Write-Host "Built bin\Notch.exe"
