# SimpleTranslation installer.
# Installs the built DLL into <GameRoot>/BepInEx/plugins/SimpleTranslation and
# disables any duplicate SimpleTranslation DLLs so BepInEx does not load twice.
[CmdletBinding()]
param(
    [Alias("Root", "GameDir")]
    [string]$GameRoot = "",
    [string]$DllPath = "",
    [switch]$NoBackup
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path

function Resolve-Sp2GameRootCandidate {
    param([string]$PathValue)

    if ([string]::IsNullOrWhiteSpace($PathValue)) {
        return ""
    }

    $candidate = $PathValue.Trim().TrimEnd('\', '/')

    if (Test-Path -LiteralPath $candidate -PathType Container) {
        if (Test-Path -LiteralPath (Join-Path $candidate "SimplePlanes 2.exe") -PathType Leaf) {
            return (Resolve-Path -LiteralPath $candidate).Path
        }
    }

    if ((Split-Path -Leaf $candidate) -eq "BepInEx") {
        $parent = Split-Path -Parent $candidate
        if (Test-Path -LiteralPath (Join-Path $parent "SimplePlanes 2.exe") -PathType Leaf) {
            return (Resolve-Path -LiteralPath $parent).Path
        }
    }

    if (Test-Path -LiteralPath ([IO.Path]::Combine($candidate, "BepInEx", "core", "BepInEx.dll")) -PathType Leaf) {
        return (Resolve-Path -LiteralPath $candidate).Path
    }

    return ""
}

function Resolve-GameRoot {
    param([string]$Requested)

    if (-not [string]::IsNullOrWhiteSpace($Requested)) {
        $resolved = Resolve-Sp2GameRootCandidate $Requested
        if (-not [string]::IsNullOrWhiteSpace($resolved)) {
            return $resolved
        }

        throw "游戏目录无效：$Requested。请传入 SimplePlanes 2 游戏根目录或它的 BepInEx 目录。"
    }

    $candidates = New-Object System.Collections.Generic.List[string]
    if (-not [string]::IsNullOrWhiteSpace($env:SP2_GAME_DIR)) {
        $candidates.Add($env:SP2_GAME_DIR)
    }

    # Prefer real Steam installs; the sp2本体 folder next to this repo is a
    # development copy and must not be picked first (it is not what the player
    # actually launches).
    $candidates.Add("D:\program\Steam\steamapps\common\SimplePlanes 2")
    $candidates.Add("D:\SteamLibrary\steamapps\common\SimplePlanes 2")
    $candidates.Add("C:\Program Files (x86)\Steam\steamapps\common\SimplePlanes 2")
    $candidates.Add("C:\Program Files\Steam\steamapps\common\SimplePlanes 2")
    $candidates.Add(([IO.Path]::Combine($Root, "..", "..", "sp2本体", "SimplePlanes 2")))
    $candidates.Add(([IO.Path]::Combine($Root, "..", "sp2本体", "SimplePlanes 2")))

    foreach ($candidate in $candidates) {
        $resolved = Resolve-Sp2GameRootCandidate $candidate
        if (-not [string]::IsNullOrWhiteSpace($resolved)) {
            return $resolved
        }
    }

    throw "找不到 SimplePlanes 2 游戏目录。请用 -GameRoot 指定，或设置环境变量 SP2_GAME_DIR。"
}

$game = Resolve-GameRoot $GameRoot
$bepInExDll = Join-Path $game "BepInEx\core\BepInEx.dll"
if (-not (Test-Path -LiteralPath $bepInExDll -PathType Leaf)) {
    throw "未找到 BepInEx：$bepInExDll。请先安装 BepInEx 5。"
}

$process = Get-Process -Name "SimplePlanes 2" -ErrorAction SilentlyContinue
if ($process) {
    throw "SimplePlanes 2 正在运行，请先完全退出游戏再安装。"
}

if ([string]::IsNullOrWhiteSpace($DllPath)) {
    $DllPath = Join-Path $Root "build\SimpleTranslation.dll"
}

if (-not (Test-Path -LiteralPath $DllPath -PathType Leaf)) {
    throw "未找到待安装 DLL：$DllPath。请先运行 build.ps1 或 build.sh。"
}

$plugins = Join-Path $game "BepInEx\plugins"
$targetDir = Join-Path $plugins "SimpleTranslation"
$targetDll = Join-Path $targetDir "SimpleTranslation.dll"

# Reads the assembly version (build.sh injects / MSBuild writes it from <Version>).
# Old builds before 0.2.7 have no assembly version and report 0.0.0.0.
function Get-DllVersion {
    param([string]$PathValue)

    if ([string]::IsNullOrWhiteSpace($PathValue) -or
        -not (Test-Path -LiteralPath $PathValue -PathType Leaf)) {
        return "未安装"
    }

    try {
        $name = [System.Reflection.AssemblyName]::GetAssemblyName($PathValue)
        if ($name -and $name.Version) {
            $version = $name.Version.ToString()
            if ($version -eq "0.0.0.0") {
                return "0.0.0.0（旧构建，未写版本号）"
            }

            return $version
        }
    }
    catch {
        # Fall through to the Win32 version resource.
    }

    try {
        $info = (Get-Item -LiteralPath $PathValue).VersionInfo
        if (-not [string]::IsNullOrWhiteSpace($info.FileVersion)) {
            return $info.FileVersion
        }

        if (-not [string]::IsNullOrWhiteSpace($info.ProductVersion)) {
            return $info.ProductVersion
        }
    }
    catch {
        # Ignore and report unknown below.
    }

    return "未知"
}

Write-Host "游戏目录：$game"
Write-Host "已安装版本：$(Get-DllVersion $targetDll)"
Write-Host "本次安装版本：$(Get-DllVersion $DllPath)"

# Backups must live OUTSIDE BepInEx/plugins: BepInEx recursively loads every
# DLL under plugins, so a backup folder inside it would load the old version too.
if (-not $NoBackup -and (Test-Path -LiteralPath $targetDir -PathType Container)) {
    $stamp = Get-Date -Format "yyyyMMdd-HHmmss"
    $backupRoot = Join-Path $game "BepInEx\SimpleTranslation-backups"
    New-Item -ItemType Directory -Force -Path $backupRoot | Out-Null
    $backup = Join-Path $backupRoot $stamp
    Copy-Item -LiteralPath $targetDir -Destination $backup -Recurse -Force
    Write-Host "已备份旧插件目录到：$backup"
}

Get-ChildItem -LiteralPath $plugins -Recurse -File -Filter "SimpleTranslation*.dll" -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -ne $targetDll } |
    ForEach-Object {
        $disabled = $_.FullName + ".disabled"
        Move-Item -LiteralPath $_.FullName -Destination $disabled -Force
        Write-Host "已禁用重复 DLL：$($_.FullName)"
    }

New-Item -ItemType Directory -Force -Path $targetDir | Out-Null
Copy-Item -LiteralPath $DllPath -Destination $targetDll -Force

$hash = (Get-FileHash -LiteralPath $targetDll -Algorithm SHA256).Hash
Write-Host ""
Write-Host "已安装：$targetDll"
Write-Host "当前版本：$(Get-DllVersion $targetDll)"
Write-Host "请确认这就是你实际启动的游戏目录：$game"
Write-Host "SHA256：$hash"
Write-Host "启动游戏后按 F9 打开设置；配置文件位于 $game\BepInEx\config\com.sp2.simpletranslation.cfg"
