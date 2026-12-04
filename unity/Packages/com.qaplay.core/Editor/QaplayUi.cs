using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Qaplay.Editor
{
    /// <summary>qaplay의 에디터 화면이 함께 쓰는 것: 화면의 말(언어), 글과 버튼의 모양, 프로젝트 설정 파일.</summary>
    static class QaplayUi
    {
        const string LanguageKey = "qaplay.language";

        /// <summary>화면의 언어: auto(PC의 언어), en, ko. 이 PC의 이 사용자에게만 적용된다.</summary>
        public static string Language
        {
            get => EditorPrefs.GetString(LanguageKey, "auto");
            set => EditorPrefs.SetString(LanguageKey, value);
        }

        public static bool Korean => Language == "ko" || Language == "auto" && Application.systemLanguage == SystemLanguage.Korean;

        public static string L(string english, string korean) => Korean ? korean : english;

        public static string ProjectFolder => Directory.GetParent(Application.dataPath).FullName;

        /// <summary>프로젝트 설정 파일. 러너가 읽고, 저장소에 넣는다.</summary>
        public static string SettingsFile => Path.Combine(ProjectFolder, "qaplay.json");

        /// <summary>프로젝트 안의 경로는 프로젝트 기준으로 적는다(설정 파일을 다른 PC로 옮겨도 맞게). 밖이면 전체 경로다.</summary>
        public static string Relative(string path)
        {
            string relative = Path.GetRelativePath(ProjectFolder, path);
            return (relative.StartsWith("..") || Path.IsPathRooted(relative) ? path : relative).Replace('\\', '/');
        }

        // ---- 설정 파일 ----

        /// <summary>프로젝트 설정 파일의 내용(SettingsFileIO.Read).</summary>
        public static Dictionary<string, object> ReadSettings(out string error) => SettingsFileIO.Read(SettingsFile, out error);

        /// <summary>프로젝트 설정 파일의 일부를 바꾼다(SettingsFileIO.Change).</summary>
        public static bool ChangeSettings(Action<Dictionary<string, object>> change) => SettingsFileIO.Change(SettingsFile, change);

        public static Dictionary<string, object> Section(Dictionary<string, object> json, string name) => SettingsFileIO.Section(json, name);

        // ---- 그리기 ----

        // 긴 글은 창의 폭에 맞춰 여러 줄로 꺾인다
        public static void Hint(string text) => GUILayout.Label(text, EditorStyles.wordWrappedMiniLabel);

        public static void Title(string text)
        {
            EditorGUILayout.Space(10);
            GUILayout.Label(text, EditorStyles.boldLabel);
        }

        // 한 줄: 설명과, 그 페이지를 여는 버튼
        public static void Step(string text, string button, string url)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(text, EditorStyles.wordWrappedLabel);
                if (GUILayout.Button(button, GUILayout.Width(150))) Application.OpenURL(url);
            }
        }

        public static void Copyable(string text)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.SelectableLabel(text, EditorStyles.textField, GUILayout.Height(EditorGUIUtility.singleLineHeight));
                if (GUILayout.Button(L("Copy", "복사"), GUILayout.Width(60))) EditorGUIUtility.systemCopyBuffer = text;
            }
        }

        /// <summary>러너를 부르는 동안 진행 막대를 보여 준다.</summary>
        public static QaplayRunner.Result Call(string busy, params string[] arguments)
        {
            EditorUtility.DisplayProgressBar("qaplay", busy, 0.5f);
            try
            {
                return QaplayRunner.Run(ProjectFolder, arguments);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }
    }
}
