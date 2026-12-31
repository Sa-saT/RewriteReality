using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RewriteReality.EditorTools
{
    /// <summary>
    /// シーン点検を通ったら、macOS（Apple Silicon）向けアプリをリポジトリ直下の Builds/ へ出力する。
    /// </summary>
    public static class BuildMac
    {
        const string Title = "macOS アプリをビルド";

        [MenuItem("RewriteReality/macOS アプリをビルド")]
        static void BuildMenu()
        {
            // ビルドは保存済みのシーンを使うので、未保存の変更は先に確認する。
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            if (!Build(out string message))
                EditorUtility.DisplayDialog(Title, message, "OK");
            else
                EditorUtility.RevealInFinder(OutputPath);
        }

        /// <summary>バッチ実行用：失敗時は終了コード 1。</summary>
        public static void RunBatch()
        {
            int code;
            try
            {
                code = Build(out _) ? 0 : 1;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                code = 1;
            }
            EditorApplication.Exit(code);
        }

        static string OutputPath =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "../../Builds/RewriteReality.app"));

        static bool Build(out string message)
        {
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            if (scenes.Length == 0) return Fail("Build Settings に有効なシーンがありません。", out message);

            // 点検対象を実際にビルドする先頭シーンに揃える。
            if (SceneManager.sceneCount != 1 || SceneManager.GetActiveScene().path != scenes[0])
                EditorSceneManager.OpenScene(scenes[0], OpenSceneMode.Single);

            int ng = SceneCheck.Run();
            if (ng > 0) return Fail($"シーン点検で NG が {ng} 件あるため中止しました。Console を確認してください。", out message);

            SetArm64();

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = OutputPath,
                target = BuildTarget.StandaloneOSX,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None,
            });

            var summary = report.summary;
            if (summary.result != BuildResult.Succeeded)
                return Fail($"ビルドに失敗しました（{summary.result}・エラー {summary.totalErrors} 件）。Console を確認してください。", out message);

            message = "ビルド完了: " + OutputPath;
            Debug.Log("[ビルド] " + message);
            return true;
        }

        static bool Fail(string reason, out string message)
        {
            message = reason;
            Debug.LogError("[ビルド] " + reason);
            return false;
        }

        // UnityEditor.OSXStandalone は macOS ビルドモジュール内にあるため、参照を足さずリフレクションで設定する。
        static void SetArm64()
        {
            var property = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("UnityEditor.OSXStandalone.UserBuildSettings"))
                .FirstOrDefault(t => t != null)
                ?.GetProperty("architecture");

            if (property == null || !property.PropertyType.IsEnum || !property.CanWrite)
            {
                Debug.LogWarning("[ビルド] アーキテクチャを自動設定できません。Build Settings で Apple silicon を選んでください。");
                return;
            }
            property.SetValue(null, Enum.Parse(property.PropertyType, "ARM64"));
        }
    }
}
