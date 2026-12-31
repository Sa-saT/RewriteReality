# RewriteReality

リアルタイム・カメラ埋め込み VJ アプリ。事前に用意したベース動画の「指定した箇所」
（マーカー/トラッキングで追従する領域）に、ライブカメラ映像をリアルタイム合成し、
グリッチ等のエフェクトをかけて、フルスクリーン/プロジェクター＋Syphon/NDI へ同時出力する。

## リポジトリ / 構成

- ローカル: `~/Documents/Unity/RewriteRealityProject/`（Obsidian Vault から移行済み）

```
RewriteRealityProject/        ← git repo ルート
├── docs/                     ← 設計ドキュメント（00-13）
├── DESIGN.md                 ← オペレータUIデザインシステム（DaVinci系ダーク×Cursor抑制）
├── CLAUDE.md / .gitignore
└── RewriteReality/           ← Unity プロジェクト本体（1階層ネスト）
    ├── Assets/ Packages/ ProjectSettings/   → 追跡
    ├── Library/ Temp/ Logs/ UserSettings/   → .gitignore で除外
    └── .env                                 → 秘密情報・**コミット禁止**（除外済み）
```

## 技術スタック（すべて無料・ネイティブ）

- **Unity 6 LTS（`6000.0.33f1`）/ URP** — C# / macOS Apple Silicon / Metal
- **Klak**（Keijiro, 現役保守）: KlakSyphon / KlakNDI / KlakHap
- **VFX Graph**（GPU パーティクル）/ **Shader Graph**
- **Input System** ＋ **Minis**（MIDI）/ **OscJack**（OSC）
- **OpenCvSharp**（BSD・無料）: ArUco マーカー検出 + findHomography
- 有料アセットは使わない方針。土台選定の経緯は `docs/09`、oF 代替案は `docs/10`

## 設計ドキュメント（`docs/`）

| ファイル | 内容 |
|---|---|
| `docs/00-overview.md` | 全体像・無料構成・方針 |
| `docs/01-architecture.md` | C# モジュール設計・データフロー・`EffectBase` 拡張基盤 |
| `docs/02-tech-stack.md` | Unity/パッケージ/環境セットアップ |
| `docs/03-tracking-compositing.md` | ArUco・ホモグラフィ・射影合成 |
| `docs/04-effects.md` | URP エフェクトパイプライン |
| `docs/05-audio-reactive.md` | FFT/ビート → エフェクト連動 |
| `docs/06-output.md` | フルスクリーン/Syphon/NDI 出力 |
| `docs/07-control-ui.md` | GUI/MIDI/OSC・プリセット |
| `docs/07b-operator-ui-brief.md` | オペレータUI デザインブリーフ（#24・Claude Design 用・MadMapper 参照・正本） |
| `docs/08-roadmap.md` | 実装ステップ（M0〜M8） |
| `docs/09-platform-comparison.md` | 土台選定の経緯（業界マップ） |
| `docs/10-openframeworks-alternative.md` | oF 代替設計（参考） |
| `docs/11-todo-and-decisions.md` | 実装タスク（M別）＋確定した選定①〜⑩ |
| `docs/12-feasibility-audit-2026-06.md` | 実現可能性監査（OpenCvSharp/arm64・方式C） |
| `docs/13-progress-log.md` | 進捗ログ（実装の経緯・検証状況・詳細） |
| `docs/M0-test-procedure.md` | M0 動作確認手順（VideoPlayer/WebCam/Syphon/NDI・実機メモ） |
| `docs/M38-scene-preset-procedure.md` | #38 シーン（プリセット）操作手順（Master/Fade・発火・保存2系統・OSC） |
| `DESIGN.md`（ルート） | オペレータUIデザインシステム・トークン（`docs/07` と対） |

## 現在の状況（2026-12-31）

実装済み＝M0〜M2・M4〜M7・M10・M11 と、M12/M13 のコア（タイムライン・複数音声ミックス・映像レイヤー合成）。
経緯・検証状況の詳細は **`docs/13-progress-log.md`**、タスク一覧は `docs/11`、ロードマップは `docs/08`。

**次の一手**（手順＝`docs/tasks-next-sonnet-2.md` の「次回セッションの先頭で実施」）
1. Mac で実機確認：Short 同時押しの重なり／複数音声の同時再生／Master Speed が映像だけに効くこと
2. `tools/bake-track/` で実素材の四隅をベイクし、カメラ映像が追従することを確認
3. 問題なければ `feat/m13-layers-mix` 系を main へマージ
4. ClaudeDesign 単独版（2026-12-14 閉鎖予定だった）の移行先決定と、リモート資産のローカル保全

**未検証・残課題**
- 実機未検証：#34 Grid/Bezier ワープ、#27b/c Song 通し・Hold-Loop、#36 Show 保存、#37 ライブラリ連動、#39〜#41
- MIDI：実機コントローラでの確認と、ラーンの正式 UI 化（現状は `ControlHub` の ContextMenu）。代替検証＝`tools/control-test/`
- UI 待ち：Show の Save/Load ボタン、トラックの Blend・クリップ fade
- 未着手：#33 パペット pin、M8（性能・`.app`・VFX）、M9 深度カメラ
- 将来関門：OpenCvSharp の macOS arm64 自前ビルド（LiveCv を使う場合のみ・`docs/12`）

## 守る決定事項

- **UI/UX の構造変更は ClaudeDesign のハンドオフ（`docs/design-sync/`）が正本** → UXML/USS＋薄い C# へ反映。
  UI Builder は px/色/整列の微調整だけ。**見た目の作り込み・確定はユーザー**が行い、agent は足場とバインドまで（`docs/07`・`07b`）。
- **Master Speed（Rate）は映像だけに効く**。音とタイムライン時計は常に等速（B9/B10）。
- **Surface は歪めない Mask/Crop が基本**。歪みは Grid モードや Output 変形など別建て（`docs/03`）。
- 四隅は方式C（ベイク済み `track.json`）。タイムラインは song リニア通し＋short ホールド発火（後押しが上・`07b` §3.5.2）。
- 出力ルート（Full/Syphon/NDI）は**既定 OFF**。Fade to Black はシーン保存の対象外。
- 新しい機能は **opt-in コンポーネント**で足す（シーン未配置なら従来どおり動く＝非破壊）。
- 深度は `IDepthSource` 経由の深度カメラ前提（iPhone LiDAR 前提は撤回）。親フォルダの `My project` は別物。

## はまりどころ

- **シーン部品は必ず Edit モードで配置して保存**（Play 中に足したものは停止で消える）。
- エディタで音を確認するときは **`MicInput` を無効**に（Bluetooth が HFP に落ちてピッチが変わる・ハウリングする）。
- `TimelineVideoLayers` 有効時、base はタイムライン側が正。`_library` 未登録・下段クリップなしだと**黒**になる。
- `Main.unity` の動画は `_Test/IMG_0016.MOV`（gitignore）。クローン環境では未解決で正常。
- `track.json` 未配置の警告は正常（FullFrame 据え置き）。同梱の `track.json` は 1 フレームだけの仮データ。
- カスタムシェーダを足したら `GraphicsSettings` の Always Included に登録（ビルドで消えるため）。
- UI Toolkit：横 ScrollView は content-viewport にも `flex-direction:row` が要る。破線枠は非対応。

## 進め方（デフォルト）

**Opus＝設計・指示書・レビューと修正／Sonnet などのサブエージェント＝実装**。ユーザーの常設指示なので、毎回の確認は不要。
トークンを抑えるため、次を守る。
- 指示は短く自己完結に：対象ファイル（行）・API の形・触らない範囲・完了条件だけ。会話の経緯やファイル全文は渡さない。
- 担当は 1 タスク 1 体。並列は**触るファイルが重ならないとき**だけ（worktree 分離）。調査だけの起動はしない。
- 数行の修正・文書・コミットは Opus が直接行う（委譲のほうが高くつく）。単純な機械作業は Haiku でよい。
- 報告は「変更点・未達・判断したこと」を 10 行以内。レビューは差分と `tools/compile-check/check.sh` だけを見る。
- 修正が必要なら、小さければ Opus が直し、大きければ同じエージェントへ差し戻す（作り直さない）。

## 作業上の注意

- 最新・最強の Claude モデルを前提に開発（モデル ID は claude-api スキル参照）。
- リアルタイム 60fps 維持が目標。GC スパイク（毎フレーム new/LINQ）を避ける。
- 全処理は RenderTexture（GPU）上で完結。CV へ渡すのは縮小フレームのみ。
- 進捗の詳細は `docs/13-progress-log.md` の末尾へ追記し、`CLAUDE.md` は現状とルールだけに保つ（毎回全文読み込まれるため）。
- スクリーンショット（顔・室内が写る）や第三者ツールの付属文書、`.env` はコミットしない。
- C# を変更したら確認する。クラウドでは `tools/compile-check/check.sh`（未準備なら先に `setup.sh`）。シーン・シェーダ・実行時の動作は Mac の Unity で確認する。
- シーンを変えたら Unity のメニュー `RewriteReality/シーン点検`（配線漏れ・参照切れの検出）。`.app` は `RewriteReality/macOS アプリをビルド`（`Builds/`）。
- 射影補間の頂点属性は **(u/w, v/w, 1/w)**（w＝`WarpMath.Project` の分母）。掛けると台形で絵が歪む。
