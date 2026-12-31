using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RewriteReality.EditorTools
{
    /// <summary>
    /// 開いているシーンを点検し、「NG（動かない）」「注意」「OK」を Console に 1 件のまとめとして出す。
    /// private な SerializeField は SerializedObject 経由で読む（実行時コードは変更しない）。
    /// </summary>
    public static class SceneCheck
    {
        const string MainScenePath = "Assets/Scenes/Main.unity";
        const string ShaderFolder = "Assets/Shaders";

        sealed class Result
        {
            public readonly List<string> Ng = new List<string>();
            public readonly List<string> Warn = new List<string>();
            public readonly List<string> Ok = new List<string>();
        }

        [Serializable]
        struct TrackFrames
        {
            public TrackFrame[] frames;
        }

        [Serializable]
        struct TrackFrame
        {
            public float[] bl;
        }

        [MenuItem("RewriteReality/シーン点検")]
        static void RunMenu() => Run();

        /// <summary>点検を実行する。戻り値は NG の件数。</summary>
        public static int Run()
        {
            var r = new Result();

            CheckMissingScripts(r);
            var manager = CheckManager(r);
            CheckTimelineDrivers(r);
            CheckTimelines(r);
            CheckDoubleDecode(r, manager);
            CheckShaders(r);
            CheckDefaultTrack(r);
            CheckMic(r);

            Report(r);
            return r.Ng.Count;
        }

        /// <summary>バッチ実行用：Main.unity を開いて点検し、NG があれば終了コード 1。</summary>
        public static void RunBatch()
        {
            int code;
            try
            {
                EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Single);
                code = Run() > 0 ? 1 : 0;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                code = 1;
            }
            EditorApplication.Exit(code);
        }

        // ---- 点検項目 ----

        static void CheckMissingScripts(Result r)
        {
            int total = 0;
            foreach (var t in FindAll<Transform>())
            {
                int n = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                if (n == 0) continue;
                total += n;
                r.Ng.Add($"スクリプト欠落のコンポーネント {n} 件: {PathOf(t)}");
            }
            if (total == 0) r.Ok.Add("スクリプト欠落なし");
        }

        static Manager CheckManager(Result r)
        {
            var managers = FindAll<Manager>();
            if (managers.Count == 0)
            {
                r.Ng.Add("Manager がシーンにありません");
                return null;
            }

            foreach (var m in managers)
            {
                var so = new SerializedObject(m);
                int before = r.Ng.Count + r.Warn.Count;
                foreach (var name in new[] { "_compositor", "_effectChain", "_output", "_camera" })
                    if (IsUnset(so, name)) r.Ng.Add($"Manager.{name} が未設定です");
                foreach (var name in new[] { "_layers", "_surfaces", "_audio" })
                    if (IsUnset(so, name)) r.Warn.Add($"Manager.{name} が未設定です");
                if (r.Ng.Count + r.Warn.Count == before) r.Ok.Add("Manager の参照はすべて設定済み");
            }
            return managers[0];
        }

        static void CheckTimelineDrivers(Result r)
        {
            CheckPresent<TimelineVideoLayers>(r);
            CheckPresent<TimelineAudioMixer>(r);
        }

        static void CheckPresent<T>(Result r) where T : Behaviour
        {
            foreach (var c in FindAll<T>())
            {
                if (!IsOn(c)) continue;
                r.Ok.Add($"{typeof(T).Name} あり");
                return;
            }
            r.Warn.Add($"有効な {typeof(T).Name} がありません");
        }

        static void CheckTimelines(Result r)
        {
            var timelines = FindAll<ShowTimeline>();
            if (timelines.Count == 0)
            {
                r.Warn.Add("ShowTimeline がシーンにありません");
                return;
            }

            foreach (var timeline in timelines)
            {
                var so = new SerializedObject(timeline);
                int before = r.Ng.Count + r.Warn.Count;
                var ids = CheckLibrary(r, so);
                CheckSequences(r, so, ids);
                CheckShorts(r, so, ids);
                if (r.Ng.Count + r.Warn.Count == before) r.Ok.Add("ShowTimeline のライブラリとクリップ参照は正常");
            }
        }

        static HashSet<string> CheckLibrary(Result r, SerializedObject so)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var library = so.FindProperty("_library");
            if (library == null)
            {
                r.Ng.Add("ShowTimeline._library が読めません（フィールド名が変わった可能性）");
                return ids;
            }

            for (int i = 0; i < library.arraySize; i++)
            {
                var asset = library.GetArrayElementAtIndex(i);
                string id = asset.FindPropertyRelative("id").stringValue;
                string label = $"_library[{i}] \"{id}\"";

                if (string.IsNullOrEmpty(id)) r.Ng.Add($"{label}: id が空です");
                else if (!ids.Add(id)) r.Ng.Add($"{label}: id が重複しています");

                if (asset.FindPropertyRelative("video").objectReferenceValue == null &&
                    asset.FindPropertyRelative("audio").objectReferenceValue == null)
                    r.Ng.Add($"{label}: video も audio もありません");

                string track = asset.FindPropertyRelative("track").stringValue;
                if (!string.IsNullOrEmpty(track) &&
                    !File.Exists(Path.Combine(Application.streamingAssetsPath, track)))
                    r.Ng.Add($"{label}: StreamingAssets/{track} がありません");
            }
            return ids;
        }

        static void CheckSequences(Result r, SerializedObject so, HashSet<string> ids)
        {
            var sequences = so.FindProperty("_sequences");
            if (sequences == null)
            {
                r.Ng.Add("ShowTimeline._sequences が読めません（フィールド名が変わった可能性）");
                return;
            }

            for (int s = 0; s < sequences.arraySize; s++)
            {
                var seq = sequences.GetArrayElementAtIndex(s);
                string seqName = seq.FindPropertyRelative("name").stringValue;
                var tracks = seq.FindPropertyRelative("tracks");
                for (int t = 0; t < tracks.arraySize; t++)
                {
                    var track = tracks.GetArrayElementAtIndex(t);
                    string trackName = track.FindPropertyRelative("name").stringValue;
                    var clips = track.FindPropertyRelative("clips");
                    for (int c = 0; c < clips.arraySize; c++)
                        CheckClip(r, clips.GetArrayElementAtIndex(c), ids, $"{seqName} / {trackName} / クリップ{c}");
                }
            }
        }

        static void CheckShorts(Result r, SerializedObject so, HashSet<string> ids)
        {
            var shorts = so.FindProperty("_shorts");
            if (shorts == null)
            {
                r.Ng.Add("ShowTimeline._shorts が読めません（フィールド名が変わった可能性）");
                return;
            }

            for (int i = 0; i < shorts.arraySize; i++)
            {
                var sh = shorts.GetArrayElementAtIndex(i);
                string name = sh.FindPropertyRelative("name").stringValue;
                CheckClip(r, sh.FindPropertyRelative("clip"), ids, $"Short \"{name}\"");
            }
        }

        static void CheckClip(Result r, SerializedProperty clip, HashSet<string> ids, string where)
        {
            string sourceId = clip.FindPropertyRelative("sourceId").stringValue;
            if (string.IsNullOrEmpty(sourceId)) r.Warn.Add($"{where}: sourceId が空です");
            else if (!ids.Contains(sourceId)) r.Ng.Add($"{where}: sourceId \"{sourceId}\" が _library にありません");
        }

        static void CheckDoubleDecode(Result r, Manager manager)
        {
            if (manager == null || IsUnset(new SerializedObject(manager), "_layers")) return;
            foreach (var video in FindAll<SourceVideo>())
            {
                if (!IsUnset(new SerializedObject(video), "_clip"))
                    r.Warn.Add($"SourceVideo._clip が残っています（Manager._layers と二重デコード）: {PathOf(video.transform)}");
            }
        }

        static void CheckShaders(Result r)
        {
            var settings = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            var included = settings.Length > 0
                ? new SerializedObject(settings[0]).FindProperty("m_AlwaysIncludedShaders")
                : null;
            if (included == null)
            {
                r.Ng.Add("GraphicsSettings の Always Included Shaders が読めません");
                return;
            }

            var set = new HashSet<UnityEngine.Object>();
            for (int i = 0; i < included.arraySize; i++)
            {
                var o = included.GetArrayElementAtIndex(i).objectReferenceValue;
                if (o != null) set.Add(o);
            }

            int before = r.Ng.Count;
            foreach (var guid in AssetDatabase.FindAssets("t:Shader", new[] { ShaderFolder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase)) continue;
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (shader == null || !set.Contains(shader))
                    r.Ng.Add($"{path} が Always Included Shaders にありません（ビルドで消えます）");
            }
            if (r.Ng.Count == before) r.Ok.Add("シェーダはすべて Always Included に登録済み");
        }

        static void CheckDefaultTrack(Result r)
        {
            string path = Path.Combine(Application.streamingAssetsPath, "track.json");
            if (!File.Exists(path))
            {
                r.Warn.Add("StreamingAssets/track.json がありません（四隅は FullFrame のまま）");
                return;
            }

            try
            {
                var data = JsonUtility.FromJson<TrackFrames>(File.ReadAllText(path));
                int count = data.frames != null ? data.frames.Length : 0;
                if (count <= 1) r.Warn.Add($"StreamingAssets/track.json が {count} フレームだけです（仮データ）");
                else r.Ok.Add($"track.json {count} フレーム");
            }
            catch (Exception e)
            {
                r.Warn.Add($"StreamingAssets/track.json を読めません: {e.Message}");
            }
        }

        static void CheckMic(Result r)
        {
            foreach (var mic in FindAll<MicInput>())
            {
                if (!IsOn(mic)) continue;
                r.Warn.Add($"MicInput が有効です（スピーカー使用時はハウリングします）: {PathOf(mic.transform)}");
                return;
            }
            r.Ok.Add("MicInput は無効または未配置");
        }

        // ---- 補助 ----

        /// <summary>開いている全シーンから、非アクティブも含めて集める。</summary>
        static List<T> FindAll<T>() where T : Component
        {
            var list = new List<T>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects())
                    list.AddRange(root.GetComponentsInChildren<T>(true));
            }
            return list;
        }

        static bool IsOn(Behaviour b) => b.enabled && b.gameObject.activeInHierarchy;

        static bool IsUnset(SerializedObject so, string name)
        {
            var p = so.FindProperty(name);
            return p == null || p.objectReferenceValue == null;
        }

        static string PathOf(Transform t)
        {
            string path = t.name;
            for (var p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        static void Report(Result r)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"[シーン点検] {SceneManager.GetActiveScene().name}: NG {r.Ng.Count} 件 / 注意 {r.Warn.Count} 件 / OK {r.Ok.Count} 件");
            Section(sb, "NG（動かない）", r.Ng);
            Section(sb, "注意", r.Warn);
            Section(sb, "OK", r.Ok);

            string text = sb.ToString();
            if (r.Ng.Count > 0) Debug.LogError(text);
            else if (r.Warn.Count > 0) Debug.LogWarning(text);
            else Debug.Log(text);
        }

        static void Section(StringBuilder sb, string title, List<string> lines)
        {
            if (lines.Count == 0) return;
            sb.AppendLine($"■ {title}");
            foreach (var line in lines) sb.AppendLine("  - " + line);
        }
    }
}
