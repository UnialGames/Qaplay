using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using static Qaplay.Editor.QaplayUi;

namespace Qaplay.Editor
{
    /// <summary>
    /// 실행 창(qaplay > Run): 러너로 규칙 폴더를 돌리고 진행과 결과를 보여 준다. 터미널의 qaplay run과 같은 실행이라
    /// 결과가 리포트와, 이어 둔 시트와 Jira에 남는다. 게임이 이 에디터면 Play부터 켠다.
    /// </summary>
    sealed class RunWindow : EditorWindow
    {
        // 게임을 켠 뒤에(스크립트를 다시 읽은 뒤에) 이어서 할 일: "run"(실행), "sample"(샘플을 가져온 뒤 실행), 빈 글자
        const string PendingKey = "qaplay.run.pending";
        // 샘플을 돌릴 때 쓰는 빈 설정 파일: 프로젝트의 설정(시트, Jira, 대상)을 쓰지 않고 이 에디터에서 돌린다
        const string SampleSettings = "Library/qaplay-sample-settings.json";

        // 비어 있으면 설정의 규칙 폴더를 돌린다. 아니면 그 폴더(샘플)
        [SerializeField] string m_Rules = "";
        Vector2 m_Scroll;
        double m_StartAt;
        RunProcess m_Run;

        static string Pending
        {
            get => SessionState.GetString(PendingKey, "");
            set => SessionState.SetString(PendingKey, value);
        }

        [MenuItem("qaplay/Run", false, 1)]
        public static RunWindow Open() => GetWindow<RunWindow>("qaplay Run");

        void OnEnable()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            Attach(RunProcess.Current);
        }

        void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            if (m_Run != null) m_Run.Changed -= Repaint;
        }

        void Attach(RunProcess run)
        {
            if (m_Run != null) m_Run.Changed -= Repaint;
            m_Run = run;
            if (m_Run != null) m_Run.Changed += Repaint;
        }

        void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode && Pending == "run")
            {
                Pending = "";
                // 게임의 에이전트가 준비되도록 첫 프레임들을 넘긴 뒤에 시작한다
                m_StartAt = EditorApplication.timeSinceStartup + 1.0;
                EditorApplication.update += StartWhenReady;
            }
            Repaint();
        }

        void StartWhenReady()
        {
            if (EditorApplication.timeSinceStartup < m_StartAt) return;
            EditorApplication.update -= StartWhenReady;
            if (Application.isPlaying) StartRun();
        }

        // ---- 게임의 대상 ----

        string Kind
        {
            get
            {
                if (m_Rules.Length > 0) return "editor"; // 샘플은 이 에디터에서
                Dictionary<string, object> settings = ReadSettings(out _);
                string kind = settings != null && settings.TryGetValue("target", out object t) && t is Dictionary<string, object> target
                                                && target.TryGetValue("kind", out object k) ? k as string : null;
                return string.IsNullOrEmpty(kind) ? "editor" : kind;
            }
        }

        List<string> RuleFolders()
        {
            var folders = new List<string>();
            if (m_Rules.Length > 0)
            {
                folders.Add(m_Rules);
                return folders;
            }
            Dictionary<string, object> settings = ReadSettings(out _);
            if (settings != null && settings.TryGetValue("rules", out object value) && value is List<object> list)
                foreach (object folder in list) folders.Add(folder as string ?? "");
            return folders;
        }

        // ---- 실행 ----

        /// <summary>실행한다. 게임이 이 에디터인데 Play가 아니면 Play를 켜고, 켜진 뒤에 실행한다.</summary>
        void Run()
        {
            if (Kind == "editor" && !Application.isPlaying)
            {
                Pending = "run";
                EditorApplication.EnterPlaymode();
                return;
            }
            StartRun();
        }

        void StartRun()
        {
            var arguments = new List<string>();
            if (m_Rules.Length > 0)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(ProjectFolder, SampleSettings)));
                File.WriteAllText(Path.Combine(ProjectFolder, SampleSettings), "{}\n");
                arguments.Add(m_Rules);
                arguments.Add("--settings");
                arguments.Add(SampleSettings);
            }
            Attach(RunProcess.Start(null, ProjectFolder, arguments.ToArray()));
            Repaint();
        }

        /// <summary>
        /// 샘플로 한 번에 해 본다: 가져오고(스크립트를 다시 읽는다), 게임을 켜고, 그 규칙 다섯을 돌린다.
        /// 단계는 에디터 세션에 적어 두고 스크립트를 다시 읽은 뒤에 잇는다.
        /// </summary>
        public static void TrySample()
        {
            if (!QaplayInput.Compiled)
            {
                EditorUtility.DisplayDialog("qaplay", L("The new Input System is off in this project, so taps cannot reach the game. Turn it on first (Project Settings > qaplay, \"Input\").",
                    "이 프로젝트는 새 입력(Input System)이 꺼져 있어 탭이 게임에 전달되지 않습니다. 먼저 켜세요(Project Settings > qaplay의 \"입력\")."), "OK");
                return;
            }
            if (QaplayRunner.Find() == null)
            {
                if (!EditorUtility.DisplayDialog("qaplay", L("The qaplay runner is not installed. Install it now (about 40 MB)?", "qaplay 러너가 없습니다. 지금 설치할까요(약 40 MB)?"),
                        L("Install", "설치"), L("Cancel", "취소"))) return;
                QaplaySettingsProvider.InstallRunner();
                if (QaplayRunner.Find() == null) return;
            }
            Pending = "sample";
            if (QaplaySample.Imported == null) QaplaySample.Import(); // 스크립트를 다시 읽는다. 그 뒤에 ContinueSample이 잇는다
            EditorApplication.update += ContinueSample;
        }

        [InitializeOnLoadMethod]
        static void ContinueAfterReload()
        {
            if (Pending == "sample") EditorApplication.update += ContinueSample;
        }

        static void ContinueSample()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            EditorApplication.update -= ContinueSample;
            if (Pending != "sample") return;
            Pending = "";
            string folder = QaplaySample.Imported;
            if (folder == null)
            {
                EditorUtility.DisplayDialog("qaplay", L("The sample could not be imported.", "샘플을 가져오지 못했습니다."), "OK");
                return;
            }
            RunWindow window = Open();
            window.m_Rules = folder + "/Rules";
            window.Run();
        }

        // ---- 화면 ----

        void OnGUI()
        {
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            string runner = QaplayRunner.Find();
            bool running = m_Run != null && m_Run.Running;
            bool changing = EditorApplication.isPlayingOrWillChangePlaymode != Application.isPlaying;

            // 무엇을 어디서 돌리는지
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                string kind = Kind;
                GUILayout.Label(L("Game: ", "게임: ") + (kind == "editor" ? L("this editor (Play)", "이 에디터(Play)") : kind == "pc" ? L("PC build", "PC 빌드") : kind == "ios" ? "iOS" : "Android")
                                + (kind == "editor" ? Application.isPlaying ? L("  (running)", "  (켜져 있음)") : L("  (stopped: Run turns Play on first)", "  (꺼져 있음: 실행하면 Play부터 켭니다)") : ""),
                    EditorStyles.boldLabel);
                List<string> folders = RuleFolders();
                GUILayout.Label(L("Rules: ", "규칙: ") + (folders.Count == 0 ? L("none yet", "아직 없음") : string.Join(", ", folders)), EditorStyles.wordWrappedMiniLabel);
                if (m_Rules.Length > 0)
                {
                    Hint(L("The sample runs in this editor without the project's settings (sheet, Jira, target).", "샘플은 이 프로젝트의 설정(시트, Jira, 대상)을 쓰지 않고 이 에디터에서 돕니다."));
                    if (!running && GUILayout.Button(L("Run the project's rules instead", "샘플 대신 프로젝트의 규칙 돌리기"), EditorStyles.miniButton)) m_Rules = "";
                }
                else if (folders.Count == 0)
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button(L("Set the rules folders", "규칙 폴더 정하기"), EditorStyles.miniButton)) QaplaySettingsProvider.OpenGame();
                        if (GUILayout.Button(L("Record a rule (qaplay > Rules)", "규칙 기록하기 (qaplay > Rules)"), EditorStyles.miniButton)) EditorApplication.ExecuteMenuItem("qaplay/Rules");
                    }
            }

            if (runner == null)
            {
                EditorGUILayout.HelpBox(L("The qaplay runner is not installed.", "qaplay 러너가 설치되어 있지 않습니다."), MessageType.Warning);
                if (GUILayout.Button(L("Install it (Project Settings > qaplay)", "설치하기 (Project Settings > qaplay)"))) QaplaySettingsProvider.OpenStart();
            }
            else if (QaplayRunner.Chosen.Length > 0 && QaplayRunner.Older(QaplayRunner.VersionOf(runner)))
                EditorGUILayout.HelpBox(L("The runner picked in Preferences > qaplay is version ", "Preferences > qaplay에서 고른 러너는 ") + QaplayRunner.VersionOf(runner)
                                        + L(", older than this package (", " 버전으로, 이 패키지(") + QaplayRunnerInstall.Version
                                        + L("). It may not know newer options (Stop). Use \"Find it by itself\" or install again there.",
                                            ")보다 옛 버전입니다. 새 옵션(멈추기)을 모를 수 있습니다. 거기서 \"알아서 찾기\"를 누르거나 다시 설치하세요."), MessageType.Warning);

            System.Diagnostics.Process orphan = RunProcess.Orphan;
            if (orphan != null)
            {
                EditorGUILayout.HelpBox(L("A run started before the scripts were reloaded is still going (process ", "스크립트를 다시 읽기 전에 시작한 실행이 아직 돕니다(프로세스 ")
                                        + orphan.Id + L("). Its progress cannot be shown here.", "). 그 진행은 여기서 볼 수 없습니다."), MessageType.Warning);
                if (GUILayout.Button(L("End it", "끄기")))
                {
                    try { orphan.Kill(); }
                    catch (InvalidOperationException) { }
                }
            }

            EditorGUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(running || runner == null || orphan != null || changing || Pending == "run"))
                    if (GUILayout.Button(L("Run", "실행"), GUILayout.Height(30))) Run();
                using (new EditorGUI.DisabledScope(!running || m_Run.Stopping))
                    if (GUILayout.Button(m_Run != null && m_Run.Stopping ? L("Stopping...", "멈추는 중...") : L("Stop", "멈추기"), GUILayout.Height(30), GUILayout.Width(120))) m_Run.Stop();
            }
            if (Pending == "run") Hint(L("Turning Play on; the run starts when the game is up.", "Play를 켜는 중입니다. 게임이 뜨면 실행합니다."));
            Hint(L("Stop ends the rule that is running and keeps the results of the rules that finished. Turning Play off during a run is not reported as a crash.",
                "멈추기는 도는 규칙을 그만두고 끝난 규칙의 결과는 남깁니다. 실행 중에 Play를 꺼도 크래시로 올리지 않습니다."));

            if (m_Run != null)
            {
                DrawResult(m_Run);
                Title(L("Progress", "진행"));
                foreach (string line in m_Run.Lines) DrawLine(line);
                if (running) GUILayout.Label(L("Running...", "도는 중..."), EditorStyles.miniLabel);
            }
            EditorGUILayout.EndScrollView();
        }

        static GUIStyle s_Line;

        static void DrawLine(string line)
        {
            s_Line ??= new GUIStyle(EditorStyles.label) { wordWrap = true, richText = false, fontSize = 11 };
            Color was = GUI.contentColor;
            if (line.StartsWith("PASS", StringComparison.Ordinal)) GUI.contentColor = new Color(0.35f, 0.8f, 0.4f);
            else if (line.StartsWith("FAIL", StringComparison.Ordinal)) GUI.contentColor = new Color(1f, 0.4f, 0.35f);
            else if (line.StartsWith("FLAKY", StringComparison.Ordinal) || line.StartsWith("STOP", StringComparison.Ordinal)) GUI.contentColor = new Color(1f, 0.75f, 0.3f);
            else if (line.StartsWith("qaplay:", StringComparison.Ordinal)) GUI.contentColor = new Color(1f, 0.65f, 0.2f);
            EditorGUILayout.SelectableLabel(line, s_Line, GUILayout.Height(s_Line.CalcHeight(new GUIContent(line), EditorGUIUtility.currentViewWidth - 30)));
            GUI.contentColor = was;
        }

        static int Count(Dictionary<string, object> json, string key) => json != null && json.TryGetValue(key, out object v) && v != null ? Convert.ToInt32(v) : 0;

        void DrawResult(RunProcess run)
        {
            if (run.Running) return;
            Dictionary<string, object> json = run.Result;
            int passed = Count(json, "passed"), flaky = Count(json, "flaky"), failed = Count(json, "failed");
            string counts = L("passed ", "통과 ") + passed + L(", flaky ", ", 불안정 ") + flaky + L(", failed ", ", 실패 ") + failed;
            // 러너가 알린 문제(결과를 남기지 못함 등): "qaplay: "로 시작하는 줄
            List<string> notes = run.Lines.FindAll(line => line.StartsWith("qaplay:", StringComparison.Ordinal));
            switch (run.ExitCode)
            {
                case 0:
                    EditorGUILayout.HelpBox(L("All passed: ", "모두 통과했습니다: ") + counts, MessageType.Info);
                    break;
                case 1:
                    EditorGUILayout.HelpBox(L("Some rules failed: ", "실패한 규칙이 있습니다: ") + counts + L(". The reasons are in the progress below.", ". 까닭은 아래 진행에 있습니다."), MessageType.Error);
                    break;
                case 3:
                    int notRun = json != null && json.TryGetValue("notRun", out object list) && list is List<object> files ? files.Count : 0;
                    EditorGUILayout.HelpBox(L("Stopped before the end: ", "끝까지 가지 못했습니다: ") + (json?.GetValueOrDefault("stopped") ?? "") + "\n"
                                            + L("Finished rules: ", "끝난 규칙: ") + counts + L(" (their results are kept). Not run: ", " (결과를 남겼습니다). 돌리지 않음: ") + notRun,
                        MessageType.Warning);
                    break;
                case 2:
                    string why = notes.Count > 0 ? notes[notes.Count - 1].Substring("qaplay:".Length).Trim() : "";
                    EditorGUILayout.HelpBox(L("The run did not start: ", "실행을 시작하지 못했습니다: ") + why + "\n\n" + Advice(why), MessageType.Error);
                    if (why.Contains("nothing to run"))
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            if (GUILayout.Button(L("Set the rules folders", "규칙 폴더 정하기"))) QaplaySettingsProvider.OpenGame();
                            if (GUILayout.Button(L("Record a rule", "규칙 기록하기"))) EditorApplication.ExecuteMenuItem("qaplay/Rules");
                        }
                    notes.Clear();
                    break;
                default:
                    EditorGUILayout.HelpBox(string.Join("\n", run.Lines), MessageType.Error);
                    notes.Clear();
                    break;
            }
            if (notes.Count > 0) EditorGUILayout.HelpBox(string.Join("\n", notes), MessageType.Warning);
            if (json != null && json.GetValueOrDefault("report") is string report && report.Length > 0)
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(L("Open the report folder", "리포트 폴더 열기"))) EditorUtility.RevealInFinder(Path.Combine(report, "run.json"));
                    if (GUILayout.Button(L("Dashboard (Project Settings)", "대시보드 (Project Settings)"))) QaplaySettingsProvider.OpenReports();
                }
        }

        // 시작하지 못한 까닭(종료 코드 2)에 맞는 할 일
        static string Advice(string why)
        {
            if (why.Contains("nothing to run")) return L("Set the rules folders, or record a rule first.", "규칙 폴더를 정하거나, 먼저 규칙을 기록하세요.");
            if (why.Contains("settings")) return L("Fix the settings: Project Settings > qaplay, \"Check the settings with the runner\".", "설정을 고치세요: Project Settings > qaplay의 \"러너로 설정 확인\".");
            return L("The game could not be reached. Check: the game is running (Play in this editor, or the build on the device), the new Input System and the QA build are on, "
                     + "and nothing else uses the port (Project Settings > qaplay, \"Check the settings with the runner\").",
                "게임에 닿지 못했습니다. 확인할 것: 게임이 켜져 있는지(이 에디터의 Play, 또는 기기의 빌드), 새 입력과 QA 빌드가 켜져 있는지, "
                + "다른 프로그램이 포트를 쓰고 있지 않은지(Project Settings > qaplay의 \"러너로 설정 확인\").");
        }
    }
}
