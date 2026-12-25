# Builds vpxwrap.dll (libvpx's VP9 decoder plus vpxwrap.c) for 32-bit ARM Windows 10 apps.
# Needs: Visual Studio 2022 Build Tools with the ARM32 C++ tools and SDK 10.0.17763, and Git for
# Windows (its bash, make and perl run libvpx's configure). Output: bin\ARM\vpxwrap.dll, which
# the RetroTel 10 project packages if it exists. The DLL uses the app C runtime (/MD), which
# .NET Native apps already depend on (Microsoft.VCLibs.140.00).
param([string]$LibvpxTag = "v1.14.1", [string]$Sdk = "10.0.17763.0")
$ErrorActionPreference = "Continue"   # git and vcvarsall write progress to stderr
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$work = Join-Path $here "build"
$src = Join-Path $work "libvpx"
$obj = Join-Path $work "obj"
New-Item -ItemType Directory -Force $work, $obj | Out-Null

if (-not (Test-Path $src)) { git clone --depth 1 -b $LibvpxTag https://github.com/webmproject/libvpx.git $src }
if (-not (Test-Path (Join-Path $src "configure"))) { throw "libvpx clone failed" }

$bash = Join-Path ${env:ProgramFiles} "Git\bin\bash.exe"
if (-not (Test-Path $bash)) { throw "Git for Windows (bash) not found at $bash" }
# VS 2022 (version 17): later versions have no 32-bit ARM tools
$vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -products * -version "[17.0,18.0)" -requires Microsoft.VisualStudio.Component.VC.Tools.ARM -property installationPath | Select-Object -First 1
if (-not $vs) { throw "Visual Studio 2022 with the ARM32 C++ tools not found" }
$vcvars = Join-Path $vs "VC\Auxiliary\Build\vcvarsall.bat"

# 1. configure (relative path: a drive colon confuses make) and generate the Visual Studio project
Push-Location $obj
& $bash -lc "../libvpx/configure --target=armv7-win32-vs17 --disable-vp8 --disable-vp9-encoder --disable-examples --disable-tools --disable-docs --disable-unit-tests --disable-multithread --disable-webm-io --disable-libyuv --enable-vp9-decoder && make"
$ok = $LASTEXITCODE -eq 0
Pop-Location
if (-not $ok) { throw "libvpx configure or project generation failed" }

# 2. the static library (plain ARM, no UWP workload needed), then the wrapper DLL as an app DLL
$bat = Join-Path $work "build.cmd"
@"
call "$vcvars" x64_arm uwp $Sdk
if errorlevel 1 exit /b 1
cd /d "$obj"
msbuild vpx.vcxproj /p:Configuration=Release /p:Platform=ARM /p:ApplicationType= /p:AppContainerApplication=false /p:WindowsSDKDesktopARMSupport=true /p:WindowsTargetPlatformVersion=$Sdk /m
if errorlevel 1 exit /b 1
cd /d "$here"
if not exist bin\ARM mkdir bin\ARM
cl /nologo /c /O2 /MD /DWINAPI_FAMILY=WINAPI_FAMILY_APP /I"$src" /I"$obj" vpxwrap.c /Fo"$work\vpxwrap.obj"
if errorlevel 1 exit /b 1
link /nologo /DLL /APPCONTAINER /MACHINE:ARM "$work\vpxwrap.obj" "$obj\ARM\Release\vpxmd.lib" WindowsApp.lib /OUT:bin\ARM\vpxwrap.dll
"@ | Set-Content -Encoding ASCII $bat
cmd /c $bat
if ($LASTEXITCODE -ne 0) { throw "build failed" }
Copy-Item (Join-Path $src "LICENSE") (Join-Path $here "bin\ARM\LICENSE-libvpx.txt") -Force
Copy-Item (Join-Path $src "PATENTS") (Join-Path $here "bin\ARM\PATENTS-libvpx.txt") -Force
Write-Host "built" (Join-Path $here "bin\ARM\vpxwrap.dll")
