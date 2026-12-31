# compile-check 共通：csc 呼び出しと define（setup.sh / check.sh から source する）
REF="${UNITY_REF_DIR:-/opt/unity-ref}"
CSC="$(ls -d /usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll 2>/dev/null | tail -1)"

DEFS="UNITY_6000_0_OR_NEWER;UNITY_6000_0;UNITY_6000;UNITY_6000_0_33"
for v in 5_3 5_4 5_5 5_6 2017_1 2017_2 2017_3 2017_4 2018_1 2018_2 2018_3 2018_4 2019_1 2019_2 2019_3 2019_4 \
         2020_1 2020_2 2020_3 2021_1 2021_2 2021_3 2022_1 2022_2 2022_3 2023_1 2023_2 2023_3; do
  DEFS="$DEFS;UNITY_${v}_OR_NEWER"
done
DEFS="$DEFS;UNITY_STANDALONE;UNITY_STANDALONE_OSX;PLATFORM_STANDALONE_OSX;ENABLE_INPUT_SYSTEM;ENABLE_MONO;NET_STANDARD;NET_STANDARD_2_0;NET_STANDARD_2_1;NETSTANDARD;NETSTANDARD2_1;CSHARP_7_3_OR_NEWER;PACKAGE_UGUI"

# csc_lib <出力dll> <追加define> <参照フォルダ...> -- <ソースの一覧ファイル>
csc_lib() {
  local out="$1" extra="$2"; shift 2
  local rsp; rsp="$(mktemp)"
  { echo "-nologo"; echo "-nostdlib+"; echo "-noconfig"; echo "-target:library"; echo "-unsafe+"; echo "-langversion:9.0"
    echo "-deterministic"; echo "-out:\"$out\""; echo "-define:$DEFS;$extra"; } > "$rsp"
  while [ "$1" != "--" ]; do
    find "$1" -maxdepth 1 -name '*.dll' ! -path "$out" -printf '-r:"%p"\n' >> "$rsp"; shift
  done
  shift
  sed 's/.*/"&"/' "$1" >> "$rsp"
  dotnet "$CSC" "@$rsp"; local rc=$?
  rm -f "$rsp"; return $rc
}
