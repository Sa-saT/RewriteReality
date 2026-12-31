# コンパイル確認（Unity エディタ無し・クラウド用）

Claude Code のクラウド環境（Linux）で、`Assets/` の C# を **Unity 6000.0.33f1 の実際の参照 DLL** に対して
コンパイル確認するスクリプト。シーンの参照切れ・シェーダ・実行時の動作は確認できない（それは Mac の Unity で行う）。

```bash
tools/compile-check/setup.sh   # 初回だけ（4.5GB をストリームして必要分だけ抽出・2 回目以降は即終了）
tools/compile-check/check.sh   # 数秒。エラー 0 なら終了コード 0。SHOW_WARNINGS=1 で警告も表示
```

- ビルド用（`UNITY_EDITOR` なし・`Editor/` フォルダ除外）とエディタ用の 2 通りを確認する。
- 参照 DLL は `/opt/unity-ref`（`UNITY_REF_DIR` で変更可）。Unity のファイルは再配布できないため**コミットしない**。
- Unity やパッケージの版を上げたら `setup.sh` の版番号も `packages-lock.json`／`ProjectVersion.txt` に合わせる。
- 必要な許可ホスト：`download.unity3d.com`・`packages.unity.com`・`download.packages.unity.com`・`cdn.packages.unity.com`
