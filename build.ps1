param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) {
    $localDotnet = Join-Path $root "work\.dotnet\dotnet.exe"
    if (Test-Path -LiteralPath $localDotnet) {
        $dotnet = Get-Item -LiteralPath $localDotnet
    } else {
        throw ".NET 8 SDK was not found. Install it and run build.ps1 again."
    }
}

$publish = Join-Path $root "publish\win-x64"
$project = Join-Path $root "src\XiaoQiangPet\XiaoQiangPet.csproj"
$env:DOTNET_CLI_HOME = Join-Path $root "work"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:NUGET_PACKAGES = Join-Path $root "work\.nuget\packages"
& $dotnet.FullName restore $project -r win-x64 --configfile (Join-Path $root "work\NuGet.Config")
if ($LASTEXITCODE -ne 0) { throw "Project restore failed." }

& $dotnet.FullName publish $project `
    -c $Configuration -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    --no-restore `
    -o $publish
if ($LASTEXITCODE -ne 0) { throw "Project publish failed." }

$portable = Join-Path $root "outputs\portable"
New-Item -ItemType Directory -Force -Path $portable | Out-Null
Copy-Item -Path (Join-Path $publish "*") -Destination $portable -Recurse -Force

$iscc = Get-Command iscc -ErrorAction SilentlyContinue
$localIscc = Join-Path $root "work\InnoSetup\ISCC.exe"
if ($iscc) {
    & $iscc.Source (Join-Path $root "installer\XiaoQiangPet.iss")
} elseif (Test-Path -LiteralPath $localIscc) {
    & $localIscc (Join-Path $root "installer\XiaoQiangPet.iss")
} else {
    Write-Warning "Inno Setup was not found. The portable build is ready, but the installer was not compiled."
}
