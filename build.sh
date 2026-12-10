#!/usr/bin/env bash
# Linux/CI build for SimpleTranslation using the Roslyn csc shipped with the
# .NET SDK. The game assemblies are reference-only (never copied to output).
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
GAME_ROOT="${SP2_GAME_DIR:-$ROOT/../../sp2本体/SimplePlanes 2}"
MANAGED="$GAME_ROOT/SimplePlanes 2_Data/Managed"
BEPINEX="$GAME_ROOT/BepInEx/core"
OUT_DIR="$ROOT/build"
OUT_DLL="$OUT_DIR/SimpleTranslation.dll"

if [[ ! -f "$MANAGED/Game.dll" ]]; then
  echo "Game assemblies not found at: $MANAGED" >&2
  echo "Set SP2_GAME_DIR to the folder containing 'SimplePlanes 2.exe'." >&2
  exit 1
fi

mkdir -p "$OUT_DIR"

LOCAL_DOTNET="$ROOT/../PYToFT/.tools/dotnet/usr/lib/dotnet"
if [[ -x "$LOCAL_DOTNET/dotnet" ]]; then
  export DOTNET_ROOT="$LOCAL_DOTNET"
  export PATH="$LOCAL_DOTNET:$PATH"
  export LD_LIBRARY_PATH="$LOCAL_DOTNET/../x86_64-linux-gnu:$LOCAL_DOTNET:${LD_LIBRARY_PATH:-}"
fi

DOTNET_CMD="$(command -v dotnet || true)"
CSC=""
if [[ -n "$DOTNET_CMD" ]]; then
  DOTNET_REAL="$(readlink -f "$DOTNET_CMD")"
  SEARCH_ROOTS=(
    "${DOTNET_ROOT:-}"
    "$(dirname "$DOTNET_REAL")/.."
    "$(dirname "$DOTNET_REAL")/../lib/dotnet"
    "/usr/share/dotnet"
    "/usr/lib/dotnet"
  )
  for r in "${SEARCH_ROOTS[@]}"; do
    [[ -z "$r" ]] && continue
    if [[ -d "$r/sdk" ]]; then
      CSC="$(find "$r/sdk" -path '*/Roslyn/bincore/csc.dll' 2>/dev/null | sort -V | tail -n 1 || true)"
      [[ -n "$CSC" ]] && break
    fi
  done
fi

if [[ -z "$DOTNET_CMD" || -z "$CSC" ]]; then
  echo "Roslyn csc.dll was not found. Install a .NET SDK and make dotnet available on PATH." >&2
  exit 1
fi

export DOTNET_CLI_HOME="${DOTNET_CLI_HOME:-/tmp/simpletranslation-dotnet-home}"
export NUGET_PACKAGES="${NUGET_PACKAGES:-/tmp/simpletranslation-nuget}"
mkdir -p "$DOTNET_CLI_HOME" "$NUGET_PACKAGES"

SOURCES=()
while IFS= read -r -d '' f; do SOURCES+=("$f"); done < <(find "$ROOT/src" -name '*.cs' -print0 | sort -z)

if [[ ${#SOURCES[@]} -eq 0 ]]; then
  echo "No .cs sources under $ROOT/src" >&2
  exit 1
fi

# [assembly: AssemblyVersion]/FileVersion for install.ps1 (it reports the
# installed vs. incoming plugin version by reading the DLL metadata; csc does
# not read the .csproj <Version>, so the constant in Plugin.cs is the source).
PLUGIN_VERSION="$(sed -n 's/.*PluginVersion[[:space:]]*=[[:space:]]*"\([0-9][0-9.]*\)".*/\1/p' "$ROOT/src/Plugin.cs" | head -n1)"
if [[ -z "$PLUGIN_VERSION" ]]; then
  echo "Could not read PluginVersion from src/Plugin.cs" >&2
  exit 1
fi

# csc (unlike MSBuild) does not read <Version> from the .csproj. Inject the
# assembly/file version so install.ps1 can show installed vs. incoming version.
ASSEMBLY_INFO="$OUT_DIR/AssemblyInfo.g.cs"
trap 'rm -f "$ASSEMBLY_INFO"' EXIT
cat > "$ASSEMBLY_INFO" <<EOF
[assembly: System.Reflection.AssemblyVersion("$PLUGIN_VERSION.0")]
[assembly: System.Reflection.AssemblyFileVersion("$PLUGIN_VERSION.0")]
EOF
SOURCES+=("$ASSEMBLY_INFO")

ARGS=(
  -nologo -target:library "-out:$OUT_DLL" -langversion:latest -nostdlib+ -optimize+ -deterministic
  "-reference:$MANAGED/mscorlib.dll"
  "-reference:$MANAGED/netstandard.dll"
  "-reference:$MANAGED/System.dll"
  "-reference:$MANAGED/System.Core.dll"
  "-reference:$MANAGED/System.Runtime.dll"
  "-reference:$MANAGED/System.Net.Http.dll"
  "-reference:$MANAGED/System.Xml.dll"
  "-reference:$MANAGED/System.Xml.Linq.dll"
  "-reference:$BEPINEX/BepInEx.dll"
  "-reference:$BEPINEX/0Harmony.dll"
  "-reference:$MANAGED/UnityEngine.dll"
  "-reference:$MANAGED/UnityEngine.CoreModule.dll"
  "-reference:$MANAGED/UnityEngine.IMGUIModule.dll"
  "-reference:$MANAGED/UnityEngine.InputLegacyModule.dll"
  "-reference:$MANAGED/UnityEngine.ImageConversionModule.dll"
  "-reference:$MANAGED/UnityEngine.TextRenderingModule.dll"
  "-resource:$ROOT/res/Translation.png,SimpleTranslation.Translation.png"
  "-reference:$MANAGED/UnityEngine.TextCoreFontEngineModule.dll"
  "-reference:$MANAGED/UnityEngine.UI.dll"
  "-reference:$MANAGED/UnityEngine.UIModule.dll"
  "-reference:$MANAGED/Unity.TextMeshPro.dll"
  "-reference:$MANAGED/Game.dll"
  "-reference:$MANAGED/Jundroo.Common.dll"
  "-reference:$MANAGED/Jundroo.Packages.dll"
  "-reference:$MANAGED/Newtonsoft.Json.dll"
)

"$DOTNET_CMD" "$CSC" "${ARGS[@]}" "${SOURCES[@]}"

echo "Built: $OUT_DLL"
