using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using static Qaplay.Editor.QaplayUi;

namespace Qaplay.Editor
{
    /// <summary>설정 화면의 페이지들. 번호는 시작하기 목록의 순서와 같다.</summary>
    public enum QaplayPage { Start, Game, Sheet, Reports, Bugs, Layout }

    /// <summary>
    /// qaplay의 설정 화면: Project Settings > qaplay. 이 프로젝트를 어떻게 테스트할지를 정한다.
    /// 맨 위 "qaplay"는 시작하기(무엇이 되어 있고 무엇이 남았는지의 목록)이고, 아래에 번호 순서대로 하위 페이지가 있다:
    /// 1. 게임과 실행, 2. TC 시트, 3. 결과와 리포트, 4. 버그, 5. 배치 검사 예외. 이 PC에서만의 값(화면의 언어, 러너의 위치)은 Preferences > qaplay에 있다.
    /// 값은 프로젝트의 qaplay.json에 들어가고(저장소에 넣는다), 러너는 그 파일을 읽는다. QA 빌드 켜기만은 Unity의 Player 설정에 들어간다.
    /// 페이지마다 이 클래스를 이은 클래스 하나가 제 필드만 갖는다. 여기에는 모두가 쓰는 것만 있다: 설정 파일을 읽어 두기, 바꾸기, 틀.
    /// </summary>
    abstract class SettingsPage : SettingsProvider
    {
        const string Root = "Project/qaplay";

        static string PathOf(QaplayPage page) => page == QaplayPage.Start ? Root : Root + "/" + (int)page + " " + page;

        static string LabelOf(QaplayPage page) => page switch
        {
            QaplayPage.Game => L("1. Game and running", "1. 게임과 실행"),
            QaplayPage.Sheet => L("2. Test case sheet", "2. TC 시트"),
            QaplayPage.Reports => L("3. Results and reports", "3. 결과와 리포트"),
            QaplayPage.Bugs => L("4. Bugs", "4. 버그"),
            QaplayPage.Layout => L("5. Layout check exceptions", "5. 배치 검사 예외"),
            _ => "qaplay",
        };

        static readonly Dictionary<QaplayPage, string[]> Keywords = new Dictionary<QaplayPage, string[]>
        {
            [QaplayPage.Start] = new[] { "qaplay", "QA", "setup", "시작" },
            [QaplayPage.Game] = new[] { "QAPLAY", "QA build", "Android", "iOS", "device", "PC build", "rules", "retries", "port", "uGUI", "UI Toolkit", "connection", "token", "remote", "explore", "crash" },
            [QaplayPage.Sheet] = new[] { "sheet", "Google Sheets", "Excel", "CSV", "TC" },
            [QaplayPage.Reports] = new[] { "reports", "retention", "dashboard", "trend" },
            [QaplayPage.Bugs] = new[] { "bugs", "F12", "Jira", "Notion", "issue", "report" },
            [QaplayPage.Layout] = new[] { "layout", "overlap", "overflow", "exceptions" },
        };

        /// <summary>그 페이지를 연다(시작하기 목록의 "설정하기" 버튼, 다른 창).</summary>
        public static void Show(QaplayPage page) => SettingsService.OpenProjectSettings(PathOf(page));

        [SettingsProviderGroup]
        static SettingsProvider[] Create() => new SettingsProvider[] { new StartPage(), new GamePage(), new SheetPage(), new ReportsPage(), new BugsPage(), new LayoutPage() };

        [MenuItem("qaplay/Settings...", priority = 0)]
        static void Open() => Show(QaplayPage.Start);

        readonly QaplayPage m_Page;
        protected Dictionary<string, object> m_Settings;
        protected string m_Error;
        DateTime m_Read;

        protected SettingsPage(QaplayPage page) : base(PathOf(page), SettingsScope.Project, Keywords[page])
        {
            m_Page = page;
            label = LabelOf(page);
        }

        public sealed override void OnActivate(string searchContext, VisualElement rootElement)
        {
            Reload();
            Activate(QaplayRunner.Find() != null);
        }

        /// <summary>페이지를 열 때. 러너에 물을 것은 runner가 있을 때만 묻는다.</summary>
        protected virtual void Activate(bool runner)
        {
        }

        // 파일이 바뀌었으면(이 화면이나 러너가 썼으면) 다시 읽는다
        void Reload()
        {
            m_Read = File.Exists(SettingsFile) ? File.GetLastWriteTimeUtc(SettingsFile) : DateTime.MinValue;
            m_Settings = ReadSettings(out m_Error);
            Reloaded();
        }

        /// <summary>설정 파일을 다시 읽은 뒤(이 화면이 바꿨거나 밖에서 바뀌었다).</summary>
        protected virtual void Reloaded()
        {
        }

        protected void Change(Action<Dictionary<string, object>> change)
        {
            if (ChangeSettings(change)) Reload();
        }

        protected static Dictionary<string, object> Part(Dictionary<string, object> json, string name) => SettingsFileIO.Part(json, name);
        protected static string Text(Dictionary<string, object> part, string key) => SettingsFileIO.Text(part, key);
        protected static int Number(Dictionary<string, object> part, string key, int fallback) => SettingsFileIO.Number(part, key, fallback);

        public sealed override void OnGUI(string searchContext)
        {
            DateTime written = File.Exists(SettingsFile) ? File.GetLastWriteTimeUtc(SettingsFile) : DateTime.MinValue;
            if (written != m_Read) Reload();

            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 230;
            using (new EditorGUILayout.VerticalScope(new GUIStyle { padding = new RectOffset(10, 10, 4, 10) }))
            {
                if (m_Page == QaplayPage.Start) Draw(QaplayRunner.Find() != null);
                else DrawSubPage();
            }
            EditorGUIUtility.labelWidth = labelWidth;
        }

        void DrawSubPage()
        {
            EditorGUILayout.HelpBox(Intro, MessageType.None);
            if (m_Error != null)
            {
                EditorGUILayout.HelpBox(L("The settings file cannot be read, so nothing is changed here until it is fixed:\n", "설정 파일을 읽을 수 없어 고칠 때까지 여기서는 바꾸지 않습니다:\n")
                                        + m_Error + "\n" + SettingsFile, MessageType.Error);
                return;
            }
            bool runner = QaplayRunner.Find() != null;
            Draw(runner);
            if (!runner)
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.HelpBox(L("This needs the qaplay runner, which was not found. See qaplay (the first page).", "이 부분은 qaplay 러너가 있어야 하는데 찾지 못했습니다. 맨 위 qaplay 페이지를 보세요."), MessageType.Warning);
            }
        }

        /// <summary>하위 페이지의 맨 위: 이 페이지에서 무엇을 정하는지.</summary>
        protected abstract string Intro { get; }

        /// <summary>페이지의 내용. 설정 파일을 읽을 수 있을 때만 불린다(시작하기는 늘).</summary>
        protected abstract void Draw(bool runner);

        // ---- 여러 페이지가 쓰는 것 ----

        /// <summary>기록을 둘 폴더(설정의 reports, bugs). off면 남기지 않는다.</summary>
        protected void DrawFolder(string key, string english, string korean, string fallback)
        {
            Title(L(english, korean));
            string now = Text(m_Settings, key);
            using (new EditorGUILayout.HorizontalScope())
            {
                string value = EditorGUILayout.DelayedTextField(L("Folder", "폴더"), now.Length == 0 ? fallback : now);
                if (value != (now.Length == 0 ? fallback : now)) Change(json => json[key] = value.Trim());
                if (GUILayout.Button(L("Pick...", "고르기..."), GUILayout.Width(70)))
                {
                    string picked = EditorUtility.OpenFolderPanel(L(english, korean), ProjectFolder, "");
                    if (picked.Length > 0) Change(json => json[key] = Relative(picked));
                    GUI.FocusControl(null);
                }
            }
            if (now.Trim() == "off") EditorGUILayout.HelpBox(L("Turned off: nothing is kept. Write a folder to turn it on again.", "꺼져 있습니다: 남기지 않습니다. 폴더를 적으면 다시 켜집니다."), MessageType.Info);
            Hint(L("Write off to keep none. ", "남기지 않으려면 off라고 적습니다. ") +
                 L("It grows with every run: keep it out of version control (add it to .gitignore), or on a shared drive for the team. A relative path is from the project folder.",
                     "실행할 때마다 늘어납니다: 저장소에는 넣지 마세요(.gitignore에 더합니다). 팀이 함께 보려면 공유 드라이브에 둡니다. 상대 경로는 프로젝트 폴더 기준입니다."));
        }
    }
}
