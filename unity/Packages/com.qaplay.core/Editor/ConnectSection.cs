using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Qaplay.Editor.QaplayUi;

namespace Qaplay.Editor
{
    /// <summary>
    /// 설정 화면의 연동 한 무리(TC 시트, 버그를 올릴 곳). 종류는 러너가 알린다(qaplay modules의 connect에서 그 group).
    /// 고른 종류의 단계는 러너와 모듈이 답하고 이 화면은 그리기만 한다(ConnectView). 이어지면 설정 파일의 그 부분(sheet, issues)이 생긴다.
    /// 두 상태를 나눠 그린다: 이어져 있으면 무엇에 이어졌는지와 할 수 있는 일만, 아니면(또는 바꾸는 중이면) 종류를 고르고 단계를 위에서 아래로.
    /// </summary>
    sealed class ConnectSection
    {
        /// <summary>무리마다 다른 말과, 이어진 상태에서 더 할 수 있는 일.</summary>
        public sealed class Words
        {
            public Func<string> notConnected, changing, connectedNote, disconnect, noKinds;
            /// <summary>이어진 상태의 버튼 줄에 더하는 버튼들. 그 아래에 더 그릴 것은 below.</summary>
            public Action<ConnectSection> buttons, below;
        }

        readonly string m_Group, m_Part;
        readonly Words m_Words;
        // 러너가 알린 종류들(종류, 이름, 그것을 더한 모듈). 러너가 모르면 비어 있다
        List<(string type, string name, string module)> m_Kinds = new List<(string, string, string)>();
        readonly Dictionary<string, ConnectView> m_Views = new Dictionary<string, ConnectView>();
        int m_Kind; // 0: 사용하지 않음, 1부터 m_Kinds
        // 이어진 상태에서 "바꾸기"를 눌렀다
        bool m_Changing;
        public string Problem, Done;

        /// <param name="group">러너의 연동 무리(sheet, issues).</param>
        /// <param name="part">설정 파일에서 그 연동이 적히는 부분(sheet, issues).</param>
        public ConnectSection(string group, string part, Words words)
        {
            m_Group = group;
            m_Part = part;
            m_Words = words;
        }

        ConnectView View(string type) => m_Views.TryGetValue(type, out ConnectView view) ? view : m_Views[type] = new ConnectView(type);

        // 시트는 type을 적지 않으면 csv다
        string ConnectedType(Dictionary<string, object> settings) =>
            settings != null && settings.TryGetValue(m_Part, out object value) && value is Dictionary<string, object> part
                ? part.GetValueOrDefault("type") as string ?? (m_Part == "sheet" ? "csv" : null)
                : null;

        public void OnEnable(Dictionary<string, object> settings)
        {
            Problem = Done = null;
            m_Views.Clear();
            m_Kinds = new List<(string, string, string)>();
            if (QaplayModules.Read()?.GetValueOrDefault("connect") is List<object> flows)
                foreach (object entry in flows)
                    if (entry is Dictionary<string, object> flow && m_Group.Equals(flow.GetValueOrDefault("group")))
                        m_Kinds.Add(((string)flow["type"], (string)flow["name"], flow.GetValueOrDefault("module") as string));
            string type = ConnectedType(settings);
            m_Kind = type == null ? 0 : m_Kinds.FindIndex(kind => kind.type == type) + 1;
            // 이어진 것은 한 줄 설명과 여는 곳을 러너에게 받아 둔다
            if (m_Kind > 0) View(type).Ask("", SettingsFile);
        }

        public void OnGUI(Dictionary<string, object> settings)
        {
            string connectedType = ConnectedType(settings);
            ConnectView connected = connectedType == null ? null : View(connectedType);
            if (connected != null && !m_Changing)
            {
                DrawConnected(connected, connectedType);
                return;
            }
            if (connected != null)
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.HelpBox(m_Words.changing(), MessageType.None);
                    if (GUILayout.Button(L("Cancel", "취소"), GUILayout.Width(80), GUILayout.Height(38)))
                    {
                        m_Changing = false;
                        Problem = Done = null;
                        GUIUtility.ExitGUI();
                    }
                }
            else EditorGUILayout.HelpBox(m_Words.notConnected(), MessageType.None);

            DrawBrokenModules();
            if (m_Kinds.Count == 0)
            {
                Hint(m_Words.noKinds());
                return;
            }
            var labels = new List<string> { L("Not used", "사용하지 않음") };
            foreach ((string type, string name, string module) kind in m_Kinds) labels.Add(kind.name);
            int picked = GUILayout.Toolbar(m_Kind, labels.ToArray(), GUILayout.Height(24));
            if (picked != m_Kind)
            {
                m_Kind = picked;
                Problem = Done = null;
                GUI.FocusControl(null);
            }
            if (m_Kind == 0) return;
            ConnectView view = View(m_Kinds[m_Kind - 1].type);
            QaplayModules.WarnIfOutside(m_Kinds[m_Kind - 1].module);
            view.Draw(SettingsFile);
            Messages(view.Problem, view.Done);
            // 연결을 적었으면(설정 파일이 바뀌어 다시 읽힌다) 바꾸는 중이 끝난다
            if (view.Finished && view.Done != null)
            {
                m_Changing = false;
                Done = view.Done;
                view.Done = null;
            }
        }

        void DrawConnected(ConnectView connected, string type)
        {
            int known = m_Kinds.FindIndex(kind => kind.type == type);
            EditorGUILayout.HelpBox(L("Connected. ", "연결되어 있습니다. ") + (connected.Connected ?? type) + "\n" + m_Words.connectedNote(), MessageType.Info);
            if (known < 0)
                EditorGUILayout.HelpBox(L("The runner on this PC has no module for ", "이 PC의 러너에 이것의 모듈이 없습니다: ") + type
                                        + L(", so it cannot use these settings. The runner comes with its modules folder.", ". 그래서 러너가 이 설정을 쓰지 못합니다. 러너를 받을 때 modules 폴더가 함께 옵니다."),
                    MessageType.Error);
            string url = connected.Url;
            if (url != null) EditorGUILayout.SelectableLabel(url, EditorStyles.miniLabel, GUILayout.Height(16));
            if (known >= 0) QaplayModules.WarnIfOutside(m_Kinds[known].module);
            using (new EditorGUILayout.HorizontalScope())
            {
                m_Words.buttons?.Invoke(this);
                if (url != null && GUILayout.Button(L("Open it", "열기"), GUILayout.Height(24))) Open(url);
                if (GUILayout.Button(L("Change...", "다른 것으로 바꾸기..."), GUILayout.Height(24)))
                {
                    m_Changing = true;
                    Problem = Done = null;
                    m_Kind = known + 1;
                }
                if (GUILayout.Button(L("Disconnect...", "연결 끊기..."), GUILayout.Height(24))
                    && EditorUtility.DisplayDialog("qaplay", m_Words.disconnect(), L("Disconnect", "끊기"), L("Cancel", "취소")))
                {
                    ChangeSettings(json => json.Remove(m_Part));
                    m_Kind = 0;
                    Problem = Done = null;
                    m_Views.Clear();
                    GUIUtility.ExitGUI();
                }
            }
            Messages(Problem, Done);
            m_Words.below?.Invoke(this);
        }

        // 웹 주소는 브라우저로, 파일은 그 파일의 프로그램으로
        static void Open(string where)
        {
            if (where.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || where.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) Application.OpenURL(where);
            else if (System.IO.File.Exists(where)) EditorUtility.OpenWithDefaultApp(where);
        }

        static void Messages(string problem, string done)
        {
            if (problem != null) EditorGUILayout.HelpBox(problem.Trim(), MessageType.Error);
            if (done != null) EditorGUILayout.HelpBox(done.Trim(), MessageType.Info);
        }

        // 러너에 있는데 읽지 못한 모듈: 그 까닭
        static void DrawBrokenModules()
        {
            if (!(QaplayModules.Read()?.GetValueOrDefault("modules") is List<object> modules)) return;
            foreach (object entry in modules)
                if (entry is Dictionary<string, object> module && module.GetValueOrDefault("problem") is string problem)
                    EditorGUILayout.HelpBox(L("The runner could not load its module ", "러너가 모듈을 읽지 못했습니다: ") + module["name"] + " — " + problem, MessageType.Error);
        }
    }
}
