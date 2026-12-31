#!/usr/bin/env python3
"""正解の分かる合成動画（可変フレームレート・遮蔽あり）で bake_track.py の精度を確かめる。要 ffmpeg。"""
import json
import subprocess
import sys
import tempfile
from pathlib import Path

import cv2
import numpy as np

W, H, FPS, SEC = 1280, 720, 60, 4
HIDE = (2.0, 2.8)        # この間は板を隠す（秒）
TOOL = Path(__file__).with_name("bake_track.py")


def truth(t):
    """時刻 t の四隅（左下 右下 右上 左上・画素・左上原点）。"""
    base = np.float64([[-220, 140], [220, 140], [220, -140], [-220, -140]])
    a, s = 0.25 * np.sin(1.3 * t), 1 + 0.2 * np.sin(0.9 * t)
    r = np.array([[np.cos(a), -np.sin(a)], [np.sin(a), np.cos(a)]])
    q = base @ r.T * s + [640 + 180 * np.sin(1.1 * t), 360 + 80 * np.sin(1.7 * t)]
    q[2] += [25 * np.sin(2 * t), 18 * np.sin(1.5 * t)]     # 遠近の歪み
    return q


def board(aruco):
    rng = np.random.default_rng(1)
    img = cv2.resize(rng.integers(60, 200, (28, 44, 3), np.uint8), (880, 560), interpolation=cv2.INTER_CUBIC)
    if aruco:
        d = cv2.aruco.getPredefinedDictionary(cv2.aruco.DICT_4X4_50)
        img[:] = 255
        for i, (x, y) in enumerate([(120, 440), (760, 440), (760, 120), (120, 120)]):   # 中心
            img[y - 70:y + 70, x - 70:x + 70] = cv2.aruco.generateImageMarker(d, i, 140)[..., None]
    return img


def make(path, aruco, tmp):
    rng = np.random.default_rng(2)
    bg = cv2.GaussianBlur(rng.integers(0, 255, (H, W, 3), np.uint8), (0, 0), 6)
    b = board(aruco)
    h, w = b.shape[:2]
    src = np.float32([[0, h], [w, h], [w, 0], [0, 0]])
    raw = subprocess.Popen(
        ["ffmpeg", "-y", "-v", "error", "-f", "rawvideo", "-pix_fmt", "bgr24", "-s", f"{W}x{H}", "-r", str(FPS), "-i", "-",
         # 不規則に間引いて可変フレームレートにする
         "-vf", "select='not(eq(mod(n,7),3))*not(between(mod(n,50),30,33))'", "-fps_mode", "vfr",
         "-c:v", "libx264", "-crf", "16", "-pix_fmt", "yuv420p", str(path)], stdin=subprocess.PIPE)
    for i in range(FPS * SEC):
        t = i / FPS
        img = bg.copy()
        if not HIDE[0] <= t < HIDE[1]:
            m = cv2.getPerspectiveTransform(src, truth(t).astype(np.float32))
            cv2.warpPerspective(b, m, (W, H), img, cv2.INTER_AREA, cv2.BORDER_TRANSPARENT)
        noise = rng.integers(-4, 5, img.shape, np.int16)
        raw.stdin.write(np.clip(img + noise, 0, 255).astype(np.uint8).tobytes())
    raw.stdin.close()
    assert raw.wait() == 0


def aruco_truth(t):
    m = cv2.getPerspectiveTransform(np.float32([[0, 560], [880, 560], [880, 0], [0, 0]]), truth(t).astype(np.float32))
    c = np.float32([[[119.5, 439.5], [759.5, 439.5], [759.5, 119.5], [119.5, 119.5]]])
    return cv2.perspectiveTransform(c, m)[0]


def check(name, video, args, want, tmp):
    out = tmp / f"{name}.json"
    subprocess.run([sys.executable, str(TOOL), str(video), "-o", str(out), *args], check=True, stderr=subprocess.DEVNULL)
    d = json.loads(out.read_text())
    assert d["fps"] == FPS and FPS * SEC - 3 <= len(d["frames"]) <= FPS * SEC, len(d["frames"])
    errs = []
    for i, f in enumerate(d["frames"]):
        t, hide = i / FPS, f.get("hide", 0)
        if HIDE[0] + 0.05 < t < HIDE[1] - 0.05:
            assert hide == 1, f"{name}: {t:.2f}s で隠れていない ({hide})"
        elif t < HIDE[0] - 0.3 or t > HIDE[1] + 0.3:
            assert hide == 0, f"{name}: {t:.2f}s で不要に隠れている ({hide})"
        if hide < 1 and not HIDE[0] <= t < HIDE[1]:
            q = np.array([f["bl"], f["br"], f["tr"], f["tl"]]) * [W, H]
            q[:, 1] = H - q[:, 1]
            errs.append(np.abs(q - want(t)).max())
    print(f"{name}: 平均誤差 {np.mean(errs):.2f}px / 最大 {np.max(errs):.2f}px")
    assert np.mean(errs) < 1.0 and np.max(errs) < 4.0, f"{name}: 誤差が大きすぎます"


with tempfile.TemporaryDirectory() as d:
    tmp = Path(d)
    make(tmp / "plane.mp4", False, tmp)
    make(tmp / "aruco.mp4", True, tmp)
    check("平面追跡", tmp / "plane.mp4", ["--quad", *[f"{x},{y}" for x, y in truth(0)]], truth, tmp)
    check("ArUco 4枚", tmp / "aruco.mp4", ["--aruco-ids", "0", "1", "2", "3"], aruco_truth, tmp)
print("OK")
