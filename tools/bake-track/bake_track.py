#!/usr/bin/env python3
"""ベース動画の「貼り先」四隅を追跡し、BakedCornerSource 用の track.json を書き出す（方式C・docs/03）。

  平面追跡 : bake_track.py in.mov --pick                     最初のフレームで四隅をクリック（左下→右下→右上→左上）
            bake_track.py in.mov --quad 480,810 1440,810 1440,270 480,270   画素座標（左上原点）で指定
  マーカー : bake_track.py in.mov --aruco-ids 0 1 2 3        4 枚の中心を 左下 右下 右上 左上 とする
            bake_track.py in.mov --aruco-id 0 --expand 1.5   1 枚の四隅を中心から 1.5 倍に広げて使う

可変フレームレート（iPhone など）でもズレないよう、各フレームの実時刻で追跡してから --fps の等間隔へ並べ直す。
"""
import argparse
import json
import sys

import cv2
import numpy as np

MIN_POINTS = 10
LK = dict(winSize=(21, 21), maxLevel=4,
          criteria=(cv2.TERM_CRITERIA_EPS | cv2.TERM_CRITERIA_COUNT, 30, 0.01))


def frames(path):
    """(実時刻[秒], BGR) を順に返す。先頭フレームを 0 秒とする。"""
    cap = cv2.VideoCapture(path, cv2.CAP_FFMPEG)
    if not cap.isOpened():
        sys.exit(f"動画を開けません: {path}")
    nominal = cap.get(cv2.CAP_PROP_FPS) or 30.0
    first, prev = None, None
    while True:
        ok, img = cap.read()
        if not ok:
            break
        t = cap.get(cv2.CAP_PROP_POS_MSEC) / 1000.0
        first = t if first is None else first
        t -= first
        if prev is not None and t <= prev:      # 時刻が取れない形式は公称 fps で補う
            t = prev + 1.0 / nominal
        prev = t
        yield t, img
    cap.release()


def quad_ok(q, prev, size):
    """凸で、つぶれておらず、前フレームから面積が急変していない四角形か。"""
    if not np.isfinite(q).all() or not cv2.isContourConvex(q.astype(np.float32)):
        return False
    area = cv2.contourArea(q.astype(np.float32))
    if area < 1e-4 * size[0] * size[1]:
        return False
    if prev is not None:
        ratio = area / max(cv2.contourArea(prev.astype(np.float32)), 1.0)
        if not 0.5 < ratio < 2.0:
            return False
    return True


class PlanarTracker:
    """四角形の中の特徴点を LK で追い、基準フレームからのホモグラフィで四隅を求める。見失ったら SIFT で復帰する。"""

    def __init__(self, gray, quad):
        self.size = (gray.shape[1], gray.shape[0])
        self.sift = cv2.SIFT_create(2000)
        self.home_quad = quad.copy()
        self.home_kp, self.home_desc = self.sift.detectAndCompute(gray, self.mask(quad))
        self.seed(gray, quad)
        if len(self.ref) < MIN_POINTS:
            sys.exit(f"四角形の中に追跡できる模様が足りません（{len(self.ref)} 点）。マーカーを使うか、範囲を見直してください。")

    def mask(self, quad):
        m = np.zeros((self.size[1], self.size[0]), np.uint8)
        cv2.fillConvexPoly(m, np.round(quad).astype(np.int32), 255)
        return m

    def seed(self, gray, quad):
        pts = cv2.goodFeaturesToTrack(gray, 400, 0.01, 7, mask=self.mask(quad))
        self.ref = np.empty((0, 1, 2), np.float32) if pts is None else pts.astype(np.float32)
        self.cur, self.ref_quad, self.quad, self.prev = self.ref.copy(), quad.copy(), quad.copy(), gray
        self.seeded = len(self.ref)

    def step(self, gray):
        q = self.flow(gray) if self.quad is not None else None
        if q is None:
            q = self.recover(gray)
            if q is None:
                self.quad, self.prev = None, gray
                return None
            self.seed(gray, q)
            return q
        self.quad, self.prev = q, gray
        if len(self.ref) < max(MIN_POINTS * 2, self.seeded * 0.4):   # 点が減ったら現在位置で取り直す
            self.seed(gray, q)
        return q

    def flow(self, gray):
        if len(self.cur) < MIN_POINTS:
            return None
        nxt, st, _ = cv2.calcOpticalFlowPyrLK(self.prev, gray, self.cur, None, **LK)
        back, st2, _ = cv2.calcOpticalFlowPyrLK(gray, self.prev, nxt, None, **LK)
        good = (st.ravel() == 1) & (st2.ravel() == 1) & (np.linalg.norm(back - self.cur, axis=2).ravel() < 1.0)
        if good.sum() < MIN_POINTS:
            return None
        ref, cur = self.ref[good], nxt[good]
        h, inl = cv2.findHomography(ref, cur, cv2.RANSAC, 2.0)
        if h is None or inl.sum() < MIN_POINTS or inl.mean() < 0.4:
            return None
        q = cv2.perspectiveTransform(self.ref_quad[None], h)[0]
        if not quad_ok(q, self.quad, self.size):
            return None
        keep = inl.ravel() == 1
        self.ref, self.cur = ref[keep], cur[keep]
        return q

    def recover(self, gray):
        if self.home_desc is None or len(self.home_kp) < MIN_POINTS:
            return None
        kp, desc = self.sift.detectAndCompute(gray, None)
        if desc is None or len(kp) < MIN_POINTS:
            return None
        pairs = cv2.BFMatcher().knnMatch(self.home_desc, desc, k=2)
        m = [p[0] for p in pairs if len(p) == 2 and p[0].distance < 0.7 * p[1].distance]
        if len(m) < MIN_POINTS * 2:
            return None
        src = np.float32([self.home_kp[x.queryIdx].pt for x in m])
        dst = np.float32([kp[x.trainIdx].pt for x in m])
        h, inl = cv2.findHomography(src, dst, cv2.RANSAC, 3.0)
        if h is None or inl.sum() < MIN_POINTS * 2:
            return None
        q = cv2.perspectiveTransform(self.home_quad[None], h)[0]
        return q if quad_ok(q, None, self.size) else None


def aruco_detector(name):
    d = getattr(cv2.aruco, name, None)
    if d is None:
        sys.exit(f"不明な ArUco 辞書: {name}")
    p = cv2.aruco.DetectorParameters()
    p.cornerRefinementMethod = cv2.aruco.CORNER_REFINE_SUBPIX
    return cv2.aruco.ArucoDetector(cv2.aruco.getPredefinedDictionary(d), p)


def aruco_quad(det, gray, a):
    corners, ids, _ = det.detectMarkers(gray)
    if ids is None:
        return None
    found = {int(i): c.reshape(4, 2) for i, c in zip(np.asarray(ids).ravel(), corners)}   # 左上 右上 右下 左下
    if a.aruco_id is not None:
        if a.aruco_id not in found:
            return None
        c = found[a.aruco_id]
        if a.expand == 1.0:
            return np.float32([c[3], c[2], c[1], c[0]])
        e = (a.expand - 1.0) / 2.0          # マーカー平面上で拡大（遠近を保つ）
        sq = np.float32([[[-e, 1 + e], [1 + e, 1 + e], [1 + e, -e], [-e, -e]]])
        return cv2.perspectiveTransform(sq, unit_to(c))[0]
    if any(i not in found for i in a.aruco_ids):
        return None
    centre = np.float32([[[0.5, 0.5]]])
    return np.float32([cv2.perspectiveTransform(centre, unit_to(found[i]))[0, 0] for i in a.aruco_ids])


def unit_to(c):
    return cv2.getPerspectiveTransform(np.float32([[0, 0], [1, 0], [1, 1], [0, 1]]), c.astype(np.float32))


def pick(img):
    names, pts = ["左下", "右下", "右上", "左上"], []
    print("四隅を 左下 → 右下 → 右上 → 左上 の順にクリックし、Enter で確定（Backspace で 1 つ戻す・Esc で中止）")

    def on(ev, x, y, *_):
        if ev == cv2.EVENT_LBUTTONDOWN and len(pts) < 4:
            print(f"  {names[len(pts)]}: {x},{y}")
            pts.append((x, y))

    cv2.namedWindow("pick", cv2.WINDOW_NORMAL)
    cv2.setMouseCallback("pick", on)
    while True:
        v = img.copy()
        for i, p in enumerate(pts):
            cv2.circle(v, p, 8, (0, 90, 255), 2)
            if i:
                cv2.line(v, pts[i - 1], p, (0, 90, 255), 2)
        cv2.imshow("pick", v)
        k = cv2.waitKey(30) & 0xFF
        if k in (10, 13) and len(pts) == 4:
            break
        if k in (8, 127) and pts:
            pts.pop()
        if k == 27:
            sys.exit("中止しました。")
    cv2.destroyAllWindows()
    return np.float32(pts)


def track(a):
    times, quads, tracker, size = [], [], None, None
    det = aruco_detector(a.dict) if (a.aruco_ids or a.aruco_id is not None) else None
    for t, img in frames(a.video):
        size = size or (img.shape[1], img.shape[0])
        gray = cv2.cvtColor(img, cv2.COLOR_BGR2GRAY)
        q = None
        if det is not None:
            q = aruco_quad(det, gray, a)
        elif tracker is None:
            if t >= a.start - 1e-6:
                q = pick(img) if a.pick else np.float32(a.quad)
                if not quad_ok(q, None, size):
                    sys.exit("四隅の順番か位置が不正です（左下→右下→右上→左上）。")
                tracker = PlanarTracker(gray, q)
        else:
            q = tracker.step(gray)
        times.append(t)
        quads.append(np.full((4, 2), np.nan) if q is None else q.astype(np.float64))
        if len(times) % 120 == 0:
            print(f"  {len(times)} フレーム（{t:.1f} 秒）", file=sys.stderr)
    if not times:
        sys.exit("フレームを読めませんでした。")
    return np.array(times), np.array(quads), size


def finish(times, quads, size, a):
    """欠けの補間・平滑化・等間隔化・フェードを行い、(四隅[正規化・左下原点], hide) を返す。"""
    seen = np.isfinite(quads[:, 0, 0])
    if not seen.any():
        sys.exit("一度も検出できませんでした。")
    n = int(np.floor(times[-1] * a.fps + 1e-6)) + 1
    grid = np.arange(n) / a.fps
    ts, qs = times[seen], quads[seen].reshape(-1, 8)

    # 隣り合う検出の間が max-gap 以下なら補間、超えたら「見失い」
    right = np.clip(np.searchsorted(ts, grid - 1e-9), 0, len(ts) - 1)
    left = np.clip(np.searchsorted(ts, grid + 1e-9, side="right") - 1, 0, len(ts) - 1)
    tol = a.max_gap + 1e-9
    visible = (ts[right] - ts[left] <= tol) & (grid >= ts[0] - tol) & (grid <= ts[-1] + tol)
    out = np.stack([np.interp(grid, ts, qs[:, k]) for k in range(8)], axis=1)
    if a.smooth > 0:                       # 前後対称＝遅れの出ない平滑化。見失いをまたいで混ぜない
        sigma, r = a.smooth * a.fps, int(np.ceil(3 * a.smooth * a.fps))
        raw, seg = out.copy(), np.cumsum(np.r_[0, np.diff(visible.astype(int)) != 0])
        for i in range(n):
            m = min(r, i, n - 1 - i)       # 端でも窓を対称に保つ
            j = np.arange(i - m, i + m + 1)
            w = np.exp(-0.5 * ((j - i) / sigma) ** 2) * (seg[j] == seg[i])
            w = np.minimum(w, w[::-1])
            out[i] = (raw[j] * w[:, None]).sum(0) / w.sum()

    hide = np.zeros(n)
    if not visible.all():                  # 見失いの前後に fade 秒かけて消す・出す（消えた時点で完全に 0）
        lost = grid[~visible]
        k = np.clip(np.searchsorted(lost, grid), 0, len(lost) - 1)
        d = np.minimum(np.abs(lost[k] - grid), np.abs(lost[np.maximum(k - 1, 0)] - grid))
        hide = np.clip(1.0 - d / a.fade, 0, 1) if a.fade > 0 else (~visible).astype(float)
    q = out.reshape(n, 4, 2) / np.array(size, float)
    q[:, :, 1] = 1.0 - q[:, :, 1]
    return q, hide, seen


def write_json(path, q, hide, fps):
    r = lambda p: [round(float(p[0]), 5), round(float(p[1]), 5)]
    rows = []
    for c, h in zip(q, hide):
        f = dict(bl=r(c[0]), br=r(c[1]), tr=r(c[2]), tl=r(c[3]))
        if h > 0:
            f["hide"] = round(float(h), 3)
        rows.append("    " + json.dumps(f))
    fps = int(fps) if float(fps).is_integer() else fps
    with open(path, "w", encoding="utf-8") as fp:
        fp.write('{\n  "fps": %s,\n  "frames": [\n%s\n  ]\n}\n' % (fps, ",\n".join(rows)))


def write_preview(a, q, hide, size):
    s = min(1.0, 960 / size[0])
    wh = (int(size[0] * s) // 2 * 2, int(size[1] * s) // 2 * 2)
    out = cv2.VideoWriter(a.preview, cv2.VideoWriter_fourcc(*"mp4v"), a.fps, wh)
    src, n = frames(a.video), 0
    cur = next(src)
    nxt = next(src, None)
    while n < len(q):
        while nxt is not None and nxt[0] <= n / a.fps + 1e-6:
            cur, nxt = nxt, next(src, None)
        img = cv2.resize(cur[1], wh)
        p = np.round(np.stack([q[n, :, 0], 1 - q[n, :, 1]], 1) * wh).astype(np.int32)
        v = 1 - hide[n]
        cv2.polylines(img, [p], True, (0, int(220 * v), int(255 * (1 - v))), 2, cv2.LINE_AA)
        cv2.circle(img, tuple(int(x) for x in p[0]), 6, (0, 90, 255), -1)      # 橙丸＝左下
        out.write(img)
        n += 1
    out.release()


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("video")
    p.add_argument("-o", "--out", default="track.json")
    how = p.add_mutually_exclusive_group(required=True)
    how.add_argument("--pick", action="store_true", help="画面で四隅をクリックして平面追跡")
    how.add_argument("--quad", nargs=4, metavar="X,Y", help="四隅の画素座標で平面追跡（左下 右下 右上 左上）")
    how.add_argument("--aruco-ids", nargs=4, type=int, metavar="ID", help="4 枚のマーカー（左下 右下 右上 左上）")
    how.add_argument("--aruco-id", type=int, metavar="ID", help="1 枚のマーカーの四隅")
    p.add_argument("--dict", default="DICT_4X4_50", help="ArUco 辞書（既定 DICT_4X4_50）")
    p.add_argument("--expand", type=float, default=1.0, help="--aruco-id の拡大率")
    p.add_argument("--start", type=float, default=0.0, help="平面追跡を始める時刻（秒・それ以前は非表示）")
    p.add_argument("--fps", type=float, default=60.0, help="track.json の fps（既定 60）")
    p.add_argument("--smooth", type=float, default=0.03, help="平滑化の強さ（秒・0 で無効）")
    p.add_argument("--max-gap", type=float, default=0.25, help="この秒数までの見失いは補間で埋める")
    p.add_argument("--fade", type=float, default=0.2, help="見失い前後のフェード（秒）")
    p.add_argument("--preview", help="確認用の動画（mp4）を書き出す")
    a = p.parse_args()
    if a.quad:
        try:
            a.quad = [tuple(float(v) for v in s.split(",")) for s in a.quad]
            assert all(len(c) == 2 for c in a.quad)
        except (ValueError, AssertionError):
            p.error("--quad は X,Y を 4 組で指定してください")
    if a.fps <= 0:
        p.error("--fps は正の値にしてください")

    times, quads, size = track(a)
    q, hide, seen = finish(times, quads, size, a)
    write_json(a.out, q, hide, a.fps)
    print(f"{a.out}: {len(q)} フレーム（{a.fps:g} fps）/ 検出 {seen.sum()}/{len(seen)} / 非表示・フェード {int((hide > 0).sum())}")
    if a.preview:
        write_preview(a, q, hide, size)
        print(f"確認用動画: {a.preview}")


if __name__ == "__main__":
    main()
