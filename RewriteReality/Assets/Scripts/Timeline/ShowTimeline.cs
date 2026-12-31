using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Video;

namespace RewriteReality
{
    /// <summary>
    /// AV ショーのタイムライン再生バックエンド（docs/07b §3.5・M12・#27／MPC 流バンク再編＝§7c・#29 U11）。
    /// Sequence=リニア通し（トランスポートで進行・可変速・旧称 Song）。Short=キー割当のホールド発火（§3.5.2・
    /// 押下中だけ最上位レイヤー・離すと sequence に戻る＝Resolume「Piano」／複数同時押しは後押しが上）。
    /// Song=Sequence の並び（セットリスト・×N repeat・MPC 流）。
    /// データ（Sequence/Track/Clip・Short バンク/パッド・Song/SongStep）＋トランスポート・クロック
    /// （Play/Pause/Loop/Rate・playhead 時刻）を保持し、UI（<see cref="OperatorUI"/>）は読み取りと発火通知だけ行う
    /// （見た目=UXML/USS・挙動=薄い C# の原則）。
    /// 実クリップのバインドは opt-in（<see cref="_videoSink"/> ＋ライブラリ登録時のみ）で、
    /// 未設定なら純粋なトランスポート（従来動作）＝非破壊。
    /// </summary>
    public sealed class ShowTimeline : MonoBehaviour
    {
        public enum TrackKind { Video, Audio }

        /// <summary>映像トラックの重ね方（#39/#41・docs/07b §3.5.3）。</summary>
        public enum LayerBlend { Normal, Add, Screen, Multiply }

        /// <summary>1 本のクリップ（開始・尺・参照 source/scene の id）。</summary>
        [Serializable]
        public sealed class Clip
        {
            public string name = "Clip";
            public double start;        // 秒
            public double duration = 8; // 秒
            [Tooltip("参照するライブラリ項目 id（source/scene・#27 バインド）")]
            public string sourceId = "";
            [Tooltip("フェードイン（秒・0=なし）。音声=ゲイン／映像=opacity のエンベロープ（#39）")]
            public double fadeIn = 0;
            [Tooltip("フェードアウト（秒・0=なし）。音声=ゲイン／映像=opacity のエンベロープ（#39）")]
            public double fadeOut = 0;
            public double End => start + duration;
        }

        /// <summary>1 本のトラック（映像/音声・クリップ列）。</summary>
        [Serializable]
        public sealed class Track
        {
            public string name = "VID 1";
            public TrackKind kind = TrackKind.Video;
            public bool enabled = true;
            [Range(0f, 1f)]
            [Tooltip("重ね合成の不透明度（映像トラック・TimelineVideoLayers 配置時に実効・#41）")]
            public float opacity = 1f;
            [Tooltip("重ね方（映像トラック・TimelineVideoLayers 配置時に実効・#41）")]
            public LayerBlend blend = LayerBlend.Normal;
            [Tooltip("音声トラックのミュート（#28b・解決から除外＝実際に鳴らない）")]
            public bool muted = false;
            [Range(0f, 1f)]
            [Tooltip("音声トラックの音量（#28b・SourceAudio.Volume へ反映）")]
            public float volume = 1f;
            public List<Clip> clips = new List<Clip>();
        }

        /// <summary>1 Sequence（マルチトラックバンク・尺・トラック列・旧称 Song／§7c で改名）。</summary>
        [Serializable]
        public sealed class Sequence
        {
            public string name = "Seq 01";
            [Tooltip("Sequence 全体の尺（秒）")]
            public double length = 200.0;   // 3:20
            public List<Track> tracks = new List<Track>();
        }

        /// <summary>
        /// 1 Short（タブ 1 枚）。§7 精査(07-06)：1 Short = 1 クリップ＋per-Short のパッド/キー割当＋Hold-Loop。
        /// ホールド発火はバンド（Short）単位＝そのパッドを押下中だけ最上位レイヤーで clip を発火する。
        /// </summary>
        [Serializable]
        public sealed class Short
        {
            public string name = "Short A";
            [Tooltip("発火キー（Input System の Key 名・例: Digit1 / A / Numpad1）")]
            public string key = "";
            [Tooltip("4×4 パッド割当（0..15・-1=未割当）")]
            public int pad = -1;
            [Tooltip("本番でキー押下中ループするか（per-Short）")]
            public bool holdLoop = true;
            public Clip clip = new Clip();
        }

        /// <summary>Song の 1 ステップ＝参照する Sequence（名前ベース・タブ名で解決）＋繰り返し回数。</summary>
        [Serializable]
        public sealed class SongStep
        {
            [Tooltip("参照する Sequence の名前（Sequence タブ名と一致・#29 U11）")]
            public string sequenceName = "";
            [Tooltip("繰り返し回数（×N・最小 1）")]
            public int repeat = 1;
        }

        /// <summary>1 Song（タブ 1 枚）＝Sequence を並べたセットリスト（MPC 流・§7c・#29 U11）。
        /// 本体は持たず SongStep 列で Sequence を参照・反復するだけ（非破壊・Sequence 側は変更しない）。</summary>
        [Serializable]
        public sealed class Song
        {
            public string name = "Song 01";
            public List<SongStep> steps = new List<SongStep>();
        }

        /// <summary>4×4 パッドマトリクスのパッド総数（§7）。</summary>
        public const int PadCount = 16;

        /// <summary>ライブラリ項目 id → 実アセットの対応（#27 バインド・当面はここに直接登録）。
        /// 将来の汎用セレクションモデル（#3）が入れば、これはそのビューに置き換わる。</summary>
        [Serializable]
        public sealed class ClipAsset
        {
            public string id = "";
            public VideoClip video;
            public AudioClip audio;
            [Tooltip("四隅トラック JSON（StreamingAssets からの相対パス）。空なら BakedCornerSource の既定ファイル")]
            public string track = "";
        }

        /// <summary>Sequence/Short/Song バンクの永続化スナップショット（#36・JsonUtility 往復）。
        /// _library（VideoClip/AudioClip 実参照）は対象外＝シーン持ちのまま。</summary>
        [Serializable]
        public sealed class ShowState
        {
            public List<Sequence> sequences = new List<Sequence>();
            public int activeSequence;
            public List<Short> shorts = new List<Short>();
            public int activeShort;
            public List<Song> songs = new List<Song>();
            public int activeSongIndex;
            public TabKind playbackContext;
            public bool loop;
            public float rate;
        }

        [Header("Sequence（マルチトラックバンク・リニア通し・旧称 Song）")]
        [Tooltip("Sequence バンク。空なら実行時に既定の 1 本を生成する。")]
        [SerializeField] List<Sequence> _sequences = new List<Sequence>();
        [SerializeField] int _activeSequence = 0;
        [Tooltip("末尾で先頭へループする")]
        [SerializeField] bool _loop = true;
        [Tooltip("開始時に自動再生する")]
        [SerializeField] bool _playOnStart = false;
        [Tooltip("Master Speed＝映像の再生速度（1=等速・0=映像フリーズ）。音とタイムライン時計は等速（B9/B10・#39）")]
        [Range(0f, 4f)]
        [SerializeField] float _rate = 1f;

        [Header("Short（ホールド発火・§3.5.2 / §7）")]
        [Tooltip("Short 一覧（各 1 クリップ・タブ 1 枚）。空なら既定 1 枚を生成。")]
        [SerializeField] List<Short> _shorts = new List<Short>();
        [Tooltip("いま編集/表示中の Short（タブ選択）")]
        [SerializeField] int _activeShort = 0;

        [Header("Song（Sequence セットリスト・§7c・#29 U11）")]
        [Tooltip("Song 一覧（各 1 セットリスト・タブ 1 枚）。空でもよい（未使用なら生成しない）。")]
        [SerializeField] List<Song> _songs = new List<Song>();
        [Tooltip("いま編集/表示中の Song（タブ選択）")]
        [SerializeField] int _activeSongIndex = 0;

        [Header("永続化（opt-in・JSON 保存/読込・#36）")]
        [Tooltip("起動時に自動で読み込む（成功時は既定シードをスキップ）")]
        [SerializeField] bool _autoLoadOnStart = false;
        [Tooltip("終了時に自動で保存する")]
        [SerializeField] bool _autoSaveOnQuit = false;

        [Header("バインド（opt-in・未設定なら純トランスポート）")]
        [Tooltip("アクティブな映像クリップを流し込む先。null なら映像を差し替えない。")]
        [SerializeField] SourceVideo _videoSink;
        [Tooltip("解決済み再生ヘッドの Audio トラックを流し込む先（M13・#28a）。null なら音声を鳴らさない。")]
        [SerializeField] SourceAudio _audioSink;
        [Tooltip("クリップの sourceId → 実アセットの対応表。")]
        [SerializeField] List<ClipAsset> _library = new List<ClipAsset>();

        bool _playing;
        double _time;   // playhead 時刻（秒）

        // 再生コンテキスト（#27b）＝クロックが Sequence 単体を指すか Song セットリストを指すか。
        // SelectSequence/SelectSong で切替。SelectShort は変更しない（Short はゲートで再生コンテキストではない）。
        TabKind _playbackContext = TabKind.Sequence;

        // 解決済み再生ヘッド（Update() で毎フレーム更新・ResolvedClipAt / 各種 getter が参照する）。
        Sequence _phSeq;                    // Sequence コンテキストなら ActiveSequence と同一
        double _phLocalTime;                // _phSeq 内でのローカル時刻（秒）
        int _currentSongStepIndex = -1;     // Song 再生中の step index（非 Song/未解決は -1）
        bool _loggedEmptySongWarning;        // 空/未解決 Song の警告は 1 回だけ（SelectSong でリセット）

        // Short ホールド状態：発火中の Short index を押下順に保持（末尾＝最上位）。
        readonly List<int> _held = new List<int>();
        // key 文字列 → Key の解決キャッシュ（毎フレームの Enum.Parse を避ける）。
        readonly Dictionary<string, Key> _keyCache = new Dictionary<string, Key>();

        // バインドの適用済み参照（差分時のみ差し替え＝ヒッチ/GC 回避）。
        Clip _appliedClip;
        Clip _appliedAudioClip;

        // Short Hold-Loop 実挙動（#27c）。
        bool _shortRestartPending;   // 次の ApplyBinding で「同一クリップでも頭出し」を強制するフラグ（HoldStart が立てる）
        Short _prevTopShort;         // 直前フレームの TopShort（Short⇄Sequence 遷移検知・Loop 退避復元用）
        bool _savedSinkLoop;         // Short 表示に入る直前の _videoSink.Loop（退避・離脱時に復元）

        // 音声バインド（#28a）。Seek/Rewind 直後は同一クリップでも time を playhead へ合わせ直す必要がある。
        bool _audioResyncPending;    // Seek/Rewind が立てる・ApplyBinding が消費して AudioSource.time を再同期

        // 外部ドライバ連携（#39）。
        int _resyncSerial;
        int _shortsVersion;
        Sequence _prevPhSeq;          // Song step 境界（Sequence 切替）検知用
        int _prevSongStep = -1;
        double _prevPhLocalTime;      // repeat 先頭（同一 step 内の巻き戻り）検知用

        /// <summary>再生状態が変わったとき発火（UI のボタン表示更新用）。</summary>
        public event Action PlayStateChanged;
        /// <summary>Short のホールド状態（何か押下中か）が変わったとき発火。UI のプレビュー用。</summary>
        public event Action ShortStateChanged;
        /// <summary>実効の映像クリップ（sequence or 最上位 short）が変わったとき発火。</summary>
        public event Action<Clip> ActiveVideoClipChanged;
        /// <summary>Sequence/Short/Song バンクの構成が丸ごと入れ替わったとき発火（#36・LoadShow 成功時）。
        /// UI はタブ/トラック/ステップ列などの全面再構築で追随する。</summary>
        public event Action StructureChanged;
        /// <summary>Short が「新規発火」された瞬間（最上位でなかった Short が押された）に index 付きで発火（#39・
        /// レイヤー駆動側の頭出し用）。</summary>
        public event Action<int> ShortFired;

        // ---- 外部ドライバ連携（#39）----
        // TimelineAudioMixer（#40）/ TimelineVideoLayers（#41）は ShowTimeline の状態を読み取って自前で再生する。
        // 有効な間はこれらのフラグを立て、内蔵の単一 sink バインド（_audioSink/_videoSink）を止める（二重再生防止）。

        /// <summary>true の間、内蔵の音声 sink バインド（ApplyAudioBinding）を行わない。</summary>
        public bool ExternalAudioDriver { get; set; }
        /// <summary>true の間、内蔵の映像 sink バインド（ApplyBinding の映像部）を行わない。</summary>
        public bool ExternalVideoDriver { get; set; }

        /// <summary>解決済み再生ヘッドの Sequence（Song コンテキストなら該当 step の Sequence・未解決は null）。</summary>
        public Sequence PlayheadSequence => _phSeq;
        /// <summary>解決済み再生ヘッドの Sequence 内ローカル時刻（秒）。</summary>
        public double PlayheadLocalTime => _phLocalTime;

        /// <summary>再生ヘッドの不連続ジャンプ（Seek/Rewind/再生コンテキスト切替/LoadShow/Song step 境界）ごとに増える。
        /// ドライバ側はこの値の変化で全レイヤーを playhead へ頭出しし直す。</summary>
        public int ResyncSerial => _resyncSerial;
        /// <summary>Short の構成（追加/削除/パッド/割当 source/Load）が変わるたびに増える。ドライバ側の Prepare プール再構築用。</summary>
        public int ShortsVersion => _shortsVersion;

        /// <summary>押下中 Short の数（押下順＝index 0 が最下・末尾が最上位）。</summary>
        public int HeldCount => _held.Count;
        /// <summary>押下順 i 番目の Short index（範囲外は -1）。</summary>
        public int GetHeldShortIndex(int i) => (i >= 0 && i < _held.Count) ? _held[i] : -1;

        /// <summary>トラック内で localTime を含むクリップ（無ければ null）。enabled/muted は見ない（呼び出し側で判定）。</summary>
        public static Clip ClipAt(Track track, double localTime)
        {
            if (track == null || track.clips == null) return null;
            for (int i = 0; i < track.clips.Count; i++)
            {
                var c = track.clips[i];
                if (c != null && localTime >= c.start && localTime < c.End) return c;
            }
            return null;
        }

        /// <summary>クリップの fadeIn/fadeOut による 0..1 エンベロープ（localTime は Sequence 内時刻）。範囲外は 0。</summary>
        public static float Envelope(Clip c, double localTime)
        {
            if (c == null || localTime < c.start || localTime >= c.End) return 0f;
            double e = 1.0;
            double fromStart = localTime - c.start;
            double toEnd = c.End - localTime;
            if (c.fadeIn > 1e-4) e = Math.Min(e, fromStart / c.fadeIn);
            if (c.fadeOut > 1e-4) e = Math.Min(e, toEnd / c.fadeOut);
            return (float)Math.Max(0.0, Math.Min(1.0, e));
        }

        /// <summary>sourceId → VideoClip（ライブラリ解決・未登録は null）。</summary>
        public VideoClip ResolveVideoAsset(string sourceId)
        {
            if (string.IsNullOrEmpty(sourceId) || _library == null) return null;
            for (int i = 0; i < _library.Count; i++)
            {
                var a = _library[i];
                if (a != null && a.id == sourceId) return a.video;
            }
            return null;
        }

        /// <summary>sourceId → 四隅トラックのファイル名（ライブラリ解決・未登録/未指定は ""）。</summary>
        public string ResolveTrackFile(string sourceId)
        {
            if (string.IsNullOrEmpty(sourceId) || _library == null) return "";
            for (int i = 0; i < _library.Count; i++)
            {
                var a = _library[i];
                if (a != null && a.id == sourceId) return a.track ?? "";
            }
            return "";
        }

        /// <summary>sourceId → AudioClip（ライブラリ解決・未登録は null）。</summary>
        public AudioClip ResolveAudioAsset(string sourceId)
        {
            if (string.IsNullOrEmpty(sourceId) || _library == null) return null;
            for (int i = 0; i < _library.Count; i++)
            {
                var a = _library[i];
                if (a != null && a.id == sourceId) return a.audio;
            }
            return null;
        }

        public Sequence ActiveSequence =>
            (_sequences != null && _activeSequence >= 0 && _activeSequence < _sequences.Count) ? _sequences[_activeSequence] : null;

        /// <summary>いま編集/表示中の Sequence の index（範囲外は -1）。</summary>
        public int ActiveSequenceIndex =>
            (_sequences != null && _activeSequence >= 0 && _activeSequence < _sequences.Count) ? _activeSequence : -1;

        /// <summary>Sequence の総数（タブ数）。</summary>
        public int SequenceCount => _sequences != null ? _sequences.Count : 0;

        /// <summary>index の Sequence（範囲外は null）。</summary>
        public Sequence GetSequence(int index) =>
            (_sequences != null && index >= 0 && index < _sequences.Count) ? _sequences[index] : null;

        /// <summary>index の Sequence を選択（頭出しはしない）。再生コンテキストも Sequence へ切替（#27b）。</summary>
        public void SelectSequence(int index)
        {
            if (_sequences == null || index < 0 || index >= _sequences.Count) return;
            _activeSequence = index;
            _playbackContext = TabKind.Sequence;
            _resyncSerial++;
        }

        // ---- タブ操作（動的タブバー・07-10 App.jsx／§7c で Sequence/Short/Song の3種へ）----
        public enum TabKind { Sequence, Short, Song }

        /// <summary>Sequence / Short / Song の合計タブ数。</summary>
        public int TabCount => SequenceCount + ShortCount + SongCount;

        /// <summary>新しい Sequence を追加して index を返す。</summary>
        public int AddSequence()
        {
            if (_sequences == null) _sequences = new List<Sequence>();
            int n = _sequences.Count + 1;
            _sequences.Add(new Sequence { name = "Seq " + n.ToString("00"), length = 200.0 });
            return _sequences.Count - 1;
        }

        /// <summary>新しい Short を追加して index を返す（空きパッド/キーを自動割当）。</summary>
        public int AddShort()
        {
            if (_shorts == null) _shorts = new List<Short>();
            int pad = 0;
            while (pad < PadCount && ShortForPad(pad) >= 0) pad++;
            if (pad >= PadCount) pad = -1;
            char letter = (char)('A' + _shorts.Count);
            _shorts.Add(new Short
            {
                name = "Short " + letter,
                pad = pad,
                key = PadKeyName(pad),
                holdLoop = true,
                clip = new Clip { name = "SHORT " + (_shorts.Count + 1), duration = 8 }
            });
            _shortsVersion++;
            return _shorts.Count - 1;
        }

        /// <summary>新しい Song（セットリスト）を追加して index を返す。</summary>
        public int AddSong()
        {
            if (_songs == null) _songs = new List<Song>();
            int n = _songs.Count + 1;
            _songs.Add(new Song { name = "Song " + n.ToString("00") });
            return _songs.Count - 1;
        }

        /// <summary>アクティブ Sequence に新規トラックを追加（+ Track・U3）。VID n/AUD n を自動採番し、
        /// クリップ 1 本（ファイル名ラベル・全尺）を仮配置する。Sequence が無ければ null。</summary>
        public Track AddTrack(TrackKind kind, string fileLabel)
        {
            var seq = ActiveSequence;
            if (seq == null) return null;

            int n = 1;
            for (int i = 0; i < seq.tracks.Count; i++)
                if (seq.tracks[i] != null && seq.tracks[i].kind == kind) n++;

            var track = new Track { name = (kind == TrackKind.Video ? "VID " : "AUD ") + n, kind = kind };
            track.clips.Add(new Clip { name = fileLabel, start = 0, duration = seq.length });
            seq.tracks.Add(track);
            return track;
        }

        /// <summary>タブを 1 枚閉じる（合計 1 枚のときは不可）。閉じたら true。</summary>
        public bool RemoveTab(TabKind kind, int index)
        {
            if (TabCount <= 1) return false;
            switch (kind)
            {
                case TabKind.Sequence:
                    if (_sequences == null || index < 0 || index >= _sequences.Count) return false;
                    _sequences.RemoveAt(index);
                    if (_activeSequence >= _sequences.Count) _activeSequence = Math.Max(0, _sequences.Count - 1);
                    return true;
                case TabKind.Song:
                    if (_songs == null || index < 0 || index >= _songs.Count) return false;
                    _songs.RemoveAt(index);
                    if (_activeSongIndex >= _songs.Count) _activeSongIndex = Math.Max(0, _songs.Count - 1);
                    return true;
                default:
                    if (_shorts == null || index < 0 || index >= _shorts.Count) return false;
                    HoldReleaseAll();
                    _shorts.RemoveAt(index);
                    _shortsVersion++;
                    if (_activeShort >= _shorts.Count) _activeShort = Math.Max(0, _shorts.Count - 1);
                    return true;
            }
        }

        /// <summary>いま編集/表示中の Short（タブ選択）。</summary>
        public Short ActiveShort =>
            (_shorts != null && _activeShort >= 0 && _activeShort < _shorts.Count) ? _shorts[_activeShort] : null;

        /// <summary>いま編集/表示中の Short の index（範囲外は -1）。</summary>
        public int ActiveShortIndex =>
            (_shorts != null && _activeShort >= 0 && _activeShort < _shorts.Count) ? _activeShort : -1;

        /// <summary>Short の総数（タブ数）。</summary>
        public int ShortCount => _shorts != null ? _shorts.Count : 0;

        /// <summary>index の Short（範囲外は null）。</summary>
        public Short GetShort(int index) =>
            (_shorts != null && index >= 0 && index < _shorts.Count) ? _shorts[index] : null;

        /// <summary>いま編集/表示中の Song（タブ選択）。</summary>
        public Song ActiveSong =>
            (_songs != null && _activeSongIndex >= 0 && _activeSongIndex < _songs.Count) ? _songs[_activeSongIndex] : null;

        /// <summary>いま編集/表示中の Song の index（範囲外は -1）。</summary>
        public int ActiveSongIndex =>
            (_songs != null && _activeSongIndex >= 0 && _activeSongIndex < _songs.Count) ? _activeSongIndex : -1;

        /// <summary>Song の総数（タブ数）。</summary>
        public int SongCount => _songs != null ? _songs.Count : 0;

        /// <summary>index の Song（範囲外は null）。</summary>
        public Song GetSong(int index) =>
            (_songs != null && index >= 0 && index < _songs.Count) ? _songs[index] : null;

        /// <summary>index の Song を選択。再生コンテキストも Song へ切替（#27b）。</summary>
        public void SelectSong(int index)
        {
            if (_songs == null || index < 0 || index >= _songs.Count) return;
            _activeSongIndex = index;
            _playbackContext = TabKind.Song;
            _resyncSerial++;
            _loggedEmptySongWarning = false;   // 新しい Song を見始めたら警告は再度出せるようにする
        }

        /// <summary>アクティブ Song の末尾に、指定 Sequence を参照するステップを追加（既定 ×1）。</summary>
        public void AddSongStep(string sequenceName)
        {
            var song = ActiveSong;
            if (song == null || string.IsNullOrEmpty(sequenceName)) return;
            song.steps.Add(new SongStep { sequenceName = sequenceName, repeat = 1 });
        }

        /// <summary>アクティブ Song のステップを削除。</summary>
        public void RemoveSongStep(int index)
        {
            var song = ActiveSong;
            if (song == null || index < 0 || index >= song.steps.Count) return;
            song.steps.RemoveAt(index);
        }

        /// <summary>アクティブ Song のステップを並べ替え（dir=-1 で前へ・+1 で後ろへ）。</summary>
        public void MoveSongStep(int index, int dir)
        {
            var song = ActiveSong;
            if (song == null) return;
            int j = index + dir;
            if (index < 0 || index >= song.steps.Count || j < 0 || j >= song.steps.Count) return;
            (song.steps[index], song.steps[j]) = (song.steps[j], song.steps[index]);
        }

        /// <summary>アクティブ Song のステップの繰り返し回数を設定（最小 1）。</summary>
        public void SetSongStepRepeat(int index, int repeat)
        {
            var song = ActiveSong;
            if (song == null || index < 0 || index >= song.steps.Count) return;
            song.steps[index].repeat = Math.Max(1, repeat);
        }

        /// <summary>いま再生ヘッドが指すコンテキスト（Sequence 単体 or Song セットリスト・#27b）。</summary>
        public TabKind PlaybackContext => _playbackContext;

        /// <summary>現在の再生尺（秒・最小 1）。Sequence コンテキストは ActiveSequence.length、
        /// Song コンテキストは解決可能な step の Σ(seq.length × repeat)（#27b）。</summary>
        public double Length
        {
            get
            {
                if (_playbackContext == TabKind.Song)
                {
                    double total = SongTotalLength();
                    return total > 0.0 ? total : 1.0;
                }
                return ActiveSequence != null ? Math.Max(1.0, ActiveSequence.length) : 1.0;
            }
        }

        public double Time => _time;
        public double Remaining => Math.Max(0.0, Length - _time);
        public bool Playing => _playing;
        public bool Loop { get => _loop; set => _loop = value; }

        /// <summary>Master Speed（0..4）＝Sequence 映像の再生速度のみ。音とタイムライン時計は等速（B9/B10・#39）。</summary>
        public float Rate
        {
            get => _rate;
            set => _rate = Mathf.Clamp(value, 0f, 4f);
        }

        /// <summary>playhead の 0..1 正規化位置（UI の左%・ルーラ位置に使う）。</summary>
        public float NormalizedTime => (float)(_time / Length);

        /// <summary>Song 再生中の step index（非 Song コンテキスト or 未解決/範囲外は -1・#27b）。
        /// UI（Song タブの横ストリップ）が「いま鳴っているカード」の強調に使う。</summary>
        public int CurrentSongStep => _currentSongStepIndex;

        /// <summary>何か Short を発火中か（最上位 short が sequence に優先している）。</summary>
        public bool AnyShortHeld => _held.Count > 0;

        /// <summary>最上位（最後に押した）Short。無ければ null。</summary>
        public Short TopShort
        {
            get
            {
                if (_shorts == null || _held.Count == 0) return null;
                int idx = _held[_held.Count - 1];
                return (idx >= 0 && idx < _shorts.Count) ? _shorts[idx] : null;
            }
        }

        /// <summary>いま画面に出すべき映像クリップ（最上位 short → 無ければ解決済み再生ヘッドの映像クリップ）。</summary>
        public Clip ActiveVideoClip
        {
            get
            {
                var top = TopShort;
                if (top != null) return top.clip;
                return ResolvedClipAt(TrackKind.Video);
            }
        }

        /// <summary>いま鳴らすべき音声クリップ（解決済み再生ヘッドの音声トラック・将来の内部再生 M13 用に公開）。</summary>
        public Clip ActiveAudioClip => ResolvedClipAt(TrackKind.Audio);

        void Awake()
        {
            if (_autoLoadOnStart) LoadShow();   // 成功時は EnsureSeeded が no-op（各リストが空でなくなるため）
            EnsureSeeded();
        }

        void OnApplicationQuit()
        {
            if (_autoSaveOnQuit) SaveShow();
        }

        void OnDisable()
        {
            if (_autoSaveOnQuit) SaveShow();   // OnApplicationQuit と二重に呼ばれ得るが無害
        }

        /// <summary>既定の Sequence/Short を用意（空なら 1 枚ずつ。Song は未使用なら生成しない）。
        /// Awake タイミングに依存させないため UI 側からも呼べる
        /// （GameObject 非アクティブ等で Awake 未実行でもタブが出るように）。</summary>
        public void EnsureSeeded()
        {
            if (_sequences == null || _sequences.Count == 0) _sequences = new List<Sequence> { DefaultSequence() };
            if (_shorts == null || _shorts.Count == 0) _shorts = new List<Short> { DefaultShort() };
            if (_songs == null) _songs = new List<Song>();
        }

        static string DefaultShowPath => Path.Combine(Application.persistentDataPath, "show.json");

        /// <summary>Sequence/Short/Song バンクを JSON へ保存する（#36）。既定パスは
        /// persistentDataPath/show.json。_library（実アセット参照）は保存対象外。</summary>
        public void SaveShow(string path = null)
        {
            path = string.IsNullOrEmpty(path) ? DefaultShowPath : path;
            var state = new ShowState
            {
                sequences = _sequences ?? new List<Sequence>(),
                activeSequence = _activeSequence,
                shorts = _shorts ?? new List<Short>(),
                activeShort = _activeShort,
                songs = _songs ?? new List<Song>(),
                activeSongIndex = _activeSongIndex,
                playbackContext = _playbackContext,
                loop = _loop,
                rate = _rate,
            };
            File.WriteAllText(path, JsonUtility.ToJson(state));
        }

        /// <summary>JSON から Sequence/Short/Song バンクを読み込む（#36）。ファイルが無ければ何もせず false。
        /// 成功時は index を範囲内へ clamp し、保存時の再生コンテキストへ SelectSequence/SelectSong で復帰、
        /// _held をクリアし、<see cref="StructureChanged"/> を発火して UI の全面再構築を促す。</summary>
        public bool LoadShow(string path = null)
        {
            path = string.IsNullOrEmpty(path) ? DefaultShowPath : path;
            if (!File.Exists(path)) return false;

            ShowState state;
            try { state = JsonUtility.FromJson<ShowState>(File.ReadAllText(path)); }
            catch (Exception e) { Debug.LogWarning($"[ShowTimeline] LoadShow 失敗（{path}）: {e.Message}"); return false; }
            if (state == null) return false;

            _sequences = state.sequences ?? new List<Sequence>();
            _shorts = state.shorts ?? new List<Short>();
            _songs = state.songs ?? new List<Song>();
            EnsureSeeded();   // 空のまま渡ってきた場合の安全網（既存内容があれば no-op）

            _activeSequence = Mathf.Clamp(state.activeSequence, 0, Mathf.Max(0, _sequences.Count - 1));
            _activeShort = Mathf.Clamp(state.activeShort, 0, Mathf.Max(0, _shorts.Count - 1));
            _activeSongIndex = Mathf.Clamp(state.activeSongIndex, 0, Mathf.Max(0, _songs.Count - 1));
            _loop = state.loop;
            _rate = Mathf.Clamp(state.rate, 0f, 4f);
            _held.Clear();
            _shortsVersion++;
            _resyncSerial++;

            if (state.playbackContext == TabKind.Song && _songs.Count > 0) SelectSong(_activeSongIndex);
            else SelectSequence(_activeSequence);

            StructureChanged?.Invoke();
            return true;
        }

        [ContextMenu("Save Show")]
        void SaveShowFromMenu() => SaveShow();

        [ContextMenu("Load Show")]
        void LoadShowFromMenu() => LoadShow();

        void Start()
        {
            if (_playOnStart) Play();
            ResolvePlayhead();
            ApplyBinding(force: true);
        }

        void Update()
        {
            if (_playing)
            {
                // 時計は等速（Rate は映像の再生速度だけに効く・B9/B10・#39）。
                _time += UnityEngine.Time.deltaTime;
                if (_time >= Length)
                {
                    if (_loop) { _time %= Length; _resyncSerial++; }   // 先頭へ巻き戻し
                    else { _time = Length; SetPlaying(false); }
                }
            }

            ResolvePlayhead();   // Short 保持中でも毎フレーム更新（CurrentSongStep を鮮度保証）
            // 再生ヘッドの不連続（Song の step 境界・同一 step 内の repeat 先頭＝ローカル時刻の巻き戻り）を検知して頭出し要求。
            // repeat 先頭は Sequence も step も同じままローカル時刻だけ戻るため、後退量でも判定する。
            if (!ReferenceEquals(_phSeq, _prevPhSeq) || _currentSongStepIndex != _prevSongStep
                || _phLocalTime < _prevPhLocalTime - 0.25)
                _resyncSerial++;
            _prevPhSeq = _phSeq;
            _prevSongStep = _currentSongStepIndex;
            _prevPhLocalTime = _phLocalTime;
            PollShortInput();
            ApplyBinding(force: false);
        }

        // ---- トランスポート API（UI から）----
        public void Play()  => SetPlaying(true);
        public void Pause() => SetPlaying(false);
        public void TogglePlay() => SetPlaying(!_playing);

        /// <summary>先頭へ（既に先頭付近なら据え置き）。UI の ⏮ 相当。</summary>
        public void Rewind() { _time = 0.0; _audioResyncPending = true; _resyncSerial++; }

        /// <summary>0..1 で頭出し（ドラッグ/クリックシーク用）。</summary>
        public void SeekNormalized(float t) { _time = Mathf.Clamp01(t) * Length; _audioResyncPending = true; _resyncSerial++; }

        void SetPlaying(bool on)
        {
            if (_playing == on) return;
            _playing = on;
            PlayStateChanged?.Invoke();
        }

        // ---- Short ホールド発火（§3.5.2 / §7）----
        // 押下順の Short index リストで「後押しが上」を表現。UI/キー入力/パッドの三経路から叩ける。
        // 発火はバンド（Short）単位＝1 Short = 1 クリップを押下中だけ最上位で流す。

        /// <summary>shortIndex の Short を発火（既に発火中なら最上位へ繰り上げ）。既に最上位でなかった場合は
        /// 「新規発火」とみなし、同一クリップの再発火でも頭出しされるよう ApplyBinding に伝える（#27c）。</summary>
        public void HoldStart(int shortIndex)
        {
            if (_shorts == null || shortIndex < 0 || shortIndex >= _shorts.Count) return;
            bool wasTop = _held.Count > 0 && _held[_held.Count - 1] == shortIndex;
            _held.Remove(shortIndex);     // 重複除去（最上位へ繰り上げ）
            _held.Add(shortIndex);
            if (!wasTop) { _shortRestartPending = true; ShortFired?.Invoke(shortIndex); }
            ShortStateChanged?.Invoke();
        }

        /// <summary>shortIndex の発火を解除（離す）。</summary>
        public void HoldEnd(int shortIndex)
        {
            if (_held.Remove(shortIndex)) ShortStateChanged?.Invoke();
        }

        /// <summary>全 Short を離す。</summary>
        public void HoldReleaseAll()
        {
            if (_held.Count == 0) return;
            _held.Clear();
            ShortStateChanged?.Invoke();
        }

        /// <summary>表示/編集する Short タブを切り替える（発火状態は保持）。</summary>
        public void SelectShort(int index)
        {
            if (_shorts == null || index < 0 || index >= _shorts.Count) return;
            _activeShort = index;
        }

        /// <summary>pad(0..15) に割り当てられた Short index を返す（無ければ -1）。</summary>
        public int ShortForPad(int pad)
        {
            if (_shorts == null) return -1;
            for (int i = 0; i < _shorts.Count; i++)
                if (_shorts[i] != null && _shorts[i].pad == pad) return i;
            return -1;
        }

        /// <summary>
        /// パッド割当＝キーボードキー割当（07-10・MIDI 不在時のフォールバック）。
        /// 4×4 の各スロットに固定キーを割り当てる（Timeline.jsx の PAD_KEYS と一致）。
        /// </summary>
        static readonly string[] _padGlyphs =
            { "Q", "W", "E", "R", "A", "S", "D", "F", "Z", "X", "C", "V", "1", "2", "3", "4" };

        /// <summary>pad(0..15) の表示グリフ（キー文字）。範囲外は空。</summary>
        public static string PadGlyph(int pad) =>
            (pad >= 0 && pad < _padGlyphs.Length) ? _padGlyphs[pad] : "";

        /// <summary>pad(0..15) の Input System Key 名（数字は Digit* へ）。範囲外は空。</summary>
        public static string PadKeyName(int pad)
        {
            var g = PadGlyph(pad);
            if (string.IsNullOrEmpty(g)) return "";
            return char.IsDigit(g[0]) ? "Digit" + g : g;   // "1"→"Digit1" / "Q"→"Q"
        }

        /// <summary>shortIndex に pad を割り当てる（他 Short が同 pad を持てば奪取＝未割当化）。
        /// pad→key も同時に設定し、キーボード（MIDI 不在時）で発火できるようにする（07-10）。</summary>
        public void AssignPad(int shortIndex, int pad)
        {
            if (_shorts == null || shortIndex < 0 || shortIndex >= _shorts.Count) return;
            if (pad >= 0)
                for (int i = 0; i < _shorts.Count; i++)
                    if (i != shortIndex && _shorts[i] != null && _shorts[i].pad == pad)
                    { _shorts[i].pad = -1; _shorts[i].key = ""; }   // 奪取された側は key も外す
            var sh = _shorts[shortIndex];
            sh.pad = pad;
            sh.key = PadKeyName(pad);
            _shortsVersion++;
        }

        void PollShortInput()
        {
            var kb = Keyboard.current;
            if (_shorts == null || kb == null) return;

            for (int i = 0; i < _shorts.Count; i++)
            {
                var sh = _shorts[i];
                if (sh == null || !TryResolveKey(sh.key, out var key)) continue;
                var ctrl = kb[key];
                if (ctrl == null) continue;
                if (ctrl.wasPressedThisFrame)  HoldStart(i);
                if (ctrl.wasReleasedThisFrame) HoldEnd(i);
            }
        }

        bool TryResolveKey(string s, out Key key)
        {
            key = Key.None;
            if (string.IsNullOrEmpty(s)) return false;
            if (_keyCache.TryGetValue(s, out key)) return key != Key.None;
            Enum.TryParse(s, true, out key);  // 失敗時は Key.None のままキャッシュ（以後スキップ）
            _keyCache[s] = key;
            return key != Key.None;
        }

        // ---- クリップ・バインド（#27・opt-in）----
        // 実効の映像クリップが変わったら、その sourceId をライブラリ経由で VideoClip に解決し sink へ流す。
        // Short 表示中は holdLoop を sink の Loop へ反映（離脱時は Sequence 側の設定へ復元・#27c）。
        // Master Speed（Rate）は sink の再生速度へ常時反映。
        void ApplyBinding(bool force)
        {
            // 「同一クリップでも頭出し」フラグは毎フレーム消費（他フレームへ持ち越さない・#27c）。
            bool restartPending = _shortRestartPending;
            _shortRestartPending = false;

            var clip = ActiveVideoClip;
            bool changed = force || !ReferenceEquals(clip, _appliedClip);

            var top = TopShort;
            var videoSink = ExternalVideoDriver ? null : _videoSink;   // 外部ドライバ有効時は内蔵 sink を触らない（#39）
            if (videoSink != null)
            {
                if (top != null && _prevTopShort == null) _savedSinkLoop = videoSink.Loop;      // 退避
                else if (top == null && _prevTopShort != null) videoSink.Loop = _savedSinkLoop; // 復元
                if (top != null) videoSink.Loop = top.holdLoop;
                videoSink.Speed = _rate;   // Master Speed → 映像再生速度（差分時のみ実代入は Speed 内部で保証）
                // トランスポート再生/一時停止（＋Master Speed≒0 のフリーズ）を映像へ反映。
                // Short 発火中は最上位レイヤーとして常に再生（タイムライン停止中でも鳴らす）。
                bool shouldPlay = (_playing && _rate > 0.0001f) || top != null;
                videoSink.SetPlaying(shouldPlay);
            }
            _prevTopShort = top;

            ApplyAudioBinding(force);   // 音声は映像クリップ変更の有無に関わらず毎フレーム反映（Loop/Speed/再生状態）

            if (!changed) return;
            _appliedClip = clip;

            ActiveVideoClipChanged?.Invoke(clip);

            if (videoSink != null)
            {
                var vc = ResolveVideo(clip);
                if (vc != null)
                {
                    videoSink.SetClip(vc);
                    if (top != null && restartPending) videoSink.Restart();   // 同一クリップの再発火でも頭出し
                }
            }
        }

        /// <summary>Audio トラックの内部再生バインド（M13・#28a）。Short 押下中も音声レイヤーは持たず
        /// Sequence/Song 側を継続する（docs/07b §3.5.2）。Loop 退避/頭出しは映像専用（Short 用）で行わない。</summary>
        void ApplyAudioBinding(bool force)
        {
            if (_audioSink == null || ExternalAudioDriver) return;   // opt-out：純トランスポート／外部ミキサー優先（#39）

            var clip = ResolvedClipAt(TrackKind.Audio);
            var track = ResolvedAudioTrack();
            bool changed = force || !ReferenceEquals(clip, _appliedAudioClip);

            _audioSink.Loop = _loop;
            _audioSink.Speed = 1f;   // 音は等速・ピッチ不変（B9「動画だけライブ速度可変」・#28a の pitch=Rate を是正・#39）
            _audioSink.Volume = track != null ? track.volume : 1f;
            bool shouldPlay = _playing;
            _audioSink.SetPlaying(shouldPlay);

            bool resync = _audioResyncPending;
            _audioResyncPending = false;

            if (!changed)
            {
                if (resync && clip != null) _audioSink.SetTime(_phLocalTime - clip.start);
                return;
            }
            _appliedAudioClip = clip;

            var ac = ResolveAudio(clip);
            if (ac == null) return;   // 未解決時は現状維持（差し替えない）
            double local = clip != null ? _phLocalTime - clip.start : 0d;
            _audioSink.SetClip(ac, local);
        }

        /// <summary>ライブラリ項目の総数（左ドックのライブラリ連動・#37）。</summary>
        public int LibraryCount => _library != null ? _library.Count : 0;

        /// <summary>index のライブラリ項目（範囲外は null・#37）。</summary>
        public ClipAsset GetLibraryItem(int index) =>
            (_library != null && index >= 0 && index < _library.Count) ? _library[index] : null;

        /// <summary>アクティブ Short の clip.sourceId を id へ設定する（左ドックからの割当・#37）。
        /// 次フレームの ApplyBinding で再バインドされるよう _appliedClip を無効化する。</summary>
        public void AssignShortSource(string id)
        {
            var sh = ActiveShort;
            if (sh == null || sh.clip == null) return;
            sh.clip.sourceId = id;
            _shortsVersion++;
            _appliedClip = null;   // 差分ガードを無効化し、次フレームで確実に再バインドさせる
        }

        VideoClip ResolveVideo(Clip clip) => clip != null ? ResolveVideoAsset(clip.sourceId) : null;

        AudioClip ResolveAudio(Clip clip) => clip != null ? ResolveAudioAsset(clip.sourceId) : null;


        /// <summary>解決済み再生ヘッド（<see cref="_phSeq"/>/<see cref="_phLocalTime"/>・
        /// Update() で毎フレーム <see cref="ResolvePlayhead"/> が更新）でのクリップ検索。#27b。
        /// Audio トラックは muted なら解決対象から除外する（#28b・実際に鳴らさない）。</summary>
        Clip ResolvedClipAt(TrackKind kind)
        {
            var seq = _phSeq;
            if (seq == null) return null;
            double t = _phLocalTime;
            Clip found = null;   // 同時刻に複数あれば上のトラック（後勝ち）を採用
            for (int ti = 0; ti < seq.tracks.Count; ti++)
            {
                var track = seq.tracks[ti];
                if (track == null || !track.enabled || track.kind != kind) continue;
                if (kind == TrackKind.Audio && track.muted) continue;
                for (int ci = 0; ci < track.clips.Count; ci++)
                {
                    var c = track.clips[ci];
                    if (c != null && t >= c.start && t < c.End) { found = c; break; }
                }
            }
            return found;
        }

        /// <summary>解決済み再生ヘッドが指す（muted 除外後の）Audio トラック。volume 参照用（#28b）。
        /// 見つからなければ null。</summary>
        Track ResolvedAudioTrack()
        {
            var seq = _phSeq;
            if (seq == null) return null;
            double t = _phLocalTime;
            Track found = null;
            for (int ti = 0; ti < seq.tracks.Count; ti++)
            {
                var track = seq.tracks[ti];
                if (track == null || !track.enabled || track.kind != TrackKind.Audio || track.muted) continue;
                for (int ci = 0; ci < track.clips.Count; ci++)
                {
                    var c = track.clips[ci];
                    if (c != null && t >= c.start && t < c.End) { found = track; break; }
                }
            }
            return found;
        }

        /// <summary>再生コンテキストに応じて再生ヘッドを解決（Sequence コンテキストは ActiveSequence をそのまま、
        /// Song コンテキストは steps を先頭から歩いて ×repeat 連結後の該当 Sequence とローカル時刻を求める）。
        /// 未解決 step（参照 Sequence が見つからない）は時間軸に寄与せずスキップする（#27b）。
        /// 結果は <see cref="_phSeq"/>/<see cref="_phLocalTime"/>/<see cref="_currentSongStepIndex"/> に格納。</summary>
        void ResolvePlayhead()
        {
            if (_playbackContext != TabKind.Song)
            {
                _phSeq = ActiveSequence;
                _phLocalTime = _time;
                _currentSongStepIndex = -1;
                return;
            }

            var song = ActiveSong;
            if (song != null)
            {
                double running = 0.0;
                for (int i = 0; i < song.steps.Count; i++)
                {
                    var step = song.steps[i];
                    var seq = FindSequenceByName(step.sequenceName);
                    if (seq == null) continue;   // 未解決 step はスキップ（時間軸に寄与しない）
                    double seqLen = Math.Max(1.0, seq.length);
                    double stepLen = seqLen * Math.Max(1, step.repeat);
                    if (_time < running + stepLen)
                    {
                        _phSeq = seq;
                        _phLocalTime = (_time - running) % seqLen;
                        _currentSongStepIndex = i;
                        return;
                    }
                    running += stepLen;
                }
            }

            // 解決可能な step が無い（空 Song／全 step 未解決）・末尾超過（浮動小数誤差含む）。
            _phSeq = null;
            _phLocalTime = 0.0;
            _currentSongStepIndex = -1;
            if (_playing && !_loggedEmptySongWarning)
            {
                Debug.LogWarning("[ShowTimeline] Song に有効な Step がありません（未追加 or 参照 Sequence 不明）。Add Sequence で追加してください。");
                _loggedEmptySongWarning = true;
            }
        }

        /// <summary>アクティブ Song の総尺（解決可能な step の Σ(seq.length × repeat)・秒）。未解決/空は 0。</summary>
        double SongTotalLength()
        {
            var song = ActiveSong;
            if (song == null) return 0.0;
            double total = 0.0;
            for (int i = 0; i < song.steps.Count; i++)
            {
                var step = song.steps[i];
                var seq = FindSequenceByName(step.sequenceName);
                if (seq == null) continue;
                total += Math.Max(1.0, seq.length) * Math.Max(1, step.repeat);
            }
            return total;
        }

        /// <summary>名前で Sequence を検索（Song step の参照解決用）。見つからなければ null。</summary>
        Sequence FindSequenceByName(string name)
        {
            if (_sequences == null || string.IsNullOrEmpty(name)) return null;
            for (int i = 0; i < _sequences.Count; i++)
                if (_sequences[i] != null && _sequences[i].name == name) return _sequences[i];
            return null;
        }

        // ---- 既定 Sequence（スタンドアロンで即動くよう・U3 で VID2/AUD2 も追加し動的化のデモを充実）----
        static Sequence DefaultSequence()
        {
            var s = new Sequence { name = "Seq 01", length = 200.0 };
            var v1 = new Track { name = "VID 1", kind = TrackKind.Video, opacity = 1f };
            v1.clips.Add(new Clip { name = "CLIP A", start = 0,   duration = 52 });
            v1.clips.Add(new Clip { name = "CLIP B", start = 54,  duration = 68 });
            v1.clips.Add(new Clip { name = "CLIP C", start = 124, duration = 40 });
            var v2 = new Track { name = "VID 2", kind = TrackKind.Video, opacity = 0.72f };
            v2.clips.Add(new Clip { name = "OVERLAY", start = 24,  duration = 44 });
            v2.clips.Add(new Clip { name = "LOWERTHIRD", start = 132, duration = 48 });
            var a1 = new Track { name = "AUD 1", kind = TrackKind.Audio };
            a1.clips.Add(new Clip { name = "MASTER", start = 0, duration = 164 });
            var a2 = new Track { name = "AUD 2", kind = TrackKind.Audio, muted = true };
            a2.clips.Add(new Clip { name = "SFX", start = 28, duration = 20 });
            a2.clips.Add(new Clip { name = "SFX", start = 80, duration = 24 });
            s.tracks.Add(v1);
            s.tracks.Add(v2);
            s.tracks.Add(a1);
            s.tracks.Add(a2);
            return s;
        }

        // 既定 Short：UI のホールドボタンが即動くよう 1 枚用意（key は未割当＝既定でキーボードを
        // 占有しない。pad=0 に割当・バインドも sourceId 空で無効）。
        static Short DefaultShort()
        {
            return new Short { name = "Short A", pad = 0, key = PadKeyName(0), holdLoop = true,
                               clip = new Clip { name = "SHORT 1", duration = 8 } };
        }

        /// <summary>mm:ss.cc 形式（負値は絶対値・呼び出し側で符号付与）。UI 表示用。</summary>
        public static string FormatTime(double seconds)
        {
            if (seconds < 0) seconds = 0;
            int total = (int)seconds;
            int m = total / 60;
            int sec = total % 60;
            int cc = (int)((seconds - total) * 100.0);
            return $"{m:00}:{sec:00}.{cc:00}";
        }
    }
}
