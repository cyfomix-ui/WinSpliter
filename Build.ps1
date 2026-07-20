param(
    [switch]$Publish,
    [switch]$Clean
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

if ($Clean) {
    Get-ChildItem -Path $root -Directory -Recurse -Force |
        Where-Object { $_.Name -in @('bin','obj') } |
        Sort-Object FullName -Descending |
        Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
}

dotnet restore .\WinSpliter.sln
if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed (exit code $LASTEXITCODE)." }

if ($Publish) {
    dotnet publish .\WinSpliter\WinSpliter.csproj -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:PublishTrimmed=false `
        -p:DebugType=None `
        -p:DebugSymbols=false
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit code $LASTEXITCODE)." }

    $publishDir = Join-Path $root 'WinSpliter\bin\Release\net8.0-windows\win-x64\publish'
    Get-ChildItem $publishDir -File | Where-Object { $_.Name -ne 'WinSpliter.exe' } | Remove-Item -Force -ErrorAction SilentlyContinue
    Write-Host "Single EXE published: $publishDir\WinSpliter.exe" -ForegroundColor Green
} else {
    dotnet build .\WinSpliter.sln -c Release
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed (exit code $LASTEXITCODE)." }
}
