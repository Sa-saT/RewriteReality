# 08. 実装ロードマップ（Unity）

小さく動かして積み上げる。各マイルストンで「画面に出る」ことを確認しながら進む。

> **チェック状態は 2026-11-22 に実装へ合わせて更新**（[x]＝実装済み。実機未検証の項目は `docs/13-progress-log.md` の各エントリに注記）。
> 残り＝M3 の四隅ベイク・ツール／M8 仕上げ／M13 の実機検証とシーン配置／M9（任意）。

## M0. 環境構築（土台）
- [x] Unity Hub → Unity 6 LTS（Apple Silicon）導入
- [x] URP テンプレートで `RewriteReality/` プロジェクト作成、本リポジトリに配置（`11` B6）
- [x] VFX Graph / Shader Graph / Input System を Package Manager で追加
- [x] Klak（Syphon/NDI/Minis/OscJack）を git URL で追加し最小動作確認
- **完了条件**: 各パッケージのサンプルが mac arm64 で動く
- **メモ**: 初期は方式C（四隅ベイク）採用のため **OpenCvSharp/arm64 は M0 では扱わない**。
  実行時 CV は将来 `LiveCvCornerSource`（M3 のオプション枠）で着手。KlakHap は任意・M8 で検討。

## M1. ソース表示
- [x] `SourceVideo`: 動画を VideoPlayer → RenderTexture で全画面表示（HAP は KlakHap）
- [x] `SourceCamera`: WebCamTexture を取得して表示
- **完了条件**: 動画とカメラが別々に映る

## M2. 合成（トラッキング無しの仮置き）
- [x] `Compositor`: 画面内の**固定四角**にカメラ映像を**射影補間**でワープ合成
- [x] 手動で四隅をドラッグ移動できる（`07` の手動領域指定）
- **完了条件**: 動画の上の好きな四角にライブカメラが嵌まる（核が見える）

## M3. トラッキング（初期＝方式C＝ベイク。実行時 CV は将来オプション）
- [x] `ICornerSource` IF ＋ `BakedCornerSource`（`track.json` 読込）
- [x] オフラインで四隅をベイク（Python OpenCV / Mocha）→ `track.json` 出力 ＝ `tools/bake-track/`
- [x] 四隅 → 合成へ接続、平滑化 ＆ `visible:false` 時のフェード
- [ ] （将来・ライブ実景時のみ）`LiveCvCornerSource`: OpenCvSharp で ArUco 検出
      （ワーカースレッド + AsyncGPUReadback）→ ホモグラフィ/KLT。ここで初めて arm64 ビルドに着手
- **完了条件**: ベイク軌跡で、動画内の指定箇所にカメラ映像が追従する

## M4. エフェクト基盤＋第一弾
- [x] `EffectBase` ＋ `EffectChain`（RenderTexture ping-pong / Graphics.Blit）
- [x] RGB シフト / ブロックグリッチ / 色調 / フィードバック を実装
- [x] 実行時にエフェクトを足し引き・順序変更
- **完了条件**: エフェクトを足し引きでき、見た目が変わる

## M5. オーディオリアクティブ
- [x] `AudioAnalyzer`: GetSpectrumData で帯域・ビート・RMS
- [x] 音成分 → エフェクト/VFX パラメータのマッピング
- **完了条件**: 音に合わせてグリッチ等が反応する

## M6. 出力
- [x] KlakSyphon サーバ配信
- [x] フルスクリーン/プロジェクタ割当（マルチディスプレイ）
- [x] KlakNDI 送信
- **完了条件**: 投影と他ソフト/別PCへ同時に出る

## M7. 操作・運用
- [x] パラメータの ScriptableObject 化＋オペレータ UI
- [x] MIDI ラーン（Minis）
- [x] OSC 受信（OscJack, BPM/シーン）
- [x] プリセット保存/読込・シーン切替
- **完了条件**: コントローラだけでライブ操作できる

## M8. 仕上げ
- [ ] パフォーマンス/GC チューニング（60fps 維持、解像度設計の最適化）
- [ ] VFX Graph パーティクル・データモッシュ等エフェクト拡充
- [ ] `.app` ビルド・素材同梱（StreamingAssets）・現場用の最小手順書
- [ ] （任意）KlakHap で HAP 動画の GPU デコード導入（高解像度ベース動画時）
- [ ] （任意）Unity Recorder で録画、Windows 対応(KlakSpout) 検討

## M9.（将来オプション）深度レイヤー（深度カメラ）
- [ ] `IDepthSource`（任意・差し替え可能）を定義。深度が無ければ深度エフェクトは無効、コア無改修
- [ ] `DepthCameraSource`: 深度カメラ（Orbbec/RealSense 等）の色＋深度を USB 直結 SDK or NDI で受信し供給
- [ ] 深度キー合成 / オクルージョン / 深度ドリブン VFX（`04` の第5系統）
- **完了条件**: 色＋深度が届き、奥行きで合成/遮蔽/VFX が反応する
- **メモ**: コア完成後（M8以降）の後付け。`IDepthSource` で差替可能ゆえ本体は無改修
- **機材要件**: **深度カメラ（深度センサー）**。候補=Orbbec Femto（Apple Silicon SDK あり）/ Intel RealSense D4xx。旧案の iPhone Pro LiDAR（Rcam3 方式）は Pro 機がある場合の参考実装で**非前提**（iPad/iPhone Pro 縛りは撤回）。機種は着手時に選定

## AV ショー化の拡張（M10〜M13・段階的）

> 「カメラ埋め込み VJ」→ **タイムライン＋音声ミックスを持つ AV ショー・ツール**への拡張（決定 `11` B9・仕様 `07b`）。
> **コア（M0〜M8）完成後**に下の順で積む（土台を壊さない）。深度(M9)とは独立。

### M10. 出力変形（Output Surface）
- [x] 最終 RT に**メッシュ/コーナーピン変形**（旧 B4 出力段台形補正を内包）＝**`OutputWarp` 実装＋`OutputManager` 配線**
      （既定 OFF＝素通し・Inspector でキーストーン四隅＋多pinグリッド／射影数学は `WarpMath` を `Compositor` と共有）※Unity 検証待ち
- [x] OUTPUT ページから surface として編集（Input/Output 分割ビュー §3.2）＝#22
- **完了条件**: プロジェクタ面に合わせて出力映像を MadMapper 流に変形できる

### M11. 準備・本番の 2 モード
- [x] **準備 Edit / 本番 Live** のモード切替（`AppMode`）。本番は構成固定・値のみ操作
- [x] 準備で **複数 surface 配置**＋**エフェクト範囲（surface 指定/全体）割当**（`EffectBase.target`）
- [x] 本番で準備した surface に**ライブ動画を埋め込み**
- **完了条件**: 仕込んだ surface に本番でライブ映像が入り、誤操作で構成が壊れない

### M12. タイムライン（song リニア通し ＋ short ホールド発火）
- [x] 下部マルチトラックUIの土台。再生ヘッド/スクラブを `SourceVideo.Time`・`track.json` と整合
- [x] **song**：映像トラックのクリップ配置・ON-OFF・opacity・リニア通し再生
- [x] **song 動画だけライブ速度可変**：`SourceVideo.PlaybackSpeed`（VideoPlayer.playbackSpeed）をボタン/スクロール(ジョグ)に割当（`ControlHub`）。0=フリーズ〜Nx・音声は通常速度のまま・四隅は video time で整合
- [x] **short**：キー割当の**ホールド発火**（押下中だけ最上位レイヤー合成・離すと非表示）。`EffectChain` 最終段に short レイヤー1段、`ControlHub` に short トリガー追加
- **完了条件**: song が通し再生され、キー押下中だけ short が最上位で差し込まれる（C＝song＋short・`07b` §3.5.2）

### M13. マルチトラック＋音声ミックス
- [x] 映像 ×N の重ね合成（`Compositor`/`EffectChain` 連携）＝**#41 実装済（2026-11-22・`TimelineVideoLayers`・実機未検証）**（Short 同時押しの重ねも含む・仕様 `07b` §3.5.3）
- [x] **音声トラック ×N の内部再生＋ミックス**（fade/mute/音量）。外部解析との両対応（`AudioAnalyzer` は最終ミックスを解析）＝**#40 実装済（2026-11-22・`TimelineAudioMixer`・実機未検証）**（仕様 `07b` §3.5.1）
- **完了条件**: 内部音源で完結、または外部音源＋解析の両構成でショーが回る

## 想定リスクと対策

| リスク | 対策 |
|---|---|
| OpenCvSharp が mac arm64 で通らない | **初期は方式C（ベイク）で回避＝この関門に依存しない**。将来の実行時CV着手時に自前ビルド or Intel+Rosetta で検証 |
| Klak が Unity6/arm64 非対応バージョン | M0 で確認。対応版/コミットを選ぶ |
| トラッキングが不安定 | ArUco 主軸＋平滑化＋KLT 補間。素材撮影時にマーカー仕込み |
| 60fps 出ない | トラッキング低解像度化・間引き、KlakHap、RT 使い回し、出力解像度調整 |
| GC スパイクでカクつき | 毎フレーム new/LINQ 回避、NativeArray/バッファ再利用 |
| 音と映像の同期遅延 | OSC で BPM 外部供給＋拍同期 LFO で予測同期 |

## まず最初にやること
**M0 で Klak（Syphon/NDI/Minis/OscJack）の動作を先に潰す** → M1 → M2。
初期は方式C（ベイク）採用のため OpenCvSharp/arm64 は対象外（将来オプション）。
M2 まで行けば「動画の指定箇所にライブカメラが嵌まる」というアプリの核が動いて見える。
そこを最短で目指す。
