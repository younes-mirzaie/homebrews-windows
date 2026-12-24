# Builds vpxwrap.dll (libvpx's VP9 decoder plus vpxwrap.c) for 32-bit ARM Windows 10 apps.
# Needs: Visual Studio 2022 (Build Tools) with the ARM32 C++ tools and UWP support, and Git for
# Windows (its bash and perl run libvpx's configure). Output: bin\ARM\vpxwrap.dll, which the
# RetroTel 10 project packages if it exists.
param([string]$LibvpxTag = "v1.14.1")
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$work = Join-Path $here "build"
$src = Join-Path $work "libvpx"
New-Item -ItemType Directory -Force $work | Out-Null

if (-not (Test-Path $src)) { git clone --depth 1 -b $LibvpxTag https://github.com/webmproject/libvpx.git $src }

$bash = Join-Path ${env:ProgramFiles} "Git\bin\bash.exe"
if (-not (Test-Path $bash)) { throw "Git for Windows (bash) not found at $bash" }
$vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -latest -products * -property installationPath
$vcvars = Join-Path $vs "VC\Auxiliary\Build\vcvarsall.bat"

# 1. configure libvpx: VP9 decoder only, C plus NEON intrinsics, no threads
$obj = Join-Path $work "obj"
New-Item -ItemType Directory -Force $obj | Out-Null
$srcUnix = ($src -replace '\\', '/') -replace '^([A-Za-z]):', '/$1'
$objUnix = ($obj -replace '\\', '/') -replace '^([A-Za-z]):', '/$1'
& $bash -lc "cd '$objUnix' && '$srcUnix/configure' --target=armv7-win32-vs17 --disable-vp8 --disable-vp9-encoder --disable-encoders --disable-examples --disable-tools --disable-docs --disable-unit-tests --disable-multithread --disable-webm-io --disable-libyuv --enable-vp9-decoder --as=auto"
if ($LASTEXITCODE -ne 0) { throw "libvpx configure failed" }

# 2. build the static library and the wrapper DLL in an ARM app (store) environment
$bat = Join-Path $work "build.cmd"
@"
call "$vcvars" x64_arm uwp
if errorlevel 1 exit /b 1
cd /d "$obj"
msbuild vpx.vcxproj /p:Configuration=Release /p:Platform=ARM /p:WindowsTargetPlatformMinVersion=10.0.10240.0 /m
if errorlevel 1 exit /b 1
for /r %%f in (vpxmd.lib) do set VPXLIB=%%f
if not defined VPXLIB for /r %%f in (vpxmt.lib) do set VPXLIB=%%f
cd /d "$here"
if not exist bin\ARM mkdir bin\ARM
cl /nologo /c /O2 /MD /DWINAPI_FAMILY=WINAPI_FAMILY_APP /I"$src" /I"$obj" vpxwrap.c /Fo"$work\vpxwrap.obj"
if errorlevel 1 exit /b 1
link /nologo /DLL /APPCONTAINER /MACHINE:ARM "$work\vpxwrap.obj" "%VPXLIB%" WindowsApp.lib /OUT:bin\ARM\vpxwrap.dll
"@ | Set-Content -Encoding ASCII $bat
cmd /c $bat
if ($LASTEXITCODE -ne 0) { throw "build failed" }
Copy-Item (Join-Path $src "LICENSE") (Join-Path $here "bin\ARM\LICENSE-libvpx.txt") -Force
Copy-Item (Join-Path $src "PATENTS") (Join-Path $here "bin\ARM\PATENTS-libvpx.txt") -Force
Write-Host "built" (Join-Path $here "bin\ARM\vpxwrap.dll")
