using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Qaplay.Editor.QaplayUi;

namespace Qaplay.Editor
{
    /// <summary>
    /// 설정 화면의 "버그를 올릴 곳" 부분. 버그 리포트는 늘 이 PC의 폴더에 있고, 이슈 관리 도구를 이으면 거기에도 올라간다(설정의 issues).
    /// 도구의 종류는 러너의 모듈이 알린다(qaplay modules의 connect). 고른 종류의 단계는 모듈이 답하고 이 화면은 그리기만 한다(ConnectView).
    /// </summary>
    sealed class IssueSetupView
    {
        // 러너의 모듈이 더하는 도구들(종류, 이름, 그것을 더한 모듈). 러너가 모르면 비어 있다
        List<(string type, string name, string module)> m_Kinds = new List<(string, string, string)>();
        readonly Dictionary<string, ConnectView> m_Views = new Dictionary<string, ConnectView>();
        int m_Kind; // 0: 사용하지 않음, 1부터 m_Kinds
        // 이어진 상태에서 "다른 곳으로 바꾸기"를 눌렀다
        bool m_Changing;
        string m_Problem, m_Done;

        ConnectView View(string type) => m_Views.TryGetValue(type, out ConnectView view) ? view : m_Views[type] = new ConnectView(type);

        public void OnEnable(Dictionary<string, object> settings)
        {
            m_Problem = m_Done = null;
            m_Views.Clear();
            m_Kinds = new List<(string, string, string)>();
            if (QaplayModules.Read()?.GetValueOrDefault("connect") is List<object> flows)
                foreach (object entry in flows)
                    if (entry is Dictionary<string, object> flow && "issues".Equals(flow.GetValueOrDefault("group")))
                        m_Kinds.Add(((string)flow["type"], (string)flow["name"], flow.GetValueOrDefault("module") as string));
            string type = Issues(settings)?.GetValueOrDefault("type") as string;
            m_Kind = type == null ? 0 : m_Kinds.FindIndex(kind => kind.type == type) + 1;
            // 이어진 도구는 한 줄 설명과 주소를 모듈에게 받아 둔다
            if (m_Kind > 0) View(type).Ask("", SettingsFile);
        }

        static Dictionary<string, object> Issues(Dictionary<string, object> settings) =>
            settings != null && settings.TryGetValue("issues", out object value) ? value as Dictionary<string, object> : null;

        public void OnGUI(Dictionary<string, object> settings, Action<Action<Dictionary<string, object>>> change)
        {
            string connectedType = Issues(settings)?.GetValueOrDefault("type") as string;
            ConnectView connected = connectedType == null ? null : View(connectedType);
            // 이어진 상태: 어디로 가는지와 할 수 있는 일만. 바꾸는 중일 때만 아래의 단계를 보인다
            if (connected != null && !m_Changing)
            {
                string url = connected.Url;
                EditorGUILayout.HelpBox(L("Connected. ", "연결되어 있습니다. ") + (connected.Connected ?? connectedType) + "\n"
                                        + L("Bugs are sent when qaplay run registers them, after bugs pull and verify, and with Send now. Their status comes back from there. Bug reports also stay on this PC.",
                                            "qaplay run이 버그를 등록할 때, bugs pull과 verify 뒤에, 그리고 \"지금 보내기\"로 올라갑니다. 상태는 거기서 돌아옵니다. 버그 리포트는 이 PC에도 남습니다."),
                    MessageType.Info);
                if (url != null) EditorGUILayout.SelectableLabel(url, EditorStyles.miniLabel, GUILayout.Height(16));
                QaplayModules.WarnIfOutside(m_Kinds.Find(kind => kind.type == connectedType).module);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(L("Send now", "지금 보내기"), GUILayout.Height(24)))
                    {
                        QaplayRunner.Result result = Call(L("Sending the bugs...", "버그를 보내는 중..."), "bugs", "sync");
                        m_Done = result.code == 0 ? (result.output.Length == 0 ? L("Nothing new to send.", "보낼 것이 없습니다.") : result.output) : null;
                        m_Problem = result.code == 0 ? null : result.output + "\n" + result.error;
                    }
                    if (url != null && GUILayout.Button(L("Open it", "열기"), GUILayout.Height(24))) Application.OpenURL(url);
                    if (GUILayout.Button(L("Change...", "다른 곳으로 바꾸기..."), GUILayout.Height(24)))
                    {
                        m_Changing = true;
                        m_Problem = m_Done = null;
                    }
                    if (GUILayout.Button(L("Disconnect...", "연결 끊기..."), GUILayout.Height(24))
                        && EditorUtility.DisplayDialog("qaplay", L("Stop sending bugs there? The bugs stay on this PC, and the issues already made stay in the tracker.",
                            "더는 거기로 버그를 보내지 않을까요? 버그는 이 PC에 남고, 이미 만든 이슈는 그쪽에 남습니다."), L("Disconnect", "끊기"), L("Cancel", "취소")))
                    {
                        change(json => json.Remove("issues"));
                        m_Kind = 0;
                        m_Problem = m_Done = null;
                        m_Views.Clear();
                        GUIUtility.ExitGUI();
                    }
                }
                Messages(m_Problem, m_Done);
                return;
            }
            if (connected != null)
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.HelpBox(L("Changing where bugs go. The current one stays until you press Connect at the end.",
                        "버그를 올릴 곳을 바꾸는 중입니다. 끝에서 \"연결\"을 누르기 전까지는 지금 것이 그대로입니다."), MessageType.None);
                    if (GUILayout.Button(L("Cancel", "취소"), GUILayout.Width(80), GUILayout.Height(38)))
                    {
                        m_Changing = false;
                        m_Problem = m_Done = null;
                        GUIUtility.ExitGUI();
                    }
                }
            else
                EditorGUILayout.HelpBox(L("Not connected: bug reports are kept on this PC only (the folder above). Choose an issue tracker to send them there too.",
                    "잇지 않았습니다: 버그 리포트는 이 PC(위의 폴더)에만 남습니다. 이슈 관리 도구를 고르면 거기에도 올라갑니다."), MessageType.None);

            DrawBrokenModules();
            if (m_Kinds.Count == 0)
            {
                Hint(L("Issue trackers (Jira) come as modules of the runner, and the runner on this PC has none. The runner comes with its modules folder.",
                    "이슈 관리 도구(Jira)는 러너의 모듈로 들어가는데, 이 PC의 러너에는 없습니다. 러너를 받을 때 modules 폴더가 함께 옵니다."));
                return;
            }
            var labels = new List<string> { L("Not used", "사용하지 않음") };
            foreach ((string type, string name, string module) kind in m_Kinds) labels.Add(kind.name);
            int picked = GUILayout.Toolbar(m_Kind, labels.ToArray(), GUILayout.Height(24));
            if (picked != m_Kind)
            {
                m_Kind = picked;
                m_Problem = m_Done = null;
                GUI.FocusControl(null);
            }
            if (m_Kind == 0) return;
            ConnectView view = View(m_Kinds[m_Kind - 1].type);
            QaplayModules.WarnIfOutside(m_Kinds[m_Kind - 1].module);
            view.Draw(SettingsFile);
            Messages(view.Problem, view.Done);
            // 모듈이 연결을 적었으면(설정 파일이 바뀌어 다시 읽힌다) 바꾸는 중이 끝난다
            if (view.Finished && view.Done != null)
            {
                m_Changing = false;
                m_Done = view.Done;
                view.Done = null;
            }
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
