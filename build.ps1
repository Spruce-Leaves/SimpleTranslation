# SimpleTranslation build script (Windows).
# Requires the .NET SDK on PATH.
[CmdletBinding()]
param(
    [string]$GameDir = "",
    [switch]$Clean
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path

if ([string]::IsNullOrWhiteSpace($GameDir)) {
    $GameDir = $env:SP2_GAME_DIR
}

if ([string]::IsNullOrWhiteSpace($GameDir)) {
    $GameDir = Join-Path $Root "..\..\sp2本体\SimplePlanes 2"
}

if (-not (Test-Path -LiteralPath $GameDir -PathType Container)) {
    throw "游戏目录不存在：$GameDir。请用 -GameDir 指定，或设置环境变量 SP2_GAME_DIR。"
}

$GameDir = (Resolve-Path -LiteralPath $GameDir).Path
$Managed = Join-Path $GameDir "SimplePlanes 2_Data\Managed"

if (-not (Test-Path -LiteralPath (Join-Path $Managed "Game.dll") -PathType Leaf)) {
    throw "未找到 $Managed\Game.dll，请确认 $GameDir 是 SimplePlanes 2 游戏根目录。"
}

if ($Clean) {
    $obj = Join-Path $Root "obj"
    $bin = Join-Path $Root "bin"
    if (Test-Path -LiteralPath $obj) { Remove-Item -LiteralPath $obj -Recurse -Force }
    if (Test-Path -LiteralPath $bin) { Remove-Item -LiteralPath $bin -Recurse -Force }
}

$project = Join-Path $Root "SimpleTranslation.csproj"
Write-Host "Building $project"
dotnet build $project -c Release "-p:SP2GameDir=$GameDir"

$dll = Join-Path $Root "bin\Release\SimpleTranslation.dll"
if (-not (Test-Path -LiteralPath $dll -PathType Leaf)) {
    throw "构建完成但未找到输出：$dll"
}

$outDir = Join-Path $Root "build"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$outDll = Join-Path $outDir "SimpleTranslation.dll"
Copy-Item -LiteralPath $dll -Destination $outDll -Force

$hash = (Get-FileHash -LiteralPath $outDll -Algorithm SHA256).Hash
Write-Host ""
Write-Host "Built: $outDll"
Write-Host "SHA256: $hash"
