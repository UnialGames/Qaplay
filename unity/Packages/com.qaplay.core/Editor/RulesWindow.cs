using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Qaplay.Agent;
using UnityEditor;
using UnityEngine;
using static Qaplay.Editor.QaplayUi;

namespace Qaplay.Editor
{
    /// <summary>
    /// 규칙 파일을 손으로 다루는 창: 조작을 기록해 저장하고, 규칙 파일을 사전 검증하고 빨리 돌려 본다.
    /// 모두 Play 중인 게임 화면을 대상으로 한다. 게임이 멈춰 있으면 버튼이 게임을 먼저 시작한다.
    /// 여기서 돌려 보는 것은 게임 안에서 바로 돌리는 것이라 리포트, 시트, Jira에 남지 않는다. 기록이 남는 실행은 실행 창(qaplay > Run)이다.
    /// </summary>
    sealed class RulesWindow : EditorWindow
    {
        // 게임을 시작(또는 다시 시작)한 뒤에 이어서 할 일. Play로 들어가면 스크립트가 다시 읽혀 창의 값이 지워지므로
        // 에디터 세션에 적어 둔다: "record", "check", "run" 또는 빈 글자
        const string PendingKey = "qaplay.rules.pending";

        [SerializeField] string m_Path = "";
        string m_Report = "";
        MessageType m_ReportType = MessageType.None;
        Vector2 m_Scroll, m_Page;
        // 이 창에서 기록을 시작한 적이 있는지. 스크립트를 다시 읽으면(Play 시작 등) 기록이 지워지므로 이 값도 함께 지운다.
        // 에디터는 스크립트를 다시 읽을 때 private 값도 되살리므로, 되살리지 말라고 표시해 둔다
        [NonSerialized] bool m_Recorded;

        static string Pending
        {
            get => SessionState.GetString(PendingKey, "");
            set => SessionState.SetString(PendingKey, value);
        }

        [MenuItem("qaplay/Rules", false, 2)]
        static void Open() => GetWindow<RulesWindow>("qaplay Rules");

        void OnEnable()
        {
            UiRecording.Changed += Repaint;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        void OnDisable()
        {
            UiRecording.Changed -= Repaint;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        }

        void OnPlayModeChanged(PlayModeStateChange change)
        {
            switch (change)
            {
                case PlayModeStateChange.ExitingPlayMode:
                    if (UiRecording.IsRecording && Pending.Length == 0)
                        Report(L("Recording stopped because the game stopped. Use \"Save recording to a file...\" to keep it.",
                            "게임이 멈춰 기록도 멈췄습니다. 남기려면 \"기록을 파일로 저장...\"을 누르세요."), MessageType.None);
                    UiRecording.Stop();
                    break;
                case PlayModeStateChange.EnteredEditMode:
                    // "처음부터 빨리 돌려 보기": 게임을 끈 다음 다시 켠다
                    if (Pending.Length > 0) EditorApplication.update += EnterPlayWhenReady;
                    break;
                case PlayModeStateChange.EnteredPlayMode:
                    string pending = Pending;
                    Pending = "";
                    if (pending.Length > 0) Do(pending, true);
                    break;
            }
            Repaint();
        }

        // 게임을 끈 직후에는 에디터가 아직 정리 중이라 바로 켜라는 요청이 먹히지 않는다. 준비될 때까지 기다렸다가 켠다
        static void EnterPlayWhenReady()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            EditorApplication.update -= EnterPlayWhenReady;
            EditorApplication.EnterPlaymode();
        }

        // ---- 화면 ----

        void OnGUI()
        {
            bool playing = Application.isPlaying;
            bool changing = EditorApplication.isPlayingOrWillChangePlaymode != playing;
            // 실행 창의 러너가 도는 동안에는 게임을 같이 건드리지 않는다
            bool runnerBusy = RunProcess.Current != null && RunProcess.Current.Running;
            m_Page = EditorGUILayout.BeginScrollView(m_Page);

            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                GUILayout.Label(playing ? L("Game is running", "게임이 켜져 있음") : L("Game is stopped", "게임이 꺼져 있음"), EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(changing || runnerBusy))
                {
                    if (GUILayout.Button(playing ? L("Stop game", "게임 끄기") : L("Start game", "게임 켜기"), GUILayout.Width(100)))
                    {
                        if (playing) EditorApplication.ExitPlaymode();
                        else EditorApplication.EnterPlaymode();
                    }
                }
            }
            if (runnerBusy)
                EditorGUILayout.HelpBox(L("The Run window is running rules. The buttons here wait until it finishes.", "실행 창에서 규칙이 도는 중입니다. 여기 버튼은 그게 끝난 뒤에 누를 수 있습니다."), MessageType.Info);
            else if (!playing) Hint(L("You can press the buttons below while the game is stopped. They start the game first when needed.",
                "게임이 꺼져 있어도 아래 버튼을 누를 수 있습니다. 필요하면 게임부터 켭니다."));

            EditorGUILayout.Space();
            GUILayout.Label(L("1. Record your taps", "1. 누르는 것을 기록하기"), EditorStyles.boldLabel);
            Hint(L("Press \"Start recording\", then click buttons in the Game view. Each element you click is added below as one line. "
                   + "When you are done, press \"Stop recording\" and save the lines to a file.",
                "\"기록 시작\"을 누르고 Game 뷰의 버튼을 누르세요. 누른 요소가 아래에 한 줄씩 더해집니다. 다 했으면 \"기록 멈추기\"를 누르고 파일로 저장합니다."));
            using (new EditorGUI.DisabledScope(changing || runnerBusy))
            {
                if (GUILayout.Button(UiRecording.IsRecording ? L("Stop recording", "기록 멈추기") : L("Start recording", "기록 시작"), GUILayout.Height(26)))
                    ToggleRecording();
            }

            // 이 창에서 시작한 기록만 보여 준다. 기록기는 테스트 같은 다른 곳에서도 쓰이므로,
            // 거기서 남은 줄을 이 창의 기록처럼 보여 주거나 저장하게 두지 않는다
            bool hasLines = m_Recorded && UiRecording.Lines.Count > 0;
            string shown = hasLines
                ? UiRecording.ToYaml()
                : UiRecording.IsRecording && m_Recorded
                    ? L("Recording. Click buttons in the Game view.", "기록하는 중입니다. Game 뷰의 버튼을 누르세요.")
                    : L("Nothing recorded yet.", "아직 기록한 것이 없습니다.");
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll, GUILayout.MinHeight(110));
            EditorGUILayout.SelectableLabel(shown, EditorStyles.textArea, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
            if (hasLines && UiRecording.Lines.Exists(line => line.StartsWith("#", StringComparison.Ordinal)))
                Hint(L("Lines starting with # are clicks that were not recorded: nothing at that spot takes a click. They are ignored when the rule runs.",
                    "#으로 시작하는 줄은 기록되지 않은 클릭입니다: 그 자리에 누를 수 있는 것이 없었습니다. 규칙을 돌릴 때는 건너뜁니다."));
            using (new EditorGUI.DisabledScope(!hasLines))
            {
                if (GUILayout.Button(L("Save recording to a file...", "기록을 파일로 저장...")))
                {
                    string path = EditorUtility.SaveFilePanel(L("Save rule file", "규칙 파일 저장"), Application.dataPath, "recorded", "yaml");
                    if (path.Length > 0) SaveRecording(path);
                }
            }

            EditorGUILayout.Space();
            GUILayout.Label(L("2. Check and try a rule file", "2. 규칙 파일을 검사하고 빨리 돌려 보기"), EditorStyles.boldLabel);
            Hint(L("Choose a rule file (.yaml). Saving a recording in step 1 fills this in for you.", "규칙 파일(.yaml)을 고르세요. 1에서 기록을 저장하면 여기에 채워집니다."));
            using (new EditorGUILayout.HorizontalScope())
            {
                m_Path = EditorGUILayout.TextField(m_Path);
                if (GUILayout.Button(L("Browse...", "찾아보기..."), GUILayout.Width(90)))
                {
                    string path = EditorUtility.OpenFilePanel(L("Open rule file", "규칙 파일 열기"), Application.dataPath, "yaml");
                    if (path.Length > 0) m_Path = path;
                }
            }
            using (new EditorGUI.DisabledScope(changing || m_Path.Length == 0 || runnerBusy))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(L("Check", "검사"), GUILayout.Height(26))) Request("check");
                if (GUILayout.Button(L("Quick try (not kept)", "빨리 돌려 보기 (기록이 남지 않음)"), GUILayout.Height(26))) Request("run");
                if (GUILayout.Button(L("Quick try from start", "처음부터 빨리 돌려 보기"), GUILayout.Height(26))) RunFromStart();
            }
            Hint(L("Check: taps nothing. Only looks whether the elements in the rule are on the current screen.\n"
                   + "Quick try: taps and checks on the current screen, then shows the result here. Nothing goes to the reports, the sheet or Jira, and no bug is reported.\n"
                   + "Quick try from start: restarts the game, then tries. A recorded rule passes only from the screen where the recording started.\n"
                   + "To run rules with their results kept, use the Run window (qaplay > Run).",
                "검사: 아무것도 누르지 않습니다. 규칙의 요소가 지금 화면에 있는지만 봅니다.\n"
                + "빨리 돌려 보기: 지금 화면에서 누르고 확인한 뒤 결과를 여기에 보입니다. 리포트, 시트, Jira에 남지 않고 버그로도 올리지 않습니다.\n"
                + "처음부터 빨리 돌려 보기: 게임을 다시 켠 뒤에 돌립니다. 기록한 규칙은 기록을 시작한 화면에서만 통과합니다.\n"
                + "결과를 남기며 돌리려면 실행 창(qaplay > Run)을 쓰세요."));
            if (GUILayout.Button(L("Open the Run window", "실행 창 열기"), EditorStyles.miniButton)) RunWindow.Open();

            if (m_Report.Length > 0)
            {
                EditorGUILayout.Space();
                EditorGUILayout.HelpBox(m_Report, m_ReportType);
            }
            EditorGUILayout.EndScrollView();
        }

        // ---- 버튼이 하는 일 ----

        void ToggleRecording()
        {
            if (UiRecording.IsRecording)
            {
                UiRecording.Stop();
                Report(L("Recording stopped. Use \"Save recording to a file...\" to keep it.", "기록을 멈췄습니다. 남기려면 \"기록을 파일로 저장...\"을 누르세요."), MessageType.None);
            }
            else Request("record");
        }

        // 게임이 멈춰 있으면 먼저 게임을 시작하고, 시작된 뒤에 이어서 한다
        void Request(string action)
        {
            if (Application.isPlaying)
            {
                Do(action, false);
                return;
            }
            Pending = action;
            Report(L("Starting the game...", "게임을 켜는 중..."), MessageType.None);
            EditorApplication.EnterPlaymode();
        }

        // 게임을 처음 상태로 되돌린 뒤 실행한다
        void RunFromStart()
        {
            if (!Application.isPlaying)
            {
                Request("run");
                return;
            }
            Pending = "run";
            Report(L("Restarting the game...", "게임을 다시 켜는 중..."), MessageType.None);
            EditorApplication.ExitPlaymode();
        }

        // justStarted: 게임이 방금 시작됐다. 첫 화면이 만들어질 때까지 몇 프레임 기다린 뒤에 한다
        void Do(string action, bool justStarted)
        {
            switch (action)
            {
                case "record":
                    UiRecording.Start();
                    m_Recorded = true;
                    Report(L("Recording. Click buttons in the Game view.", "기록하는 중입니다. Game 뷰의 버튼을 누르세요."), MessageType.None);
                    break;
                case "check":
                    ReadThen(rule => Check(rule, justStarted));
                    break;
                case "run":
                    ReadThen(rule => Run(rule, justStarted));
                    break;
            }
        }

        void SaveRecording(string path)
        {
            File.WriteAllText(path, UiRecording.ToYaml());
            AssetDatabase.Refresh();
            m_Path = path;
            Report(L("Saved: ", "저장했습니다: ") + path + L("\nYou can check and try it in step 2 below.", "\n아래 2에서 검사하고 돌려 볼 수 있습니다."), MessageType.Info);
        }

        // 파일을 읽어 넘긴다. 읽지 못하거나 문법이 틀리면 그 이유를 보여 준다
        void ReadThen(Action<Rule> action)
        {
            Rule rule;
            try
            {
                rule = RuleReader.Read(File.ReadAllText(m_Path));
            }
            catch (Exception e) when (e is IOException || e is FormatException || e is UnauthorizedAccessException)
            {
                Report(L("Could not read the rule file: ", "규칙 파일을 읽지 못했습니다: ") + e.Message, MessageType.Error);
                return;
            }
            action(rule);
        }

        void Check(Rule rule, bool justStarted)
        {
            Report(L("Checking...", "검사하는 중..."), MessageType.None);
            Launch(justStarted, RuleChecker.Check(rule, AgentSession.Local().Call, (List<RuleIssue> issues) =>
            {
                if (issues.Count == 0) Report(L("Check passed: every element in the rule is on the current screen.", "검사 통과: 규칙의 요소가 모두 지금 화면에 있습니다."), MessageType.Info);
                else Report(L("Check found ", "검사에서 ") + issues.Count + L(" issue(s) on the current screen\n", "개의 문제를 찾았습니다(지금 화면)\n") + string.Join("\n", issues), MessageType.Warning);
            }));
        }

        void Run(Rule rule, bool justStarted)
        {
            Report(L("Trying...", "돌려 보는 중..."), MessageType.None);
            Launch(justStarted, RuleRunner.Run(rule, AgentSession.Local().Call, (RuleResult result) =>
            {
                if (result.passed) Report(L("Passed: all ", "통과: 명령 ") + rule.steps.Count + L(" command(s) succeeded. (Not kept: use the Run window to keep results.)",
                    "개가 모두 성공했습니다. (기록이 남지 않습니다. 남기려면 실행 창을 쓰세요.)"), MessageType.Info);
                else Report(L("Failed: ", "실패: ") + result, MessageType.Error);
            }));
        }

        static void Launch(bool justStarted, IEnumerator work) => AgentHost.Run(justStarted ? AfterFirstFrames(work) : work);

        static IEnumerator AfterFirstFrames(IEnumerator work)
        {
            for (int frame = 0; frame < 3; frame++) yield return null;
            while (work.MoveNext()) yield return work.Current;
        }

        void Report(string text, MessageType type)
        {
            m_Report = text;
            m_ReportType = type;
            if (type == MessageType.Error) Debug.LogError("[qaplay] " + text);
            else if (type != MessageType.None) Debug.Log("[qaplay] " + text);
            Repaint();
        }
    }
}
