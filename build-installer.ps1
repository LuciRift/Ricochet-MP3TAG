<#
.SYNOPSIS
  Builds Setup.exe for Ricochet MP3TAG.

.DESCRIPTION
  Publishes the app fully self-contained and wraps it with Velopack. The
  result is a per-user installer that needs no administrator rights and no
  prerequisites at all: it carries its own .NET runtime and its own Windows
  App SDK, so it cannot fail on a machine that is missing either.

  Running a newer Setup.exe over an existing install upgrades it in place
  (same packId). The app does not update itself; a new Setup.exe is the
  only way a new version arrives.

  Two things here are load bearing and easy to undo by accident:

    EnableMsixTooling      must be true in the csproj, even though nothing
                           is packaged as MSIX. It is what carries the
                           compiled XAML index into a publish. Without it
                           `dotnet build` works and `dotnet publish` quietly
                           produces an app that dies on launch.

    self-contained         both halves. --self-contained covers .NET, and
                           WindowsAppSDKSelfContained covers WinUI. Dropping
                           either turns a prerequisite back on.

  Channels: win-x64 packs on the default "win" channel and produces
  RicochetMP3TAG-win-Setup.exe; win-arm64 packs on "win-arm64" and produces
  RicochetMP3TAG-win-arm64-Setup.exe. Both can share publish\installer.

  Run it from anywhere:
      pwsh ./build-installer.ps1
      pwsh ./build-installer.ps1 -Version 1.2.0 -Runtime win-arm64

  The release workflow passes -KeepExisting so the previous release that
  `vpk download github` placed in publish\installer survives and a delta
  package can be made against it.
#>
param(
  [string]$Version = "0.1.0",
  [ValidateSet("win-x64", "win-arm64")]
  [string]$Runtime = "win-x64",
  # Keep whatever is already in publish\installer (downloaded prior releases
  # for delta generation, or the other runtime's packages).
  [switch]$KeepExisting,
  # Skip launching the published app. It is skipped automatically when the
  # build machine cannot run the target architecture (ARM64 on x64).
  [switch]$SkipLaunchTest
)

# Continue, not Stop. Windows PowerShell 5.1 turns anything a native
# program writes to stderr into an ErrorRecord, and dotnet writes perfectly
# ordinary progress there, so Stop aborts a build that is going fine. Each
# step is checked below by whether it actually produced its artefact, which
# is the more honest question anyway.
$ErrorActionPreference = 'Continue'

$root = $PSScriptRoot
$project = Join-Path $root "src\Ricochet.Mp3Tag"
$publish = Join-Path $root "publish\$Runtime"
$output = Join-Path $root "publish\installer"
$icon = Join-Path $project "Assets\app.ico"

switch ($Runtime) {
  "win-x64"   { $platform = "x64";   $channel = "win" }
  "win-arm64" { $platform = "ARM64"; $channel = "win-arm64" }
}

# Find a dotnet that actually has an SDK.
#
# Asking whether the command exists is not enough on a machine where the
# machine-wide install holds the runtime only: `dotnet` resolves,
# `dotnet publish` fails with "no SDKs were found", and the error arrives
# several steps later looking like something else. The per-user install that
# dotnet-install.ps1 makes is the one with the SDK, and it is not on PATH in
# a fresh shell.
function Test-DotnetSdk($exe) {
  if (-not (Test-Path $exe)) { return $false }
  $sdks = & $exe --list-sdks 2>$null
  return [bool]$sdks
}

$onPath = (Get-Command dotnet -ErrorAction SilentlyContinue)
$perUser = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"

if ($onPath -and (Test-DotnetSdk $onPath.Source)) {
  # Already good.
} elseif (Test-DotnetSdk $perUser) {
  $env:PATH = (Split-Path $perUser) + ";$env:PATH"
} else {
  throw "No .NET SDK found. Install the .NET 10 SDK: https://dotnet.microsoft.com/download"
}
if (-not (Get-Command vpk -ErrorAction SilentlyContinue)) {
  $tools = Join-Path $env:USERPROFILE ".dotnet\tools"
  if (Test-Path (Join-Path $tools "vpk.exe")) { $env:PATH = "$env:PATH;$tools" }
  else { throw "Velopack is not installed. Run: dotnet tool install --global vpk --version 1.2.161" }
}
if (-not (Test-Path $icon)) { throw "The installer icon is missing: $icon" }

Write-Host "Publishing $Version for $Runtime ($platform), self-contained..." -ForegroundColor Cyan
if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
dotnet publish $project `
  --configuration Release `
  --runtime $Runtime `
  --self-contained true `
  -p:Platform=$platform `
  -p:WindowsAppSDKSelfContained=true `
  -p:Version=$Version `
  --output $publish `
  --nologo
if (-not (Test-Path (Join-Path $publish "Ricochet.Mp3Tag.exe"))) {
  throw "publish produced no executable"
}

# The things whose absence produces an app that installs and then does
# nothing. Checked rather than assumed, because both failed silently once.
foreach ($needed in "Ricochet.Mp3Tag.pri", "Assets\Fonts\Archivo.ttf", "Assets\Fonts\Geist.ttf", "Assets\Fonts\GeistMono.ttf", "Assets\app.ico", "Templates\Export\HTML.mte", "Ricochet.Mp3Tag.exe") {
  if (-not (Test-Path (Join-Path $publish $needed))) {
    throw "The publish is missing $needed. An installer built from it would not run."
  }
}

# An ARM64 build cannot be launched on an x64 machine (the release runner),
# so the smoke test only runs when the host can execute the target.
$hostArch = $env:PROCESSOR_ARCHITECTURE
$canRun = ($Runtime -eq "win-x64") -or ($hostArch -eq "ARM64")
if ($SkipLaunchTest) {
  Write-Host "Skipping the launch check (-SkipLaunchTest)." -ForegroundColor Yellow
} elseif (-not $canRun) {
  Write-Host "Skipping the launch check: this $hostArch machine cannot run a $Runtime build." -ForegroundColor Yellow
} else {
  Write-Host "Checking the published app starts..." -ForegroundColor Cyan
  $probe = Start-Process -FilePath (Join-Path $publish "Ricochet.Mp3Tag.exe") -PassThru -WorkingDirectory $publish
  Start-Sleep -Seconds 10
  if ($probe.HasExited) {
    throw "The published app exited immediately (code $($probe.ExitCode)). Building an installer from it would ship that."
  }
  Stop-Process -Id $probe.Id -Force
}

Write-Host "Packing the installer on channel '$channel'..." -ForegroundColor Cyan
if ((Test-Path $output) -and -not $KeepExisting) { Remove-Item -Recurse -Force $output }
New-Item -ItemType Directory -Force $output | Out-Null
vpk pack `
  --packId RicochetMP3TAG `
  --packTitle "Ricochet MP3TAG" `
  --packAuthors "LuciRift" `
  --packVersion $Version `
  --packDir $publish `
  --mainExe Ricochet.Mp3Tag.exe `
  --icon $icon `
  --outputDir $output `
  --runtime $Runtime `
  --channel $channel `
  --shortcuts "StartMenuRoot,Desktop"
if ($LASTEXITCODE -ne 0) { throw "vpk pack failed with exit code $LASTEXITCODE" }

$setupName = "RicochetMP3TAG-$channel-Setup.exe"
$setupPath = Join-Path $output $setupName
if (-not (Test-Path $setupPath)) { throw "pack produced no $setupName" }

Write-Host ""
Write-Host ("Setup.exe is at {0} ({1:N0} MB)" -f $setupPath, ((Get-Item $setupPath).Length / 1MB)) -ForegroundColor Green
Write-Host "It is not code signed, so SmartScreen will warn on a machine that has not seen it before." -ForegroundColor Yellow
