using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using static Qaplay.Editor.QaplayUi;

namespace Qaplay.Editor
{
    /// <summary>
    /// 연동 화면 하나(qaplay connect TYPE). 러너에게 다음 단계를 묻고, 받은 화면(단계, 칸, 버튼)을 그린다. 어떤 도구인지는 모른다: 모듈이 답한다.
    /// 칸의 답은 표준 입력으로만 넘긴다. 비밀(토큰)은 보낸 뒤 지우고 어디에도 적지 않는다.
    /// </summary>
    public sealed class ConnectView
    {
        public readonly string Type;
        /// <summary>러너가 마지막으로 준 화면. 아직 묻지 않았으면 null.</summary>
        public Dictionary<string, object> Page { get; private set; }
        public string Problem, Done;
        readonly Dictionary<string, string> m_Answers = new Dictionary<string, string>();

        public ConnectView(string type) => Type = type;

        public string Answer(string key) => m_Answers.TryGetValue(key, out string value) ? value : null;
        public void SetAnswer(string key, string value) => m_Answers[key] = value;

        /// <summary>이어져 있을 때의 한 줄과 그 도구의 주소. 이어져 있지 않으면 null.</summary>
        public string Connected => Page?.GetValueOrDefault("connected") as string;
        public string Url => Page?.GetValueOrDefault("url") as string;
        /// <summary>마지막 답으로 모듈이 연결을 설정에 적었다.</summary>
        public bool Finished => true.Equals(Page?.GetValueOrDefault("finished"));

        /// <summary>러너에게 묻는다. action은 누른 버튼의 이름(처음 열거나 칸이 바뀌었으면 ""). 설정 파일은 모듈이 쓴다(연결).</summary>
        public void Ask(string action, string settingsFile)
        {
            string input = Json.Write(new Dictionary<string, object> { ["action"] = action, ["answers"] = new Dictionary<string, object>(Copy(m_Answers)) });
            QaplayRunner.Result result;
            EditorUtility.DisplayProgressBar("qaplay", L("Asking the runner...", "러너에게 묻는 중..."), 0.5f);
            try
            {
                result = QaplayRunner.RunWithInput(ProjectFolder, input, "connect", Type, "--settings", settingsFile, "--lang", Korean ? "ko" : "en", "--json");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            Forget();
            if (result.json == null)
            {
                Problem = (result.error.Length > 0 ? result.error : result.output).Trim();
                Done = null;
                return;
            }
            Apply(result.json);
        }

        static Dictionary<string, object> Copy(Dictionary<string, string> answers)
        {
            var copy = new Dictionary<string, object>();
            foreach (KeyValuePair<string, string> pair in answers) copy[pair.Key] = pair.Value;
            return copy;
        }

        // 비밀은 한 번 보내면 지운다
        void Forget()
        {
            foreach (Dictionary<string, object> field in Fields(Page))
                if (true.Equals(field.GetValueOrDefault("secret"))) m_Answers.Remove((string)field["key"]);
        }

        /// <summary>받은 화면을 쓴다. 단계가 없으면(잘못된 답) 앞의 화면을 그대로 두고 까닭만 바꾼다. 칸의 값은 러너의 것을 따른다.</summary>
        public void Apply(Dictionary<string, object> page)
        {
            Problem = page.GetValueOrDefault("problem") as string;
            Done = page.GetValueOrDefault("done") as string;
            if (!(page.GetValueOrDefault("steps") is List<object> steps) || steps.Count == 0) return;
            Page = page;
            foreach (Dictionary<string, object> field in Fields(page))
                if (!true.Equals(field.GetValueOrDefault("secret"))) m_Answers[(string)field["key"]] = field.GetValueOrDefault("value") as string ?? "";
        }

        static IEnumerable<Dictionary<string, object>> Fields(Dictionary<string, object> page)
        {
            if (!(page?.GetValueOrDefault("steps") is List<object> steps)) yield break;
            foreach (object step in steps)
                if (((Dictionary<string, object>)step).GetValueOrDefault("fields") is List<object> fields)
                    foreach (object field in fields)
                        yield return (Dictionary<string, object>)field;
        }

        /// <summary>단계들을 위에서 아래로 그린다. 버튼을 누르거나 다시 물을 칸이 바뀌면 묻는다.</summary>
        public void Draw(string settingsFile)
        {
            if (Page == null) Ask("", settingsFile);
            if (Page == null)
            {
                if (Problem != null) EditorGUILayout.HelpBox(Problem, MessageType.Error);
                return;
            }
            if (Page.GetValueOrDefault("intro") is string intro) Hint(intro);
            string pressed = null;
            foreach (object entry in (List<object>)Page["steps"])
            {
                var step = (Dictionary<string, object>)entry;
                Title((string)step["title"]);
                string text = step.GetValueOrDefault("text") as string, link = step.GetValueOrDefault("link") as string;
                if (link != null)
                {
                    Step(text ?? "", step.GetValueOrDefault("linkLabel") as string ?? link, link);
                    // 모듈이 낸 링크는 어디로 가는지 그대로 보인다
                    EditorGUILayout.SelectableLabel(link, EditorStyles.miniLabel, GUILayout.Height(16));
                }
                else if (text != null) EditorGUILayout.LabelField(text, EditorStyles.wordWrappedLabel);
                foreach (object one in step.GetValueOrDefault("fields") as List<object> ?? new List<object>())
                    if (DrawField((Dictionary<string, object>)one)) pressed = "";
                if (step.GetValueOrDefault("button") is string button && GUILayout.Button((string)step["buttonLabel"], GUILayout.Height(26))) pressed = button;
                if (step.GetValueOrDefault("hint") is string hint) Hint(hint);
            }
            if (pressed != null)
            {
                GUI.FocusControl(null);
                Ask(pressed, settingsFile);
                GUIUtility.ExitGUI();
            }
        }

        // 칸 하나. 다시 물을 칸(ask)이 바뀌었으면 true
        bool DrawField(Dictionary<string, object> field)
        {
            string key = (string)field["key"], label = (string)field["label"], value = Answer(key) ?? "";
            string changed;
            if (true.Equals(field.GetValueOrDefault("copy")))
            {
                // 적는 칸이 아니라 복사해 쓰는 값
                EditorGUILayout.LabelField(label, EditorStyles.wordWrappedLabel);
                Copyable(field.GetValueOrDefault("value") as string ?? "");
                return false;
            }
            if (field.GetValueOrDefault("pick") is string pick)
            {
                // 파일 고르기: 고른 경로는 프로젝트 폴더 기준으로 넘긴다
                string extension = field.GetValueOrDefault("extension") as string ?? "";
                using (new EditorGUILayout.HorizontalScope())
                {
                    changed = EditorGUILayout.DelayedTextField(label, value);
                    if (GUILayout.Button(L("Pick...", "고르기..."), GUILayout.Width(70)))
                    {
                        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                        string folder = extension == "json" && Directory.Exists(downloads) ? downloads : ProjectFolder;
                        string picked = EditorUtility.OpenFilePanel(label, folder, extension);
                        if (picked.Length > 0) changed = Relative(picked);
                    }
                    if (pick == "new" && GUILayout.Button(L("New...", "새로 만들기..."), GUILayout.Width(100)))
                    {
                        string picked = EditorUtility.SaveFilePanel(label, ProjectFolder, "tc." + extension, extension);
                        if (picked.Length > 0) changed = Relative(picked);
                    }
                }
            }
            else if (field.GetValueOrDefault("choices") is List<object> choices)
            {
                var values = choices.ConvertAll(choice => (string)((Dictionary<string, object>)choice)["value"]);
                var labels = choices.ConvertAll(choice => (string)((Dictionary<string, object>)choice)["label"]);
                int picked = EditorGUILayout.Popup(label, Mathf.Max(0, values.IndexOf(value)), labels.ToArray());
                changed = values.Count == 0 ? value : values[picked];
            }
            else if (true.Equals(field.GetValueOrDefault("secret"))) changed = EditorGUILayout.PasswordField(label, value);
            else if (true.Equals(field.GetValueOrDefault("ask"))) changed = EditorGUILayout.DelayedTextField(label, value);
            else changed = EditorGUILayout.TextField(label, value);
            if (changed == value) return false;
            m_Answers[key] = changed;
            return true.Equals(field.GetValueOrDefault("ask"));
        }
    }
}
