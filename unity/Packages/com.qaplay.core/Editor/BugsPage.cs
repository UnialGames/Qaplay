using System;
using System.Collections.Generic;
using Qaplay.Agent;
using UnityEditor;
using UnityEngine;
using static Qaplay.Editor.QaplayUi;

namespace Qaplay.Editor
{
    // 설정 화면 "4. 버그": 버그 리포트 폴더, 테스터가 제보하는 방법(설정의 bugReport. 게임 안의 에이전트가 읽는다: 에디터의 Play는 바로, QA 빌드는 빌드할 때 넣는다),
    // 버그를 올릴 곳(설정의 issues. 종류는 러너의 모듈이 알린다)
    sealed class BugsPage : SettingsPage
    {
        readonly ConnectSection m_Issues;

        public BugsPage() : base(QaplayPage.Bugs)
        {
            m_Issues = new ConnectSection("issues", "issues", new ConnectSection.Words
            {
                notConnected = () => L("Not connected: bug reports are kept on this PC only (the folder above). Choose an issue tracker to send them there too.",
                    "잇지 않았습니다: 버그 리포트는 이 PC(위의 폴더)에만 남습니다. 이슈 관리 도구를 고르면 거기에도 올라갑니다."),
                changing = () => L("Changing where bugs go. The current one stays until you press Connect at the end.",
                    "버그를 올릴 곳을 바꾸는 중입니다. 끝에서 \"연결\"을 누르기 전까지는 지금 것이 그대로입니다."),
                connectedNote = () => L("Bugs are sent when qaplay run registers them, after bugs pull and verify, and with Send now. Their status comes back from there. Bug reports also stay on this PC.",
                    "qaplay run이 버그를 등록할 때, bugs pull과 verify 뒤에, 그리고 \"지금 보내기\"로 올라갑니다. 상태는 거기서 돌아옵니다. 버그 리포트는 이 PC에도 남습니다."),
                disconnect = () => L("Stop sending bugs there? The bugs stay on this PC, and the issues already made stay in the tracker.",
                    "더는 거기로 버그를 보내지 않을까요? 버그는 이 PC에 남고, 이미 만든 이슈는 그쪽에 남습니다."),
                noKinds = () => L("Issue trackers (Jira, Notion) come as modules of the runner, and the runner on this PC has none. The runner comes with its modules folder.",
                    "이슈 관리 도구(Jira, Notion)는 러너의 모듈로 들어가는데, 이 PC의 러너에는 없습니다. 러너를 받을 때 modules 폴더가 함께 옵니다."),
                buttons = SendNow,
            });
        }

        static void SendNow(ConnectSection section)
        {
            if (!GUILayout.Button(L("Send now", "지금 보내기"), GUILayout.Height(24))) return;
            QaplayRunner.Result result = Call(L("Sending the bugs...", "버그를 보내는 중..."), "bugs", "sync");
            section.Done = result.code == 0 ? (result.output.Length == 0 ? L("Nothing new to send.", "보낼 것이 없습니다.") : result.output) : null;
            section.Problem = result.code == 0 ? null : result.output + "\n" + result.error;
        }

        protected override string Intro => L("How testers report a bug from the game, where bug reports are kept, and the issue tracker they are sent to.",
            "테스터가 게임에서 버그를 제보하는 방법, 버그 리포트를 둘 곳, 그리고 버그를 올릴 이슈 관리 도구.");

        protected override void Activate(bool runner)
        {
            if (runner) m_Issues.OnEnable(m_Settings);
        }

        protected override void Draw(bool runner)
        {
            DrawFolder("bugs", "Bug reports folder", "버그 리포트 폴더", "qaplay-bugs");
            DrawBugReport();
            Title(L("Where bugs go", "버그를 올릴 곳"));
            if (runner) m_Issues.OnGUI(m_Settings);
        }

        static readonly string[] ReportKeys = { "none", "F12", "F11", "F10", "F9", "F8", "Backquote", "Insert", "Pause", "ScrollLock" };
        static readonly int[] ReportFingers = { 0, 2, 3, 4, 5 };

        void DrawBugReport()
        {
            Title(L("How testers report a bug", "테스터가 버그를 제보하는 방법"));
            Hint(L("In a QA build (and in Play), a tester saves a bug report with a key or by holding fingers on the screen. The report keeps the screen, the last taps and the log; "
                   + "take them with qaplay bugs pull. Pick a way that the game itself does not use. A QA build gets this when it is built: build again after a change.",
                "QA 빌드(와 Play)에서 테스터가 키나 손가락으로 화면을 누르고 있으면 버그 리포트가 저장됩니다. 그 순간의 화면, 최근 조작, 로그가 들어가고 qaplay bugs pull로 가져옵니다. "
                + "게임이 쓰지 않는 방법을 고르세요. QA 빌드에는 빌드할 때 들어가므로 바꾼 뒤 다시 빌드합니다."));
            BugTrigger trigger;
            try
            {
                trigger = BugTrigger.Parse(m_Settings);
            }
            catch (FormatException e)
            {
                EditorGUILayout.HelpBox(e.Message, MessageType.Error);
                trigger = new BugTrigger();
            }

            string key = trigger.key == null ? "none" : trigger.key.ToString();
            var keys = new List<string>(ReportKeys);
            if (!keys.Contains(key)) keys.Add(key);
            int index = keys.IndexOf(key);
            string[] labels = keys.ConvertAll(name => name == "none" ? L("No key", "키로는 하지 않음") : name).ToArray();
            int picked = EditorGUILayout.Popup(L("Key", "키"), index, labels);
            if (picked != index) Change(json => Section(json, "bugReport")["key"] = keys[picked]);

            int fingers = Mathf.Max(0, Array.IndexOf(ReportFingers, trigger.fingers));
            int fingersNow = EditorGUILayout.Popup(L("Fingers held on the screen", "화면을 누르는 손가락"), fingers,
                Array.ConvertAll(ReportFingers, count => count == 0 ? L("Not by touch", "손가락으로는 하지 않음") : count + L(" fingers", "개")));
            if (fingersNow != fingers) Change(json => Section(json, "bugReport")["fingers"] = ReportFingers[fingersNow]);
            using (new EditorGUI.DisabledScope(trigger.fingers == 0))
            {
                float seconds = EditorGUILayout.DelayedFloatField(L("For how long (seconds)", "누르고 있는 시간(초)"), trigger.seconds);
                seconds = Mathf.Clamp(Mathf.Round(seconds * 10f) / 10f, 0.2f, 10f);
                if (Mathf.Abs(seconds - trigger.seconds) > 0.001f) Change(json => Section(json, "bugReport")["seconds"] = (double)seconds);
            }
            if (trigger.key == null && trigger.fingers == 0)
                EditorGUILayout.HelpBox(L("Testers cannot report bugs from the game: choose a key or fingers.", "테스터가 게임에서 제보할 수 없습니다: 키나 손가락을 고르세요."), MessageType.Warning);
        }
    }
}
