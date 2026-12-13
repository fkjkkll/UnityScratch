using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GameLogic.EditorTools
{
    /// <summary>
    /// 场景启动器：列出 Assets 下所有场景，按 Open 次数排序，支持在 Project 中 Ping 与打开。
    /// Open 次数记录在 EditorPrefs（键前缀 GameLogic.SceneLauncher.OpenCount.）。
    /// </summary>
    internal sealed class SceneLauncherWindow : EditorWindow
    {
        private const string OpenCountKeyPrefix = "GameLogic.SceneLauncher.OpenCount.";

        private readonly List<SceneEntry> _scenes = new List<SceneEntry>();
        private Vector2 _scroll;

        private sealed class SceneEntry
        {
            public string Path;
            public string Name;
            public int OpenCount;
        }

        [MenuItem("Tools/Scenes/Scene Launcher")]
        private static void OpenWindow()
        {
            var window = GetWindow<SceneLauncherWindow>(false, "Scene Launcher", true);
            window.minSize = new Vector2(360f, 240f);
            window.Show();
        }

        private void OnEnable()
        {
            RefreshScenes();
        }

        private void RefreshScenes()
        {
            _scenes.Clear();

            string[] guids = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrEmpty(path) ||
                    !path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                _scenes.Add(new SceneEntry
                {
                    Path = path,
                    Name = System.IO.Path.GetFileNameWithoutExtension(path),
                    OpenCount = EditorPrefs.GetInt(OpenCountKeyPrefix + path, 0),
                });
            }

            _scenes.Sort(CompareEntries);
            Repaint();
        }

        private static int CompareEntries(SceneEntry left, SceneEntry right)
        {
            int byCount = right.OpenCount.CompareTo(left.OpenCount);
            return byCount != 0 ? byCount : string.CompareOrdinal(left.Path, right.Path);
        }

        private void OnGUI()
        {
            DrawToolbar();
            DrawSceneList();
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("Refresh", EditorStyles.toolbarButton, GUILayout.Width(70f)))
                {
                    RefreshScenes();
                }

                GUILayout.FlexibleSpace();
                GUILayout.Label($"{_scenes.Count} 个场景", EditorStyles.miniLabel);
            }
        }

        private void DrawSceneList()
        {
            if (_scenes.Count == 0)
            {
                EditorGUILayout.HelpBox("Assets 下没有找到场景。", MessageType.Info);
                return;
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            for (int i = 0; i < _scenes.Count; i++)
            {
                DrawRow(_scenes[i]);
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawRow(SceneEntry entry)
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                var label = new GUIContent(entry.Name, entry.Path);
                GUILayout.Label(label, EditorStyles.boldLabel, GUILayout.MinWidth(80f), GUILayout.ExpandWidth(true));

                if (GUILayout.Button(new GUIContent("Pin", "在 Project 窗口中定位该场景"),
                        EditorStyles.toolbarButton, GUILayout.Width(48f)))
                {
                    Ping(entry);
                }

                if (GUILayout.Button(new GUIContent("Open", "打开该场景（丢弃当前未保存修改）"),
                        EditorStyles.toolbarButton, GUILayout.Width(52f)))
                {
                    OpenScene(entry);
                }
            }
        }

        private static void Ping(SceneEntry entry)
        {
            SceneAsset asset = AssetDatabase.LoadAssetAtPath<SceneAsset>(entry.Path);
            if (asset == null)
            {
                return;
            }

            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
        }

        private void OpenScene(SceneEntry entry)
        {
            Scene scene = EditorSceneManager.OpenScene(entry.Path);
            if (!scene.IsValid())
            {
                Debug.LogError($"[SceneLauncher] 打开场景失败：{entry.Path}");
                return;
            }

            entry.OpenCount = EditorPrefs.GetInt(OpenCountKeyPrefix + entry.Path, 0) + 1;
            EditorPrefs.SetInt(OpenCountKeyPrefix + entry.Path, entry.OpenCount);
            _scenes.Sort(CompareEntries);
            Repaint();
        }
    }
}
