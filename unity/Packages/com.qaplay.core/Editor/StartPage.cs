using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using static Qaplay.Editor.QaplayUi;

namespace Qaplay.Editor
{
    // 설정 화면의 맨 위 "qaplay": 시작하기. 해야 할 일을 순서대로 보여 주고(되어 있음, 할 일, 골라서), 줄마다 그 페이지로 가는 버튼을 둔다.
    // Unity의 XR Project Validation처럼 무엇이 남았는지를 한눈에 보이게 하고, 고치는 일은 하위 페이지에서 한다. 설정으로 정해지는 줄은 StartChecklist가 정한다
    sealed class StartPage : SettingsPage
    {
        static GUIStyle s_Mark;

        static GUIStyle MarkStyle => s_Mark ??= new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter };

        List<string> m_Problems;
        bool m_Copied;

        public StartPage() : base(QaplayPage.Start)
        {
        }

        protected override string Intro => "";

        // 설정이 바뀌면 앞서 확인한 것은 맞지 않을 수 있다
        protected override void Reloaded() => m_Problems = null;

        static bool QaBuild(string kind) => QaBuildSymbol.On(TargetKind.Of(kind).Build);

        /// <summary>러너를 받아 설치한다(시작하기와 Preferences의 "설치" 버튼). 진행을 보여 주고, 안 되면 까닭을 알린다.</summary>
        internal static void InstallRunner()
        {
            string problem;
            try
            {
                problem = QaplayRunnerInstall.Install((done, text) => EditorUtility.DisplayCancelableProgressBar("qaplay", text, done));
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            if (problem == "cancelled") return;
            if (problem != null)
                EditorUtility.DisplayDialog("qaplay", L("The runner could not be installed.\n\n", "러너를 설치하지 못했습니다.\n\n") + problem, "OK");
        }

        // 한 줄: 표시, 할 일, 지금 상태, 그 페이지로 가는 버튼(둘째 버튼은 골라서)
        static void Row(StartChecklist.Mark mark, string what, string state, Action go, string button = null, Action go2 = null, string button2 = null)
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                Color was = GUI.contentColor;
                GUI.contentColor = mark == StartChecklist.Mark.Done ? new Color(0.35f, 0.8f, 0.4f) : mark == StartChecklist.Mark.Todo ? new Color(1f, 0.65f, 0.2f) : new Color(0.6f, 0.6f, 0.6f);
                GUILayout.Label(mark == StartChecklist.Mark.Done ? L("Done", "완료") : mark == StartChecklist.Mark.Todo ? L("To do", "할 일") : L("Optional", "선택"), MarkStyle, GUILayout.Width(52), GUILayout.Height(32));
                GUI.contentColor = was;
                using (new EditorGUILayout.VerticalScope())
                {
                    GUILayout.Label(what, EditorStyles.boldLabel);
                    GUILayout.Label(state, EditorStyles.wordWrappedMiniLabel);
                }
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(go2 == null ? 100 : 130)))
                {
                    if (go != null && GUILayout.Button(button ?? L("Set up", "설정하기"), GUILayout.Height(go2 == null ? 28 : 22))) go();
                    if (go2 != null && GUILayout.Button(button2, GUILayout.Height(22))) go2();
                }
            }
        }

        // qaplay의 탭은 Input System으로 들어간다. 프로젝트가 그것을 읽지 않으면 넣어도 아무 일도 일어나지 않는다
        static void DrawInputRow()
        {
            string title = L("Input", "입력");
            if (!QaplayInput.Compiled)
            {
                if (QaplayInput.TurnedOn)
                    Row(StartChecklist.Mark.Todo, title, L("The new Input System is turned on, but the editor has to restart before it works.", "새 입력(Input System)을 켰습니다. 에디터를 다시 시작해야 적용됩니다."),
                        QaplayInput.Restart, L("Restart", "다시 시작"));
                else
                    Row(StartChecklist.Mark.Todo, title,
                        L("The new Input System is off in this project, so qaplay's taps cannot reach the game. Turn on sets Active Input Handling to Both "
                          + "(the old input keeps working) and restarts the editor.",
                            "이 프로젝트는 새 입력(Input System)이 꺼져 있어 qaplay의 탭이 게임에 전달되지 않습니다. \"켜기\"는 Active Input Handling을 Both로 바꾸고"
                            + "(옛 입력도 그대로 됩니다) 에디터를 다시 시작합니다."),
                        () =>
                        {
                            QaplayInput.TurnOn();
                            QaplayInput.Restart();
                        }, L("Turn on", "켜기"));
                return;
            }
            List<UnityEngine.EventSystems.EventSystem> old = QaplayInput.OldEventSystems();
            if (old.Count > 0)
                Row(StartChecklist.Mark.Todo, title,
                    L("The EventSystem in the open scene (", "열린 씬의 EventSystem(") + old[0].name
                    + L(") has an input module that does not read the new Input System, so taps cannot reach uGUI. Replace swaps it for InputSystemUIInputModule (save the scene after).",
                        ")이 새 입력을 읽지 않는 입력 모듈을 씁니다. 탭이 uGUI에 전달되지 않습니다. \"바꾸기\"는 InputSystemUIInputModule로 바꿉니다(바꾼 뒤 씬을 저장하세요)."),
                    () => QaplayInput.Replace(old), L("Replace", "바꾸기"));
            else
                Row(StartChecklist.Mark.Done, title, L("The new Input System is on: taps reach the game. Other scenes are checked when they are open.",
                    "새 입력(Input System)이 켜져 있습니다: 탭이 게임에 전달됩니다. 다른 씬은 열었을 때 확인합니다."), null);
        }

        static void DrawSampleRow()
        {
            if (!QaplaySample.Available) return;
            string title = L("Sample (optional)", "샘플 (선택)");
            string imported = QaplaySample.Imported;
            // 가져오지 않았는데 샘플의 코드가 이미 프로젝트에 있다(qaplay 저장소 안의 프로젝트): 또 가져오면 같은 코드가 두 벌이 된다
            if (imported == null && UnityEditor.Compilation.CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName("Qaplay.Sample") != null) return;
            if (imported == null)
                Row(StartChecklist.Mark.Optional, title,
                    L("Try qaplay on a small shop screen before your own game. \"Try it\" copies it into Assets/Samples, turns Play on and runs its five rules in the Run window.",
                        "자기 게임에 붙이기 전에 작은 상점 화면으로 먼저 해 볼 수 있습니다. \"해 보기\"는 Assets/Samples에 복사하고, Play를 켜고, 실행 창에서 그 규칙 다섯을 돌립니다."),
                    RunWindow.TrySample, L("Try it", "해 보기"));
            else
                Row(StartChecklist.Mark.Optional, title,
                    L("Imported: ", "가져옴: ") + imported + L(". \"Run it\" runs its rules in the Run window (the shop shows on every Play). Remove it when you are done.",
                        ". \"돌려 보기\"는 실행 창에서 그 규칙을 돌립니다(Play를 누를 때마다 상점이 뜹니다). 다 해 봤으면 지웁니다."),
                    RunWindow.TrySample, L("Run it", "돌려 보기"),
                    () =>
                    {
                        if (EditorUtility.DisplayDialog("qaplay", L("Remove the sample? What you changed in it is removed too:\n", "샘플을 지울까요? 그 안에서 고친 것도 함께 지워집니다:\n") + imported,
                                L("Remove", "지우기"), L("Cancel", "취소")))
                            QaplaySample.Remove();
                    }, L("Remove", "지우기"));
        }

        // 터미널과 CI에서 부르는 실행 스크립트. 이 PC의 경로를 담지 않아 저장소에 넣는다. 패키지 버전이 바뀌면 다시 만든다
        static void DrawScriptsRow()
        {
            string title = L("Terminal and CI (optional)", "터미널과 CI (선택)");
            QaplayScripts.State state = QaplayScripts.Check(ProjectFolder, QaplayRunnerInstall.Version);
            string what = L("qaplay.cmd and qaplay in the project folder run the runner of this package's version, so qaplay run works in a terminal there without PATH. "
                            + "Commit them: on a PC without that runner (a build server too) they download it once into the user folder. QAPLAY_RUNNER runs another runner.",
                "프로젝트 폴더의 qaplay.cmd와 qaplay가 이 패키지 버전의 러너를 부릅니다. 그래서 그 폴더의 터미널에서 PATH 없이 qaplay run을 쓸 수 있습니다. "
                + "저장소에 넣으세요: 그 러너가 없는 PC(빌드 서버도)에서는 한 번 받아 사용자 폴더에 둡니다. 다른 러너를 쓰려면 환경 변수 QAPLAY_RUNNER.");
            Action make = () => QaplayScripts.Write(ProjectFolder, QaplayRunnerInstall.Version);
            if (state == QaplayScripts.State.Missing) Row(StartChecklist.Mark.Optional, title, what, make, L("Make", "만들기"));
            else if (state == QaplayScripts.State.Outdated)
                Row(StartChecklist.Mark.Todo, title, L("The scripts are for another version (the package changed). Make them again. ", "스크립트가 다른 버전을 부릅니다(패키지가 바뀜). 다시 만드세요. ") + what,
                    make, L("Make again", "다시 만들기"));
            else Row(StartChecklist.Mark.Done, title, what, null);
        }

        protected override void Draw(bool runnerFound)
        {
            EditorGUILayout.HelpBox(L("qaplay tests this game the way a person does: rules tap the screen and check what happens, and the runner (qaplay) reports the results. "
                                      + "Go through the list below from the top. Each line opens its page; the pages are also in the tree on the left (1 to 5).",
                    "qaplay는 사람이 하듯 이 게임을 테스트합니다: 규칙이 화면을 누르고 결과를 확인하며, 러너(qaplay)가 결과를 남깁니다. "
                    + "아래 목록을 위에서부터 따라가세요. 줄마다 그 페이지를 엽니다. 왼쪽 트리의 qaplay 아래(1~5)에도 있습니다."), MessageType.Info);

            // ---- 설정 파일 ----
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.SelectableLabel(L("Settings file: ", "설정 파일: ") + SettingsFile
                                                + (File.Exists(SettingsFile) ? "" : L("   (not there yet: it is made when you change something)", "   (아직 없음: 무엇이든 바꾸면 생깁니다)")),
                    EditorStyles.miniLabel, GUILayout.Height(EditorGUIUtility.singleLineHeight));
            }
            Hint(L("Put it in version control: the runner, CI and your team read the same file.", "저장소에 넣으세요: 러너와 CI와 팀이 같은 파일을 읽습니다."));
            if (m_Error != null)
            {
                EditorGUILayout.HelpBox(L("The settings file cannot be read. Fix it (or delete it to start over):\n", "설정 파일을 읽을 수 없습니다. 고치거나, 지우고 다시 시작하세요:\n") + m_Error, MessageType.Error);
                return;
            }

            Title(L("Getting started", "시작하기"));
            // 0. 러너
            string runner = QaplayRunner.Find();
            if (runner != null)
                Row(StartChecklist.Mark.Done, L("The qaplay runner", "qaplay 러너"), runner, () => SettingsService.OpenUserPreferences(QaplayPreferences.Path), L("Preferences", "Preferences"));
            else
                Row(StartChecklist.Mark.Todo, L("The qaplay runner", "qaplay 러너"),
                    L("Not installed. Install downloads the runner of this version (", "설치되어 있지 않습니다. \"설치\"를 누르면 이 버전(") + QaplayRunnerInstall.Version
                    + L(", about 40 MB) and unpacks it into your user folder. Nothing else needs to be installed.", ", 약 40 MB)의 러너를 받아 사용자 폴더에 풉니다. 따로 설치할 것은 없습니다."),
                    InstallRunner, L("Install", "설치"));

            // 0. 입력: 탭이 게임에 전달되는 설정인지
            DrawInputRow();
            // 0. 샘플: 자기 게임에 붙이기 전에 먼저 해 볼 수 있는 화면
            DrawSampleRow();

            // 1~5: 설정으로 정해지는 줄
            foreach (StartChecklist.Item item in StartChecklist.Items(m_Settings, ProjectFolder, QaBuild))
            {
                QaplayPage page = item.page;
                Row(item.mark, item.what, item.state, () => Show(page));
            }

            // ---- 러너로 확인 ----
            EditorGUILayout.Space(8);
            using (new EditorGUI.DisabledScope(runner == null))
                if (GUILayout.Button(L("Check the settings with the runner", "러너로 설정 확인"), GUILayout.Height(26)))
                    // 러너가 qaplay run과 같게 읽어 확인한다: 규칙 폴더, PC 빌드 파일, Android 기기와 앱
                    m_Problems = RunnerAnswers.Problems(Call(L("Checking the settings...", "설정을 확인하는 중..."), "settings", "--json"));
            Hint(L("The runner reads the settings as qaplay run would: the rules folders, the PC build file, the Android or iOS device and app.",
                "러너가 qaplay run과 같게 읽어 확인합니다: 규칙 폴더, PC 빌드 파일, Android나 iOS의 기기와 앱."));
            if (m_Problems != null)
            {
                if (m_Problems.Count == 0) EditorGUILayout.HelpBox(L("Checked: nothing is wrong.", "확인했습니다: 문제가 없습니다."), MessageType.Info);
                else EditorGUILayout.HelpBox(string.Join("\n", m_Problems.ConvertAll(problem => "• " + problem)), MessageType.Warning);
            }

            Title(L("Then", "그다음"));
            Row(StartChecklist.Mark.Optional, L("6. Run", "6. 실행"),
                L("The Run window (qaplay > Run) runs the rules folders and shows each result. The results also go to the reports, and to the sheet and Jira when they are connected. "
                  + "To make a rule, record what you do in qaplay > Rules.",
                    "실행 창(qaplay > Run)이 규칙 폴더를 돌리고 결과를 하나씩 보여 줍니다. 결과는 리포트에, 이어 두었으면 시트와 Jira에도 남습니다. "
                    + "규칙은 qaplay > Rules 창에서 하는 것을 기록해 만듭니다."),
                () => RunWindow.Open(), L("Run window", "실행 창"));
            DrawScriptsRow();
            Hint(L("The language of these pages and where the runner is are set per PC in Preferences > qaplay.", "이 화면의 언어와 러너의 위치는 PC마다 Preferences > qaplay에서 정합니다."));

            // ---- 물을 때 ----
            EditorGUILayout.Space(8);
            if (GUILayout.Button(L("Copy diagnostics", "진단 복사"), GUILayout.Height(24)))
            {
                EditorGUIUtility.systemCopyBuffer = Diagnostics.Text(new Diagnostics.Facts
                {
                    package = QaplayRunnerInstall.Version, unity = Application.unityVersion, os = SystemInfo.operatingSystem, platform = QaplayRunnerInstall.Platform,
                    runner = runner, runnerVersion = QaplayRunner.VersionOf(runner), home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    inputCompiled = QaplayInput.Compiled, inputTurnedOn = QaplayInput.TurnedOn, modules = QaplayModules.Read(true),
                    settings = m_Settings, settingsError = m_Error, checklist = StartChecklist.Items(m_Settings, ProjectFolder, QaBuild),
                });
                m_Copied = true;
            }
            if (m_Copied) EditorGUILayout.HelpBox(L("Copied to the clipboard.", "클립보드에 복사했습니다."), MessageType.Info);
            Hint(L("When something does not work, paste this where you ask (an issue, a chat). It has the versions and the shape of the settings, never addresses, ids, names or tokens.",
                "안 될 때 묻는 곳(이슈, 채팅)에 붙여 넣으세요. 버전과 설정의 모양만 들어 있고 주소, 아이디, 이름, 토큰은 들어가지 않습니다."));
        }
    }

    /// <summary>Preferences > qaplay: 이 PC에서만의 값(화면의 언어, 러너의 위치). 프로젝트의 설정 파일에는 들어가지 않는다.</summary>
    sealed class QaplayPreferences : SettingsProvider
    {
        public const string Path = "Preferences/qaplay";

        QaplayPreferences() : base(Path, SettingsScope.User, new[] { "qaplay", "language", "runner" })
        {
        }

        [SettingsProvider]
        static SettingsProvider Create() => new QaplayPreferences();

        public override void OnGUI(string searchContext)
        {
            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 230;
            using (new EditorGUILayout.VerticalScope(new GUIStyle { padding = new RectOffset(10, 10, 4, 10) }))
            {
                EditorGUILayout.HelpBox(L("These are for this PC only and are not in the project's settings file. The project's settings are in Project Settings > qaplay.",
                    "이 PC에서만 쓰는 값입니다. 프로젝트의 설정 파일에는 들어가지 않습니다. 프로젝트의 설정은 Project Settings > qaplay에 있습니다."), MessageType.None);

                Title(L("Language", "언어"));
                string[] values = { "auto", "en", "ko" };
                int index = Mathf.Max(0, Array.IndexOf(values, Language));
                int picked = EditorGUILayout.Popup(L("Language of qaplay's windows", "qaplay 화면의 언어"), index, new[] { L("Same as this PC", "이 PC와 같게"), "English", "한국어" });
                if (picked != index) Language = values[picked];
                Hint(L("The page names in the tree change after the scripts are reloaded.", "왼쪽 트리의 페이지 이름은 스크립트를 다시 읽은 뒤에 바뀝니다."));

                Title(L("The qaplay runner", "qaplay 러너"));
                string found = QaplayRunner.Find();
                EditorGUILayout.SelectableLabel(found ?? L("Not found", "찾지 못함"), EditorStyles.miniLabel, GUILayout.Height(EditorGUIUtility.singleLineHeight));
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(L("Pick qaplay.exe...", "qaplay.exe 고르기..."), GUILayout.Height(24)))
                    {
                        string file = EditorUtility.OpenFilePanel("qaplay", "", Application.platform == RuntimePlatform.WindowsEditor ? "exe" : "");
                        if (file.Length > 0) QaplayRunner.Chosen = file;
                    }
                    using (new EditorGUI.DisabledScope(QaplayRunner.Chosen.Length == 0))
                        if (GUILayout.Button(L("Find it by itself", "알아서 찾기"), GUILayout.Height(24), GUILayout.Width(130))) QaplayRunner.Chosen = "";
                    if (GUILayout.Button(QaplayRunnerInstall.Installed == null ? L("Install", "설치") : L("Install again", "다시 설치"), GUILayout.Height(24), GUILayout.Width(110)))
                        StartPage.InstallRunner();
                }
                Hint(L("Without a pick, it is looked for in: the QAPLAY_RUNNER environment variable, the runner build in the folders above this project (when it is inside the qaplay repository), "
                       + "the runner installed here (", "고르지 않으면 이 순서로 찾습니다: 환경 변수 QAPLAY_RUNNER, 이 프로젝트 위쪽 폴더의 러너 빌드(qaplay 저장소 안에 있을 때), 여기서 설치한 러너(")
                     + QaplayRunnerInstall.Folder + L("), then PATH.", "), PATH."));
                Hint(L("Install downloads version ", "\"설치\"는 이 패키지와 같은 버전(") + QaplayRunnerInstall.Version
                     + L(" (the version of this package) from ", ")을 받습니다: ") + QaplayRunnerInstall.Url);
            }
            EditorGUIUtility.labelWidth = labelWidth;
        }
    }
}
