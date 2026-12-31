# 四隅のベイク（ベース動画 → `track.json`）

ベース動画の「貼り先」を追跡し、`BakedCornerSource` が読む `track.json` を書き出す（方式C・`docs/03`）。

```bash
cd tools/bake-track
python3 -m venv .venv && .venv/bin/pip install -r requirements.txt      # 初回だけ

# 平面追跡：最初のフレームで四隅をクリック（左下 → 右下 → 右上 → 左上、Enter で確定）
.venv/bin/python bake_track.py ../../RewriteReality/Assets/_Test/IMG_0016.MOV --pick \
  --preview preview.mp4 -o ../../RewriteReality/Assets/StreamingAssets/track.json
```

| 方法 | 使いどころ |
|---|---|
| `--pick` / `--quad X,Y ×4` | マーカー無し。貼り先に**模様・文字・ポスター**などがある平面（無地の壁やモニタ画面は不可） |
| `--aruco-ids 0 1 2 3` | 四隅にマーカーを貼って撮影（左下 右下 右上 左上 の順）。最も正確 |
| `--aruco-id 0 --expand 1.5` | マーカー 1 枚の四隅を基準に広げる |

- 先に `--preview` の動画で枠のズレを確認する（橙の丸＝左下）。
- iPhone などの**可変フレームレート**にも対応（実時刻で追跡し、60fps の等間隔に並べ直す）。
- `--max-gap`（0.25 秒）までの見失いは補間、それ以上は `hide` を書いて Unity 側でフェードアウトする。
- 追跡の開始を遅らせるときは `--start 秒`（それ以前は非表示）。ゆれが残るなら `--smooth 0.06` など。
- 動画が複数あるときは、動画ごとに別名で書き出し（例 `clipA.track.json`）、`ShowTimeline` の `_library` の **Track** にその
  ファイル名を入れる。最下段のクリップに合わせて自動で切り替わる（空なら既定の `track.json`）。

動作確認：`python test_bake.py`（正解の分かる合成動画で誤差を測る・要 ffmpeg・約 15 秒）。
