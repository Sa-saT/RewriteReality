# 11. 後日の実装タスク & 未決の選択（質問）

実装を再開するときの起点。**A=やることリスト**、**B=選定結果（確定済み）**。
**B は 2026-06-23 に①〜⑩すべて確定**（下記）。次回は A の M0 から実装に入る。

---

## A. 実装タスク（マイルストン別チェックリスト）

`docs/08-roadmap.md` の詳細版。上から順に。

> **次回以降のタスクは `docs/tasks-next-3.md`（2026-12-31）**。
> **チェック状態は 2026-11-22 に実装へ合わせて更新**。次の実装バッチ＝`docs/tasks-next-sonnet-2.md`（#39〜#41）。

### M0. 環境・依存（土台）※完了（最新の進捗は `CLAUDE.md`「現在の状況」が正本）
- [x] Klak パッケージ投入（git URL）: KlakSyphon / KlakNDI
- [x] VFX Graph / Shader Graph をパッケージ追加
- [x] OscJack / Minis（MIDI）を追加
- [x] 各パッケージの最小サンプルが mac arm64 で動作することを確認
- **メモ**: 初期は方式C（ベイク）採用。**OpenCvSharp/arm64 は M0 では扱わない**
  （将来 `LiveCvCornerSource` で着手）。KlakHap は任意・M8 で検討（初期は通常 mp4＝VideoPlayer）。

### M1. ソース表示
- [x] `SourceVideo`: 動画 → RenderTexture（必要なら KlakHap）
- [x] `SourceCamera`: WebCamTexture 取得・表示

### M2. 合成（トラッキング無し仮置き）
- [x] `Compositor`: 固定四角にカメラを**射影補間**でワープ合成
- [x] 四隅を手動ドラッグで指定

### M3. トラッキング（**初期は方式C＝ベイクで実装。実行時 CV は将来オプション**）
- [x] `ICornerSource` IF ＋ `BakedCornerSource`（`track.json` 読込）
- [x] オフラインで四隅をベイク（Python OpenCV / Mocha）→ `track.json` 出力（**fps=60**・`tools/bake-track/`・実素材では未確認）
- [x] 四隅 → 合成へ接続、平滑化 ＆ `visible:false` 時のフェード
- [ ] （将来・ライブ実景が必要な時のみ）`LiveCvCornerSource`: OpenCvSharp で
      ArUco 検出（ワーカースレッド + AsyncGPUReadback）→ ここで初めて arm64 ビルドに着手

### M4. エフェクト基盤＋第一弾
- [x] `EffectBase` ＋ `EffectChain`（RenderTexture ping-pong / Graphics.Blit）
- [x] RGB シフト / ブロックグリッチ / 色調 / フィードバック
- [x] 実行時に順序・ON/OFF・mix 変更

### M5. オーディオリアクティブ
- [x] `AudioAnalyzer`: GetSpectrumData で帯域・ビート・RMS
- [x] 音成分 → エフェクト/VFX パラメータのマッピング

### M6. 出力
- [x] KlakSyphon サーバ配信
- [x] フルスクリーン/プロジェクタ割当（マルチディスプレイ）
- [x] KlakNDI 送信

### M7. 操作・運用
- [x] パラメータの ScriptableObject 化＋オペレータ UI
- [x] MIDI ラーン（Minis）/ OSC 受信（OscJack, BPM/シーン） ＝ #M7 実装済（2026-07-20・`ControlHub`＋`MidiControl`/`OscControl`・コンパイル0エラー・実機検証は未）
- [x] プリセット保存/読込・シーン切替 ＝ #38 実装済（2026-09-22・`SceneState`/`Preset`/`SceneBank`＋
      `MasterOut`(Master/Fade 実効化)・左ドック Scenes 実データ連動・OSC `/rr/scene`・コンパイル0エラー・実機検証は未）

### M8. 仕上げ
- [ ] パフォーマンス/GC チューニング（60fps 維持）
- [ ] VFX Graph パーティクル・データモッシュ拡充
- [ ] `.app` ビルド・素材同梱（StreamingAssets）・現場手順書
- [ ] （任意）Unity Recorder で録画、Windows 対応(KlakSpout)

### M9.（将来オプション）深度レイヤー（深度カメラ）
> コア完成後に追加。`IDepthSource` で差替可能ゆえ本体は無改修。
> 機材要件: **深度カメラ（深度センサー）**。候補=Orbbec Femto（Apple Silicon SDK あり）/ RealSense D4xx。
> 旧案の iPhone Pro LiDAR（Rcam3 方式）は Pro 機がある場合の参考実装で**非前提**（iPad/iPhone Pro 縛りは撤回）。
- [ ] `IDepthSource` IF を定義（無ければ深度エフェクト無効、コアは無改修）
- [ ] `DepthCameraSource`: 深度カメラの色＋深度を USB 直結 SDK or NDI で受信して供給
- [ ] 深度キー合成 / オクルージョン / 深度ドリブン VFX を `04` のチェーンへ
- [ ] 限界（センサー依存・〜数 m・低解像度・エッジノイズ）と遅延/同期のフェイルセーフ確認

---

## B. 選定結果（2026-06-23 確定）

**①〜⑩すべて確定済み**。各項目の **採用値＝太字**。番号は選定セッションの①〜⑩に対応。

### B1. 埋め込み領域 ＝ ④【確定】
- 同時に埋め込む領域は **まず1領域**（複数対応は後で）。
- ArUco 辞書は **保留**（実行時 CV は方式C採用により将来 `LiveCvCornerSource` 時に決定）。
- マーカー無し素材（特徴点）対応は **M3 以降の後回し**。

### B2. ソース素材 ＝ ①③【確定】
- 形式: **mp4（H.264）**。高解像度/高ビットレート時のみ HAP/`.mov`＋KlakHap を **M8** で検討。
- 解像度/フレームレート: 内部処理 **1080p / 60fps**（レンダ目標60fpsと揃え 1描画=1動画でジャダー回避）。
- カメラ入力: **まず1台**（ソース＝内蔵/USB/キャプチャ/Syphon-in は実装時に確定）。

### B3. オーディオ ＝ ⑤【確定】
- 音源/解析: **アプリ内 FFT 解析＋簡易 onset でビート検出**（外部依存なしで完結）。
- 外部 OSC（BPM/トリガ）受信は **将来オプション**。

### B4. 出力の優先順位 ＝ ⑥【確定】
- 通す順: **フルスクリーン → Syphon → NDI**。
- プロジェクタ台形補正（**出力段コーナーピン＝4頂点ワープ）を入れる**（→ B9/M10 の **Output Surface（出力変形）**に内包・拡張・未実装）。

### B5. 操作（コントローラ）＝ ⑦【確定】
- MIDI 機種: **未定/未所持** → **コントローラ非依存の抽象マッピング層**で設計
  （CC番号を直書きせず「操作アクション」を Input System Action Map / ScriptableObject でバインド差替可能に）。
- **早期は キーボード/GUI で操作**。機種購入後に Minis で MIDI バインドを足すだけ（nanoKONTROL2/APC mini どちらでも載る）。
- OSC 連携先（Ableton/Max/TouchOSC）は **未定**。

### B6. リポジトリ / 構成 ＝ ⑧【確定】
- `RewriteRealityProject/RewriteReality/` の **1階層ネストのまま**。
- 動画素材は **リポジトリに入れず StreamingAssets をローカル管理**、dylib は将来 **Git LFS**。

### B7. エフェクトの初期実装範囲 ＝ ⑨【確定】
- 初期4種: **RGB シフト / ブロックグリッチ / フィードバック / 色調**。
- パーティクル（VFX Graph）は **M4 後半〜M8**。

### B8. 深度レイヤー（将来・深度カメラ）＝ ⑩【更新 2026-06-30】
- **M9 のオプション**。コアは深度無しで完成させる。
- 取得源は **深度カメラ（深度センサー・例: Orbbec Femto / RealSense）**。`IDepthSource` で差替可能。
- 旧案の **iPhone/iPad Pro LiDAR 縛りは撤回**（Pro 機なし）。Rcam3 方式は Pro 機がある場合の参考実装に格下げ。
- 用途（深度キー合成/オクルージョン/深度ドリブン VFX）と固定カメラ前提・機種は M9 着手時に確定。

### B9. AV ショー化の拡張【決定 2026-06-30・段階的実装】
「カメラ埋め込み VJ」から **タイムライン＋音声ミックスを持つ AV ショー・ツール**へ拡張。設計（`07b`/docs）に正式反映し、
**実装は段階的**（土台を壊さず積む）。詳細仕様＝[`07b-operator-ui-brief.md`](07b-operator-ui-brief.md)。

- **画面下部＝マルチトラック・タイムライン**（映像 ×N／音声 ×N）。従来の FX 一覧は FX ページ/右ドックへ移設。
- **音声＝内部再生＋外部解析の両対応**：タイムライン音声トラックを**アプリが再生・ミックス**（fade/mute/音量）。
  外部（DJ/Ableton）入力の**解析のみ**運用も可。本番構成で①内部完結②外部解析③両方を切替。解析は最終ミックス(AudioListener)。
- **2 モード（準備 Edit / 本番 Live）**：準備で surface 配置・**エフェクト範囲（surface 指定/全体）**・タイムライン・出力変形を仕込み、
  本番は**準備した surface にライブ動画を埋め込み**＋値の即時操作（構成は固定）。
- **Output Surface（出力変形）を正式機能に格上げ**：出力映像も MadMapper 流にメッシュ/コーナーピンで変形（旧 B4 の出力段コーナーピンを内包）。
- **エフェクト範囲**：`EffectBase` に target（Global / Surface[id]）を持たせ範囲別適用（段階的）。
- **タイムラインの動き＝C（song＋short）確定**：**song**＝リニア通し再生（裏で進み続ける）＋**short**＝キー割当の
  **ホールド発火**（押下中だけ最上位レイヤー、離すと song に戻る＝Resolume「Piano」トリガー）。複数同時押しは後押しが上。
  実装の入口はリニア（song）→ short のホールド合成を最終段に1段足す（`ControlHub` に short トリガー追加）。詳細＝`07b` §3.5.2。
- **song の動画だけライブ速度可変【確定 2026-06-30】**：本番中、song の**映像のみ**再生速度をインタラクティブに変える
  （`SourceVideo.PlaybackSpeed`＝VideoPlayer.playbackSpeed・**ボタン/スクロール(ジョグ)割当**・0=フリーズ〜Nx・逆再生は将来）。
  音声トラックは通常速度のまま（意図的なズレ）。四隅は video time キーで自動整合。
- **実装順（確定）**：コア完成 → 出力変形 → 準備/本番 2 モード → タイムライン → マルチトラック/音声。

### B10. M13 の映像レイヤー／音声ミックス／再生速度の意味【確定 2026-11-22】
完成図（B9）と実装のズレを点検して確定。仕様の正＝`07b` §3.5.1（音声）・§3.5.3（映像）。
- **映像＝重ね合成**：Sequence の VID トラックはトラック毎に専用 VideoPlayer→RT、下から opacity×fade×blend で重ねる。
  最下段の有効 VID＝base（四隅追従の時刻元）。Short は押下順に重ね（後押しが上）、既定は Surface 合成の後・Global エフェクトの前。
  旧「単一 `_videoSink` に最優先クリップを差し替え」は互換のため温存（新コンポーネント未配置時）。
- **音声＝全トラック同時再生の加算ミックス**：トラック毎に AudioSource・実効ゲイン＝volume×fade×mute。クリップに fadeIn/fadeOut。
- **Master Speed（Rate）＝映像だけ**（B9 の確定どおり）。音とタイムライン時計は等速。#28a の `pitch=Rate`（音高が変わる）は
  B9 違反だったため #39 で是正。
- **ClaudeDesign 単独版の閉鎖（2026-12-14）**：UI/UX 変更の正本ワークフロー（ハンドオフ経由）は閉鎖前に移行先を決める。
  当面の保全策＝リモートの `ui_kits/operator/` はローカルミラー `docs/design-sync/operator/` に同期済み（07-18 版・以後差分なし）。
  移行先（Claude 内の Design System Artifact 等）はユーザー判断待ち。

---

## メモ
- 設計の詳細根拠は `docs/00`〜`10`。本書はそこからの「実行用の抜き出し＋確定した選定」。
- B は確定済み。A の各 M を上から実装していく。**現在地・次の一手は `CLAUDE.md`「現在の状況／次の一手」が正本**
  （M0 完了済み・コア実装中。AV ショー化拡張 M10〜M13 は B9）。
