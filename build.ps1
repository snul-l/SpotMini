$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

# --- Locate Roslyn csc.exe (ships with Visual Studio / Build Tools) ---
$csc = 'C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe'
if (-not (Test-Path $csc)) {
    $csc = $null
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path $vswhere) {
        $vs = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath 2>$null | Select-Object -First 1
        if ($vs) {
            $cand = Join-Path $vs.Trim() 'MSBuild\Current\Bin\Roslyn\csc.exe'
            if (Test-Path $cand) { $csc = $cand }
        }
    }
    if (-not $csc) {
        $csc = (Get-ChildItem 'C:\Program Files (x86)\Microsoft Visual Studio', 'C:\Program Files\Microsoft Visual Studio' -Recurse -Filter csc.exe -ErrorAction SilentlyContinue | Select-Object -First 1).FullName
    }
}
if (-not $csc -or -not (Test-Path $csc)) {
    throw 'Roslyn csc.exe not found. Install Visual Studio Build Tools with the .NET desktop build tools workload.'
}

$fw   = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$wv   = Join-Path $root 'lib\wv2\lib\net462'
$out  = Join-Path $root 'bin'
New-Item -ItemType Directory -Force $out | Out-Null

# --- Restore the WebView2 SDK NuGet package if lib\wv2 is missing ---
if (-not (Test-Path (Join-Path $wv 'Microsoft.Web.WebView2.Core.dll'))) {
    $ver = '1.0.4370.26'
    Write-Host "Restoring Microsoft.Web.WebView2 $ver from NuGet..."
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $url = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$ver/microsoft.web.webview2.$ver.nupkg"
    $nupkg = Join-Path $env:TEMP "microsoft.web.webview2.$ver.nupkg"
    Invoke-WebRequest -Uri $url -OutFile $nupkg -UseBasicParsing
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $dst = Join-Path $root 'lib\wv2'
    if (Test-Path $dst) { Remove-Item $dst -Recurse -Force }
    New-Item -ItemType Directory -Force $dst | Out-Null
    [System.IO.Compression.ZipFile]::ExtractToDirectory($nupkg, $dst)
    Remove-Item $nupkg -Force
}
if (-not (Test-Path (Join-Path $wv 'Microsoft.Web.WebView2.Core.dll'))) { throw 'WebView2 SDK restore failed' }

Copy-Item (Join-Path $wv 'Microsoft.Web.WebView2.Core.dll') $out -Force
Copy-Item (Join-Path $wv 'Microsoft.Web.WebView2.WinForms.dll') $out -Force
Copy-Item (Join-Path $root 'lib\wv2\runtimes\win-x64\native\WebView2Loader.dll') $out -Force

$refs = @("$fw\System.Windows.Forms.dll", "$fw\System.Drawing.dll", "$fw\System.Web.Extensions.dll", "$fw\System.dll", "$fw\System.Core.dll",
          "$out\Microsoft.Web.WebView2.Core.dll", "$out\Microsoft.Web.WebView2.WinForms.dll") | ForEach-Object { "/r:$_" }

$common = @('/nologo', '/langversion:latest', '/optimize+', '/platform:x64', '/target:winexe', '/nowarn:1998') + $refs
$srcs = (Get-ChildItem (Join-Path $root 'src') -Filter '*.cs').FullName
$ico  = Join-Path $root 'src\spotmini.ico'

# pass 1: build, then let the app render its own icon
& $csc @common "/out:$out\SpotMini.exe" @srcs
if ($LASTEXITCODE -ne 0) { throw 'compile failed (pass 1)' }
Start-Process "$out\SpotMini.exe" -ArgumentList '--make-icon', "`"$ico`"" -Wait
if (-not (Test-Path $ico)) { throw 'icon generation failed' }

# pass 2: rebuild with the icon embedded
& $csc @common "/win32icon:$ico" "/out:$out\SpotMini.exe" @srcs
if ($LASTEXITCODE -ne 0) { throw 'compile failed (pass 2)' }
Write-Host "Built: $out\SpotMini.exe"
