using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using static Qaplay.Editor.QaplayUi;

namespace Qaplay.Editor
{
    // 설정 화면 "1. 게임과 실행": QA 빌드, 실행 대상, 규칙 폴더, 실행 값. 연결 방향과 UI 시스템은 GamePage.Agent, 자동 탐색은 GamePage.Explore에 있다
    sealed partial class GamePage : SettingsPage
    {
        static readonly (string label, NamedBuildTarget target)[] Platforms =
        {
            ("PC (Windows, Mac, Linux)", NamedBuildTarget.Standalone), ("Android", NamedBuildTarget.Android), ("iOS", NamedBuildTarget.iOS),
        };

        List<string> m_Devices;
        string m_DevicesError;

        public GamePage() : base(QaplayPage.Game)
        {
        }

        protected override string Intro => L("Where the game runs and how qaplay drives it: the QA build, the target (editor, PC build, Android, iOS), the rules folders and the timing.",
            "게임을 어디서 돌리고 qaplay가 어떻게 다룰지 정합니다: QA 빌드, 실행 대상(에디터, PC 빌드, Android, iOS), 규칙 폴더, 실행 값.");

        protected override void Draw(bool runner)
        {
            DrawQaBuild();
            DrawTarget();
            DrawConnection();
            DrawRules();
            DrawUiSystems();
            DrawRun();
            DrawExplore();
        }

        // ---- QA 빌드 ----

        static void DrawQaBuild()
        {
            Title(L("QA build", "QA 빌드"));
            Hint(L("A QA build carries the qaplay agent, so the runner can drive the game. Turn it on for the platforms you test. "
                   + "Turn it off before you make a release build: a build made while it is on is a QA build. In the editor the agent is always there.",
                "QA 빌드에는 qaplay 에이전트가 들어가 러너가 게임을 다룰 수 있습니다. 테스트하는 플랫폼에서 켜세요. "
                + "출시 빌드를 만들기 전에는 끕니다: 켠 채로 만든 빌드는 QA 빌드입니다. 에디터에서는 늘 에이전트가 있습니다."));
            foreach ((string label, NamedBuildTarget target) in Platforms)
            {
                bool on = QaBuildSymbol.On(target);
                bool now = EditorGUILayout.ToggleLeft(label + (on ? L("   QA build (the agent is in)", "   QA 빌드(에이전트가 들어감)") : ""), on);
                if (now != on) QaBuildSymbol.Set(target, now);
            }
        }

        // ---- 실행 대상 ----

        void DrawTarget()
        {
            Title(L("Where the game runs", "게임을 어디서 돌릴지"));
            Dictionary<string, object> target = Part(m_Settings, "target");
            TargetKind kind = TargetKind.Of(Text(target, "kind"));
            int index = Array.IndexOf(TargetKind.All, kind);
            int picked = GUILayout.Toolbar(index, Array.ConvertAll(TargetKind.All, k => k.Label), GUILayout.Height(24));
            if (picked != index)
            {
                TargetKind now = TargetKind.All[picked];
                Change(json => Section(json, "target")["kind"] = now.Name);
                // 기기 목록은 플랫폼마다 다르다: 바꾸면 다시 찾는다
                m_Devices = null;
                m_DevicesError = null;
                if (now.IsDevice) RefreshDevices(now);
                return;
            }

            Hint(kind.Hint);
            if (kind == TargetKind.Pc) DrawBuild(target);
            if (kind.IsDevice)
            {
                DrawPackage(target, kind);
                DrawDevice(target, kind);
            }
        }

        void DrawBuild(Dictionary<string, object> target)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                string app = EditorGUILayout.DelayedTextField(L("Build to start (.exe)", "띄울 빌드(.exe)"), Text(target, "app"));
                if (app != Text(target, "app")) Change(json => Section(json, "target")["app"] = app.Trim());
                if (GUILayout.Button(L("Pick...", "고르기..."), GUILayout.Width(70)))
                {
                    string file = EditorUtility.OpenFilePanel(L("Build to start", "띄울 빌드"), ProjectFolder, Application.platform == RuntimePlatform.WindowsEditor ? "exe" : "");
                    if (file.Length > 0) Change(json => Section(json, "target")["app"] = Relative(file));
                    GUI.FocusControl(null);
                }
                string last = EditorUserBuildSettings.GetBuildLocation(BuildTarget.StandaloneWindows64);
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(last)))
                    if (GUILayout.Button(L("Last build", "마지막 빌드"), GUILayout.Width(90)))
                    {
                        Change(json => Section(json, "target")["app"] = Relative(last));
                        GUI.FocusControl(null);
                    }
            }
            string args = EditorGUILayout.DelayedTextField(L("Extra arguments", "덧붙일 실행 인자"), Text(target, "appArgs"));
            if (args != Text(target, "appArgs")) Change(json => Section(json, "target")["appArgs"] = args.Trim());
        }

        void DrawPackage(Dictionary<string, object> target, TargetKind kind)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                string package = EditorGUILayout.DelayedTextField(kind.App, Text(target, "package"));
                if (package != Text(target, "package")) Change(json => Section(json, "target")["package"] = package.Trim());
                string own = PlayerSettings.GetApplicationIdentifier(kind.Build);
                if (GUILayout.Button(L("This project's", "이 프로젝트의 것"), GUILayout.Width(120)))
                {
                    Change(json => Section(json, "target")["package"] = own);
                    GUI.FocusControl(null);
                }
            }
        }

        void DrawDevice(Dictionary<string, object> target, TargetKind kind)
        {
            string device = Text(target, "device");
            var options = new List<string> { L("The one connected (pick it each time)", "연결된 기기 하나(실행할 때마다 찾음)") };
            if (m_Devices != null) options.AddRange(m_Devices);
            if (device.Length > 0 && !options.Contains(device)) options.Add(device);
            using (new EditorGUILayout.HorizontalScope())
            {
                int index = device.Length == 0 ? 0 : options.IndexOf(device);
                int picked = EditorGUILayout.Popup(L("Device", "기기"), index, options.ToArray());
                if (picked != index) Change(json => Section(json, "target")["device"] = picked == 0 ? "" : options[picked]);
                if (GUILayout.Button(L("Refresh", "새로고침"), GUILayout.Width(90))) RefreshDevices(kind);
            }
            Hint(L("Leave it on \"the one connected\" when each PC has its own device: the settings file is shared by the team.",
                "PC마다 기기가 다르면 \"연결된 기기 하나\"로 두세요: 설정 파일은 팀이 함께 씁니다."));
            if (m_DevicesError != null) EditorGUILayout.HelpBox(m_DevicesError, MessageType.Warning);
        }

        void RefreshDevices(TargetKind kind)
        {
            m_DevicesError = null;
            QaplayRunner.Result result = Call(L("Looking for devices...", "기기를 찾는 중..."), "devices", "--platform", kind.Name, "--json");
            List<RunnerAnswers.Device> devices = RunnerAnswers.Devices(result);
            m_Devices = new List<string>();
            if (devices == null)
            {
                m_DevicesError = L("The devices could not be listed: ", "기기 목록을 읽지 못했습니다: ") + result.error;
                return;
            }
            foreach (RunnerAnswers.Device device in devices)
            {
                m_Devices.Add(device.serial);
                if (!device.Ready) m_DevicesError = device.serial + ": " + device.state + kind.NotReady;
            }
            if (m_Devices.Count == 0) m_DevicesError = kind.NoDevice;
        }

        // ---- 규칙 폴더 ----

        void DrawRules()
        {
            Title(L("Rules folders", "규칙 폴더"));
            Hint(L("qaplay run with no rule given runs these folders. The sheet looks here for the rule of each test case.",
                "qaplay run에 규칙을 주지 않으면 이 폴더들을 돌립니다. 시트는 TC마다의 규칙을 여기서 찾습니다."));
            List<string> rules = SettingsFileIO.Rules(m_Settings);
            for (int n = 0; n < rules.Count; n++)
            {
                int at = n;
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool missing = !Directory.Exists(Path.Combine(ProjectFolder, rules[n]));
                    EditorGUILayout.LabelField(rules[n] + (missing ? L("   (not there)", "   (없음)") : ""));
                    if (GUILayout.Button(L("Remove", "빼기"), GUILayout.Width(70)))
                        Change(json =>
                        {
                            var kept = new List<object>(rules.ConvertAll(folder => (object)folder));
                            kept.RemoveAt(at);
                            json["rules"] = kept;
                        });
                }
            }
            if (rules.Count == 0) Hint(L("(none yet)", "(아직 없음)"));
            if (GUILayout.Button(L("Add a folder...", "폴더 더하기..."), GUILayout.Width(140)))
            {
                string picked = EditorUtility.OpenFolderPanel(L("Folder with rule files", "규칙 파일의 폴더"), Application.dataPath, "");
                if (picked.Length > 0 && !rules.Contains(Relative(picked)))
                    Change(json => json["rules"] = new List<object>(rules.ConvertAll(folder => (object)folder)) { Relative(picked) });
            }
        }

        // ---- 실행 ----

        void DrawRun()
        {
            Title(L("Running", "실행"));
            Dictionary<string, object> run = Part(m_Settings, "run");
            void Field(string key, string english, string korean, string help)
            {
                SettingsSchema.Whole range = SettingsSchema.Run[key];
                int now = Number(run, key, range.Default);
                int value = range.Clamp(EditorGUILayout.DelayedIntField(new GUIContent(L(english, korean), help), now));
                if (value != now) Change(json => Section(json, "run")[key] = value);
            }
            Field("retries", "Reruns of a failed rule", "실패한 규칙 다시 돌리기(회)",
                L("Passing on a rerun is reported as flaky. Crashes, freezes and exceptions are never rerun.", "다시 돌려 통과하면 불안정으로 적습니다. 크래시, 프리징, 예외는 다시 돌리지 않습니다."));
            Field("freezeSeconds", "Frozen after (seconds)", "프리징으로 보는 시간(초)",
                L("A game whose frames stop for this long is frozen: the rule fails and the game is started again.", "프레임이 이만큼 멈추면 프리징입니다. 그 규칙은 실패하고 게임을 다시 띄웁니다."));
            Field("launchSeconds", "Wait for the game to start (seconds)", "게임이 뜨기를 기다리는 시간(초)",
                L("Raise it when the game takes long to start for the first time.", "처음 뜨는 데 오래 걸리는 게임이면 늘립니다."));
            Field("port", "Port", "포트",
                L("The port the agent in the game listens on. Change it only when another program uses 27275.", "게임 안의 에이전트가 기다리는 포트입니다. 다른 프로그램이 27275를 쓸 때만 바꿉니다."));
        }
    }
}
