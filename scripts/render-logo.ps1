<#
.SYNOPSIS
  Renders the Ricochet MP3TAG logo SVGs to PNGs and packs the app icon.

.DESCRIPTION
  Sources:   branding/logo.svg        (full detail, used for > 32px)
             branding/logo-small.svg  (simplified, used for 16-32px)
  Outputs:   branding/png/logo-{16,24,32,48,64,128,256,512}.png
             src/Ricochet.Mp3Tag/Assets/app.ico   (PNG-compressed 16/20/24/32/40/48/64/256)
             src/Ricochet.Mp3Tag/Assets/app-48.png, app-256.png

  Rendering uses resvg (@resvg/resvg-js) through Node.js. The npm package is
  installed once into -ToolsDir and reused on later runs. Safe to re-run.

.EXAMPLE
  pwsh scripts/render-logo.ps1
#>
[CmdletBinding()]
param(
    [string]$ToolsDir = (Join-Path $env:LOCALAPPDATA 'Ricochet-MP3TAG\logo-tools')
)

$ErrorActionPreference = 'Stop'
$repo      = Split-Path -Parent $PSScriptRoot
$branding  = Join-Path $repo 'branding'
$pngDir    = Join-Path $branding 'png'
$assetsDir = Join-Path $repo 'src\Ricochet.Mp3Tag\Assets'
$bigSvg    = Join-Path $branding 'logo.svg'
$smallSvg  = Join-Path $branding 'logo-small.svg'
$smallMax  = 32   # sizes at or below this use logo-small.svg

if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
    throw 'Node.js is required (https://nodejs.org). Install it and re-run.'
}

# --- 1. Renderer: resvg-js in a cached tools folder --------------------------
$resvgPkg = Join-Path $ToolsDir 'node_modules\@resvg\resvg-js\package.json'
if (-not (Test-Path $resvgPkg)) {
    Write-Host "Installing @resvg/resvg-js into $ToolsDir ..."
    New-Item -ItemType Directory -Force $ToolsDir | Out-Null
    Push-Location $ToolsDir
    try {
        if (-not (Test-Path 'package.json')) { '{ "name": "ricochet-logo-tools", "private": true }' | Set-Content -Encoding ascii 'package.json' }
        & npm install --no-audit --no-fund '@resvg/resvg-js@2.6.2' | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'npm install failed.' }
    } finally { Pop-Location }
}

$renderJs = Join-Path $ToolsDir 'render.cjs'
@'
// Usage: node render.cjs <jobs.json>   jobs: [{ "src": "...svg", "size": 48, "out": "...png" }]
const { Resvg } = require('@resvg/resvg-js');
const fs = require('fs');
for (const job of JSON.parse(fs.readFileSync(process.argv[2], 'utf8'))) {
  const r = new Resvg(fs.readFileSync(job.src), {
    fitTo: { mode: 'width', value: job.size },
    shapeRendering: 2, imageRendering: 0, background: 'rgba(0,0,0,0)',
  });
  fs.writeFileSync(job.out, r.render().asPng());
  console.log(`  ${job.size}px -> ${job.out}`);
}
'@ | ForEach-Object { [IO.File]::WriteAllText($renderJs, $_) }

# --- 2. Render ---------------------------------------------------------------
New-Item -ItemType Directory -Force $pngDir, $assetsDir | Out-Null
$icoDir = Join-Path $ToolsDir 'ico'
New-Item -ItemType Directory -Force $icoDir | Out-Null

$pngSizes = 16, 24, 32, 48, 64, 128, 256, 512
$icoSizes = 16, 20, 24, 32, 40, 48, 64, 256

function Get-Source([int]$size) { if ($size -le $smallMax) { $smallSvg } else { $bigSvg } }

$jobs = @()
foreach ($s in $pngSizes) { $jobs += @{ src = (Get-Source $s); size = $s; out = (Join-Path $pngDir "logo-$s.png") } }
foreach ($s in $icoSizes) { $jobs += @{ src = (Get-Source $s); size = $s; out = (Join-Path $icoDir "ico-$s.png") } }

$jobsFile = Join-Path $ToolsDir 'jobs.json'
[IO.File]::WriteAllText($jobsFile, (ConvertTo-Json -InputObject $jobs -Depth 3))   # no BOM
Write-Host 'Rendering:'
Push-Location $ToolsDir
try {
    & node $renderJs $jobsFile
    if ($LASTEXITCODE -ne 0) { throw 'Rendering failed.' }
} finally { Pop-Location }

# --- 3. Pack app.ico (PNG-compressed entries, Vista+) ------------------------
$icoPath = Join-Path $assetsDir 'app.ico'
$images  = foreach ($s in $icoSizes) { ,@($s, [IO.File]::ReadAllBytes((Join-Path $icoDir "ico-$s.png"))) }

$ms = New-Object IO.MemoryStream
$bw = New-Object IO.BinaryWriter($ms)
$bw.Write([UInt16]0)                 # reserved
$bw.Write([UInt16]1)                 # type: icon
$bw.Write([UInt16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($img in $images) {
    $size = $img[0]; $data = $img[1]
    $dim = if ($size -ge 256) { 0 } else { $size }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim)
    $bw.Write([byte]0)               # palette colours
    $bw.Write([byte]0)               # reserved
    $bw.Write([UInt16]1)             # planes
    $bw.Write([UInt16]32)            # bpp
    $bw.Write([UInt32]$data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($img in $images) { $bw.Write([byte[]]$img[1]) }
$bw.Flush()
[IO.File]::WriteAllBytes($icoPath, $ms.ToArray())
$bw.Dispose()
Write-Host "Packed $icoPath ($($icoSizes -join '/'))"

# --- 4. App asset PNGs -------------------------------------------------------
Copy-Item -Force (Join-Path $pngDir 'logo-48.png')  (Join-Path $assetsDir 'app-48.png')
Copy-Item -Force (Join-Path $pngDir 'logo-256.png') (Join-Path $assetsDir 'app-256.png')
Write-Host "Copied app-48.png and app-256.png to $assetsDir"
