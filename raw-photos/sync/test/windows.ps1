# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
#
# With the app built into ..\out: an old version under another name updates itself, then pairs with a
# stand-in phone through its window and copies the photos. Leaves pictures of the window in ..\shots.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$version = (Get-Content ..\VERSION).Trim()
$work = Join-Path ([IO.Path]::GetTempPath()) "raw-photos-sync-test-$PID"
$shots = "$PSScriptRoot\..\shots"
New-Item $shots, "$work\phone", "$work\photos", "$work\settings" -ItemType Directory -Force | Out-Null
$env:APPDATA = "$work\settings"   # not the person's own
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes

function Shot($name) {
    $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $p = New-Object Drawing.Bitmap $b.Width, $b.Height
    [Drawing.Graphics]::FromImage($p).CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size)
    $p.Save("$shots\$name.png")
}
function WaitFor($what, [scriptblock]$test, $seconds = 90) {
    for ($i = 0; $i -lt $seconds; $i++) { $r = & $test; if ($r) { return $r }; Start-Sleep 1 }
    Shot 'failed'; Get-ChildItem "$work\photos" | Out-Host
    Get-Process 'My photos*', 'sync-core*' -ErrorAction SilentlyContinue | Out-Host
    $ui::RootElement.FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition $ui::ControlTypeProperty, ([Windows.Automation.ControlType]::Text))) |
        ForEach-Object { $_.Current.Name } | Select-Object -First 40 | Out-Host
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $began; Level = 1, 2 } -ErrorAction SilentlyContinue |
        ForEach-Object Message | Out-Host
    throw "timed out: $what"
}
$ui = [Windows.Automation.AutomationElement]
function Find($type, $name) {
    $window = $ui::RootElement.FindFirst('Children', (New-Object Windows.Automation.PropertyCondition $ui::NameProperty, 'Raw Photos Sync'))
    if (!$window) { return }
    $window.FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition $ui::ControlTypeProperty, ([Windows.Automation.ControlType]::$type))) |
        Where-Object { $_.Current.Name -like $name -and !$_.Current.IsOffscreen } | Select-Object -First 1
}
function Answer($text, $button) {
    $box = WaitFor 'the text box' { Find Edit '*' }
    $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($text)
    Press $button
}
function Press($button) {
    (WaitFor $button { Find Button $button }).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}

$jobs = @(); $began = Get-Date
try {
    1..3 | ForEach-Object { $b = New-Object byte[] 5000000; (New-Object Random $_).NextBytes($b); [IO.File]::WriteAllBytes("$work\phone\WP_${_}_Raw.dng", $b) }
    dotnet build ..\..\core\test\Tests.csproj -v q -o "$work\server"; if ($LASTEXITCODE) { throw 'the stand-in phone did not build' }
    # the server reads its page from the source folder, five levels up from a normal build
    New-Item "$work\a\b\c\d" -ItemType Directory | Out-Null
    Copy-Item "$work\server" "$work\a\b\c\d\bin" -Recurse; Copy-Item ..\..\core\web "$work\a\web" -Recurse
    $jobs += Start-Process "$work\a\b\c\d\bin\Tests.exe" 'serve', "$work\phone", 8096 -PassThru
    $jobs += Start-Process python 'release.py', $version, '..\out\RawPhotosSync-Windows.zip' -PassThru
    & ..\windows\build.ps1 -Version 0.0.1 -Releases 'http://127.0.0.1:9000/releases' -Out "$work\old"
    Expand-Archive "$work\old\RawPhotosSync-Windows.zip" "$work\photos"
    $app = "$work\photos\My photos.exe"; Rename-Item "$work\photos\Raw Photos Sync.exe" 'My photos.exe'

    WaitFor 'the stand-in release' { try { Invoke-WebRequest 'http://127.0.0.1:9000/releases' -UseBasicParsing } catch { } } | Out-Null

    $clock = [Diagnostics.Stopwatch]::StartNew()
    Start-Process $app
    WaitFor 'the update' { (Test-Path $app) -and (Get-Item $app).VersionInfo.ProductVersion -like "$version*" } | Out-Null
    WaitFor 'removing the old version' { !(Test-Path "$app.old") } | Out-Null
    "updated after $([int]$clock.Elapsed.TotalSeconds) s"
    WaitFor 'the QR code' { Find Image 'QR code for the phone' } | Out-Null
    WaitFor 'the address box' { Find Button 'Connect' } | Out-Null
    WaitFor "removing the old version's unpacked files" { @(Get-ChildItem "$env:TEMP\.net\My photos").Count -eq 1 } | Out-Null
    Shot 'windows-qr'
    Answer '127.0.0.1' 'Connect'
    WaitFor 'the code' { Find Button 'Link' } | Out-Null
    Answer '111111' 'Link'
    WaitFor 'the wrong code message' { Find Text "That code isn't right*" } | Out-Null
    Shot 'windows-code'
    Answer '123456' 'Link'
    WaitFor 'the photos' { Find Button 'Sync again' } | Out-Null
    Shot 'windows-done'
    1..3 | ForEach-Object { if ((Get-FileHash "$work\phone\WP_${_}_Raw.dng").Hash -ne (Get-FileHash "$work\photos\WP_${_}_Raw.dng").Hash) { throw "photo $_ differs" } }
    if ((Get-ChildItem "$work\photos").Count -ne 4) { throw 'something else was left in the folder' }
    $settings = "$work\settings\Raw Photos Sync\settings.json"
    Press 'Settings'
    WaitFor 'the new version' { Find Text "Version $version" } | Out-Null
    WaitFor 'the linked phone' { Find Text 'Last found at 127.0.0.1' } | Out-Null
    (WaitFor 'the update switch' { Find Button 'Update automatically' }).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
    WaitFor 'keeping the update setting' { (Get-Content $settings -Raw | ConvertFrom-Json).noUpdates } | Out-Null
    Shot 'windows-settings'
    Press 'Unlink'
    WaitFor 'the unlink question' { Find Button 'Unlink phone' } | Out-Null
    Shot 'windows-unlink'
    Press 'Unlink phone'
    WaitFor 'unlinking' { (Get-Content $settings -Raw | ConvertFrom-Json).token -eq '' } | Out-Null
    WaitFor 'no linked phone' { Find Text 'None' } | Out-Null
    Press 'Back'
    WaitFor 'the QR code after unlinking' { Find Image 'QR code for the phone' } | Out-Null
    if (!(Get-Content $settings -Raw | ConvertFrom-Json).noUpdates) { throw 'unlinking lost the update setting' }
    Get-Process 'My photos' | ForEach-Object { $_.CloseMainWindow() | Out-Null }
    WaitFor 'the core to end with the window' { !(Get-Process sync-core -ErrorAction SilentlyContinue) } | Out-Null
    # an app kept among the programs asks where the photos go
    New-Item "$work\Programs\Sync" -ItemType Directory | Out-Null
    Copy-Item $app "$work\Programs\Sync\My photos.exe"
    $env:LOCALAPPDATA = $work
    Start-Process "$work\Programs\Sync\My photos.exe"
    WaitFor 'the folder question' { Find Button 'Choose folder' } | Out-Null
    Shot 'windows-folder'
    Get-Process 'My photos' | ForEach-Object { $_.CloseMainWindow() | Out-Null }
    'OK'
} finally { $jobs | Stop-Process -ErrorAction SilentlyContinue }
