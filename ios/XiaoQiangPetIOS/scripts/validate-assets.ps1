$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$appAtlas = Join-Path $root "Resources\XiaoQiang.atlas"
$skinAtlas = Join-Path $root "Resources\BlueWhiteFemale.atlas"
$iconPath = Join-Path $root "Resources\Assets.xcassets\AppIcon.appiconset\AppIcon.png"

Get-ChildItem -LiteralPath $root -Recurse -Filter "*.json" | ForEach-Object {
    Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8 | ConvertFrom-Json | Out-Null
}

Get-ChildItem -LiteralPath $root -Recurse -Filter "*.plist" | ForEach-Object {
    [xml](Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8) | Out-Null
}

$defaultFrames = @(Get-ChildItem -LiteralPath $appAtlas -Filter "*.png")
$skinFrames = @(Get-ChildItem -LiteralPath $skinAtlas -Filter "*.png")
if ($defaultFrames.Count -ne 20) { throw "Expected 20 XiaoQiang frames, found $($defaultFrames.Count)." }
if ($skinFrames.Count -ne 77) { throw "Expected 77 BlueWhiteFemale frames, found $($skinFrames.Count)." }

Add-Type -AssemblyName System.Drawing
foreach ($file in @($defaultFrames + $skinFrames)) {
    $image = [System.Drawing.Image]::FromFile($file.FullName)
    try {
        if ($image.Width -ne 256 -or $image.Height -ne 256) {
            throw "Unexpected frame size: $($file.FullName) ($($image.Width)x$($image.Height))."
        }
    }
    finally {
        $image.Dispose()
    }
}

$icon = [System.Drawing.Image]::FromFile($iconPath)
try {
    if ($icon.Width -ne 1024 -or $icon.Height -ne 1024) {
        throw "App icon must be 1024x1024."
    }
}
finally {
    $icon.Dispose()
}

foreach ($sound in @("cat_meow.wav", "cat_purr.wav")) {
    if (-not (Test-Path -LiteralPath (Join-Path $root "Resources\Sounds\$sound"))) {
        throw "Missing sound resource: $sound"
    }
}

Write-Host "OK: 97 animation frames, app icon, plists, JSON files, and sound resources validated."
