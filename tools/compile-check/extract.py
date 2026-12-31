"""標準入力の Unity エディタ tar から参照 DLL と uGUI ソースだけを取り出す。
必要なフォルダをすべて通り過ぎたら、残り（PlaybackEngines 等の数 GB）を読まずに終了する。"""
import os
import sys
import tarfile

BASE = "Editor/Data/"
WANTED = [
    BASE + "Managed/UnityEngine/",
    BASE + "NetStandard/ref/",
    BASE + "NetStandard/compat/",
    BASE + "Resources/PackageManager/BuiltInPackages/com.unity.ugui/Runtime/",
]


def main(dest):
    seen = set()
    with tarfile.open(fileobj=sys.stdin.buffer, mode="r|") as tar:
        for m in tar:
            name = m.name[2:] if m.name.startswith("./") else m.name
            hit = next((w for w in WANTED if (name + "/").startswith(w)), None)
            if hit is None:
                if len(seen) == len(WANTED):
                    break
                continue
            seen.add(hit)
            if m.isfile():
                m.name = name
                tar.extract(m, dest, filter="data")
    if len(seen) != len(WANTED):
        sys.exit("見つからないフォルダ: %s" % sorted(set(WANTED) - seen))
    open(os.path.join(dest, ".complete"), "w").close()
    sys.stdout.flush()
    os._exit(0)  # 上流（curl/xz）を待たずに終わる


main(sys.argv[1])
