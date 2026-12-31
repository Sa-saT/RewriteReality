#!/bin/bash
# Unity と同じ版の参照 DLL を公式配布から用意する（Linux / Claude Code クラウド用・初回だけ数分）。
# 参照 DLL は $UNITY_REF_DIR（既定 /opt/unity-ref）に置き、リポジトリには入れない（再配布不可のため）。
set -euo pipefail
cd "$(dirname "$0")"
EDITOR_VER=6000.0.33f1
EDITOR_REV=433b0a79340b
command -v python3 >/dev/null || { echo "python3 が必要です"; exit 1; }
command -v dotnet >/dev/null || { apt-get update -qq || true; DEBIAN_FRONTEND=noninteractive apt-get install -y -qq dotnet-sdk-8.0 >/dev/null; }
. ./common.sh

if [ -f "$REF/refs/.ready-$EDITOR_VER" ]; then echo "[setup] 準備済み: $REF/refs"; exit 0; fi
W="$REF/work"; R="$REF/refs"
rm -rf "$W" "$R"; mkdir -p "$W/ed" "$W/pkg" "$R"/{std,engine,editor,pkg}

echo "[setup] パッケージ取得"
unity() { mkdir -p "$W/pkg/$1"; curl -sSfL --retry 3 "https://download.packages.unity.com/com.unity.$1/-/com.unity.$1-$2.tgz" | tar xz -C "$W/pkg/$1" --strip-components=1 "${@:3}"; }
kei()   { mkdir -p "$W/pkg/$1"; curl -sSfL --retry 3 "https://registry.npmjs.org/jp.keijiro.$1/-/jp.keijiro.$1-$2.tgz" | tar xz -C "$W/pkg/$1" --strip-components=1; }
# 版は RewriteReality/Packages/packages-lock.json に合わせる
unity inputsystem 1.11.2 package/InputSystem
unity mathematics 1.3.2 package/Unity.Mathematics
unity burst 1.8.21 package/Runtime package/Unity.Burst.Unsafe.dll
kei klak.ndi 2.1.6; kei klak.syphon 1.0.4; kei minis 1.3.2; kei osc-jack 2.0.0; kei rtmidi 2.2.0

echo "[setup] Unity $EDITOR_VER から参照 DLL だけ抽出（4.5GB をストリーム処理）"
curl -sSf --retry 3 "https://download.unity3d.com/download_unity/$EDITOR_REV/LinuxEditorInstaller/Unity-$EDITOR_VER.tar.xz" \
  2>/dev/null | xz -dc -T0 2>/dev/null | python3 -I extract.py "$W/ed" || [ -f "$W/ed/.complete" ] \
  || { echo "[setup] 参照 DLL の抽出に失敗"; exit 1; }
D="$W/ed/Editor/Data"
cp "$D/NetStandard/ref/2.1.0/netstandard.dll" "$R/std/"
find "$D/NetStandard/compat/2.1.0/shims" -name '*.dll' -exec cp {} "$R/std/" \;
cp "$D"/Managed/UnityEngine/UnityEngine*.dll "$R/engine/"
cp "$D"/Managed/UnityEngine/UnityEditor*.dll "$R/editor/"
cp "$W/pkg/burst/Unity.Burst.Unsafe.dll" "$R/pkg/"

build() { # <名前> <追加define> <ソースフォルダ>
  local l; l="$(mktemp)"
  find "$3" -name '*.cs' ! -path '*/InputForUI/*' > "$l"
  csc_lib "$R/pkg/$1.dll" "$2" "$R/std" "$R/engine" "$R/pkg" -- "$l" > "$W/$1.log" \
    || { echo "[setup] $1 のビルドに失敗"; grep 'error CS' "$W/$1.log" | head; exit 1; }
  rm -f "$l"; echo "[setup]   $1"
}
IS=UNITY_INPUT_SYSTEM
build UnityEngine.UI    "" "$D/Resources/PackageManager/BuiltInPackages/com.unity.ugui/Runtime/UGUI"
build Unity.Mathematics "" "$W/pkg/mathematics/Unity.Mathematics"
build Unity.Burst       "" "$W/pkg/burst/Runtime"
build Unity.InputSystem "${IS}_ENABLE_VR;${IS}_ENABLE_XR;${IS}_ENABLE_PHYSICS;${IS}_ENABLE_PHYSICS2D;${IS}_ENABLE_UI;HAS_SET_LOCAL_POSITION_AND_ROTATION;${IS}_PROJECT_WIDE_ACTIONS;${IS}_PLATFORM_SCROLL_DELTA;${IS}_INPUT_MODULE_SCROLL_DELTA;${IS}_SENDPOINTERHOVERTOPARENT" "$W/pkg/inputsystem/InputSystem"
build RtMidi      "" "$W/pkg/rtmidi/Runtime"
build Minis       "" "$W/pkg/minis/Runtime"
build OscJack     "" "$W/pkg/osc-jack/Runtime"
build Klak.Syphon "" "$W/pkg/klak.syphon/Runtime"
build Klak.Ndi    "" "$W/pkg/klak.ndi/Runtime"
rm -rf "$W"
touch "$R/.ready-$EDITOR_VER"
echo "[setup] 完了: $R"
