#!/bin/bash
# Assets/ の C# を Unity 無しでコンパイル確認する（エディタ用・ビルド用の 2 通り）。エラー 0 なら終了コード 0。
set -uo pipefail
cd "$(dirname "$0")"
. ./common.sh
R="$REF/refs"; A="$(cd ../../RewriteReality/Assets && pwd)"
[ -n "$CSC" ] && ls "$R"/.ready-* >/dev/null 2>&1 || { echo "参照 DLL がありません。先に tools/compile-check/setup.sh を実行してください。"; exit 2; }
T="$(mktemp -d)"; trap 'rm -rf "$T"' EXIT; fail=0
find "$A" -name '*.cs' > "$T/all"
grep -v '/Editor/' "$T/all" > "$T/runtime"
run() { # <表示名> <define> <一覧> <参照フォルダ...>
  local name="$1" def="$2" list="$3"; shift 3
  csc_lib "$T/out.dll" "$def" "$@" -- "$list" > "$T/log"; local rc=$?
  local e w; e=$(grep 'error CS' "$T/log" | sort -u | wc -l); w=$(grep 'warning CS' "$T/log" | sort -u | wc -l)
  echo "[$name] $(wc -l < "$list") ファイル / エラー $e / 警告 $w"
  [ $rc -eq 0 ] || { fail=1; grep -v 'warning CS' "$T/log" | sort -u | sed "s|$A/|Assets/|" | head -40; }
  if [ "${SHOW_WARNINGS:-0}" = 1 ]; then grep 'warning CS' "$T/log" | sort -u | sed "s|$A/|Assets/|"; fi
}
run "ビルド用" "" "$T/runtime" "$R/std" "$R/engine" "$R/pkg"
run "エディタ用" "UNITY_EDITOR;UNITY_EDITOR_OSX" "$T/all" "$R/std" "$R/engine" "$R/editor" "$R/pkg"
exit $fail
