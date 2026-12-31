using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace RewriteReality
{
    /// <summary>
    /// オフラインでベイクした <c>track.json</c> を読み、再生時刻から四隅を返す（初期推奨・方式C）。
    /// アプリ内に CV 依存を持ち込まない＝ Apple Silicon arm64 の go/no-go を発生させない。
    /// </summary>
    public sealed class BakedCornerSource : MonoBehaviour, ICornerSource
    {
        [Tooltip("StreamingAssets からの相対パス（例: track.json）")]
        [SerializeField] string _trackFileName = "track.json";

        [Tooltip("フレーム間を線形補間する（false なら最近傍フレーム）")]
        [SerializeField] bool _interpolate = true;

        [Tooltip("ON=再生中クリップの track に切替。面ごとに固定トラックを使うなら OFF")]
        [SerializeField] bool _followClip = true;

        TrackData _track;
        bool _loaded;
        string _currentFile;

        // ファイル名 → 読み込み結果（失敗も空データとして保持＝再読込・再警告しない）
        readonly Dictionary<string, TrackData> _cache = new Dictionary<string, TrackData>();

        // --- track.json のスキーマ（JsonUtility 対応・配列のみ） ---
        [Serializable]
        struct Frame
        {
            public float[] bl; // [x, y]（正規化座標）
            public float[] br;
            public float[] tr;
            public float[] tl;
            public float hide; // 0=表示（省略時）・1=非表示。見失い区間のフェード（tools/bake-track が書く）
        }

        [Serializable]
        struct TrackData
        {
            public float fps;
            public Frame[] frames;
        }

        void Awake() => Use(_trackFileName);

        /// <summary>再生中クリップのトラックへ切替（null/空は既定ファイル）。_followClip が OFF なら無視。</summary>
        public void SetClipTrack(string fileName)
        {
            if (!_followClip) return;
            Use(string.IsNullOrEmpty(fileName) ? _trackFileName : fileName);
        }

        /// <summary>切替時のディスク読み込みを避けるため、先にキャッシュへ読んでおく。</summary>
        public void Preload(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return;
            Fetch(fileName);
        }

        void Use(string fileName)
        {
            if (fileName == _currentFile) return;
            _currentFile = fileName;
            _track = Fetch(fileName);
            _loaded = IsValid(_track);
        }

        static bool IsValid(in TrackData t) => t.frames != null && t.frames.Length > 0 && t.fps > 0f;

        TrackData Fetch(string fileName)
        {
            if (_cache.TryGetValue(fileName, out var data)) return data;
            data = Load(fileName);
            _cache[fileName] = data;
            return data;
        }

        static TrackData Load(string fileName)
        {
            string path = Path.Combine(Application.streamingAssetsPath, fileName);
            if (!File.Exists(path))
            {
                Debug.LogWarning($"[BakedCornerSource] track ファイルが見つかりません: {path}");
                return default;
            }

            try
            {
                string json = File.ReadAllText(path);
                var data = JsonUtility.FromJson<TrackData>(json);
                if (!IsValid(data))
                    Debug.LogWarning("[BakedCornerSource] track データが空、または fps が不正です。");
                return data;
            }
            catch (Exception e)
            {
                Debug.LogError($"[BakedCornerSource] track の読み込みに失敗: {e.Message}");
                return default;
            }
        }

        public bool TryGetCorners(double time, out Corners corners)
        {
            if (!_loaded)
            {
                corners = Corners.FullFrame;
                return false;
            }

            int last = _track.frames.Length - 1;
            double exact = time * _track.fps;
            int i0 = Mathf.Clamp((int)exact, 0, last);

            if (!_interpolate || i0 >= last)
            {
                corners = ToCorners(_track.frames[i0]);
                return true;
            }

            int i1 = i0 + 1;
            float t = (float)(exact - i0);
            corners = Lerp(ToCorners(_track.frames[i0]), ToCorners(_track.frames[i1]), t);
            return true;
        }

        static Corners ToCorners(in Frame f) => new Corners
        {
            BottomLeft  = ToV2(f.bl),
            BottomRight = ToV2(f.br),
            TopRight    = ToV2(f.tr),
            TopLeft     = ToV2(f.tl),
            Hide        = Mathf.Clamp01(f.hide),
        };

        static Vector2 ToV2(float[] a) =>
            (a != null && a.Length >= 2) ? new Vector2(a[0], a[1]) : Vector2.zero;

        static Corners Lerp(in Corners a, in Corners b, float t) => new Corners
        {
            BottomLeft  = Vector2.LerpUnclamped(a.BottomLeft,  b.BottomLeft,  t),
            BottomRight = Vector2.LerpUnclamped(a.BottomRight, b.BottomRight, t),
            TopRight    = Vector2.LerpUnclamped(a.TopRight,    b.TopRight,    t),
            TopLeft     = Vector2.LerpUnclamped(a.TopLeft,     b.TopLeft,     t),
            Hide        = Mathf.LerpUnclamped(a.Hide, b.Hide, t),
        };
    }
}
