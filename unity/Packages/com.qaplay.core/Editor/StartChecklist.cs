using System;
using System.Collections.Generic;
using System.IO;
using static Qaplay.Editor.QaplayUi;

namespace Qaplay.Editor
{
    /// <summary>
    /// 시작하기 목록에서 설정 파일로 정해지는 줄들(1~5): 무엇이 되어 있고 무엇이 남았는지. 화면 없이 설정만 받아 줄을 돌려준다.
    /// 러너, 입력, 샘플처럼 이 PC의 상태로 정해지는 줄은 시작하기 페이지가 그린다.
    /// </summary>
    public static class StartChecklist
    {
        public enum Mark { Done, Todo, Optional }

        public sealed class Item
        {
            public Mark mark;
            public string what, state;
            public QaplayPage page;
        }

        /// <param name="settings">설정 파일의 내용.</param>
        /// <param name="projectFolder">상대 경로(규칙 폴더, PC 빌드)의 기준.</param>
        /// <param name="qaBuild">대상의 종류(pc, android, ios)에서 QA 빌드가 켜졌는지.</param>
        public static List<Item> Items(Dictionary<string, object> settings, string projectFolder, Func<string, bool> qaBuild)
        {
            var items = new List<Item>();
            void Add(Mark mark, string what, string state, QaplayPage page) => items.Add(new Item { mark = mark, what = what, state = state, page = page });

            // 1. 게임과 실행
            Dictionary<string, object> target = SettingsFileIO.Part(settings, "target");
            string Target(string key) => SettingsFileIO.Text(target, key);
            string kind = Target("kind").Length == 0 ? "editor" : Target("kind");
            string where = L("1. Where the game runs", "1. 게임을 어디서 돌릴지");
            if (kind == "editor")
                Add(Mark.Done, where, L("In this editor (Play). For a PC build, Android or iOS, choose it here.", "이 에디터(Play). PC 빌드, Android, iOS는 여기서 고릅니다."), QaplayPage.Game);
            else
            {
                string platformName = kind == "pc" ? "PC" : kind == "ios" ? "iOS" : "Android";
                string missing = kind == "pc"
                    ? Target("app").Length == 0 ? L("Pick the PC build to start (.exe).", "띄울 PC 빌드(.exe)를 고르세요.")
                    : !File.Exists(Path.Combine(projectFolder, Target("app"))) ? L("The PC build is not there: ", "PC 빌드가 없습니다: ") + Target("app") : null
                    : Target("package").Length == 0
                        ? kind == "ios" ? L("Give the app's bundle ID.", "앱의 번들 ID를 적으세요.") : L("Give the app's package name.", "앱의 패키지 이름을 적으세요.")
                        : null;
                string what = kind == "pc" ? L("PC build: ", "PC 빌드: ") + Target("app") : platformName + ": " + Target("package");
                Add(missing == null ? Mark.Done : Mark.Todo, where, missing ?? what, QaplayPage.Game);
                bool qa = qaBuild(kind);
                Add(qa ? Mark.Done : Mark.Todo, L("1. QA build", "1. QA 빌드"),
                    qa ? L("On for ", "켜짐: ") + platformName + L(". Turn it off before a release build.", ". 출시 빌드 전에는 끕니다.")
                       : L("Off for ", "꺼짐: ") + platformName + L(". The build needs the agent: turn it on, then build.", ". 빌드에 에이전트가 들어가야 합니다: 켜고 빌드하세요."),
                    QaplayPage.Game);
            }
            List<string> rules = SettingsFileIO.Rules(settings);
            List<string> gone = rules.FindAll(folder => !Directory.Exists(Path.Combine(projectFolder, folder)));
            Add(rules.Count > 0 && gone.Count == 0 ? Mark.Done : Mark.Todo, L("1. Rules folders", "1. 규칙 폴더"),
                rules.Count == 0 ? L("None yet. Add the folder where your rule files are (make rules by recording in qaplay > Rules).", "아직 없습니다. 규칙 파일이 있는 폴더를 더하세요(규칙은 qaplay > Rules 창에서 기록해 만듭니다).")
                : gone.Count > 0 ? L("Not there: ", "없는 폴더: ") + string.Join(", ", gone)
                : string.Join(", ", rules),
                QaplayPage.Game);

            // 2. TC 시트
            Dictionary<string, object> sheet = SettingsFileIO.Part(settings, "sheet");
            Add(sheet != null ? Mark.Done : Mark.Optional, L("2. Test case sheet", "2. TC 시트"),
                sheet != null ? L("Connected: ", "이어짐: ") + (SettingsFileIO.Text(sheet, "type").Length == 0 ? "csv" : SettingsFileIO.Text(sheet, "type"))
                : L("Not connected: results go to the run reports only. Connect Google Sheets, Excel or CSV if your team keeps test cases there.",
                    "잇지 않음: 결과는 실행 리포트에만 남습니다. 팀이 TC를 Google Sheets, Excel, CSV에 적는다면 잇습니다."),
                QaplayPage.Sheet);

            // 3. 결과와 리포트
            string reports = SettingsFileIO.Text(settings, "reports");
            Add(Mark.Done, L("3. Results and reports", "3. 결과와 리포트"),
                reports.Trim() == "off" ? L("Turned off: runs keep no report", "꺼져 있습니다: 실행 리포트를 남기지 않습니다")
                : L("Every run is kept in ", "실행마다 이곳에 남습니다: ") + (reports.Length == 0 ? "qaplay-reports" : reports)
                + (SettingsFileIO.Part(settings, "retention") == null ? L(" (default retention)", " (기본 보관 기한)") : L(" (retention set)", " (보관 기한을 정함)"))
                + L(". The dashboard shows them.", ". 대시보드로 봅니다."),
                QaplayPage.Reports);

            // 4. 버그
            Dictionary<string, object> issues = SettingsFileIO.Part(settings, "issues");
            Add(issues != null ? Mark.Done : Mark.Optional, L("4. Bugs", "4. 버그"),
                (issues != null ? L("Sent to ", "올리는 곳: ") + SettingsFileIO.Text(issues, "type") + " " + SettingsFileIO.Text(issues, "site") + " " + SettingsFileIO.Text(issues, "project")
                    : L("Kept on this PC only. Connect Jira to send them there.", "이 PC에만 남습니다. Jira를 이으면 거기에도 올라갑니다."))
                + L(". Testers report with F12 or a three-finger hold (changeable).", ". 테스터는 F12나 세 손가락 누르기로 제보합니다(바꿀 수 있음)."),
                QaplayPage.Bugs);

            // 5. 배치 검사 예외
            Add(Mark.Optional, L("5. Layout check exceptions", "5. 배치 검사 예외"),
                L("Only when the layout check reports overlaps or overflows that are on purpose.", "배치 검사가 알린 겹침이나 넘침이 의도한 것일 때만 등록합니다."),
                QaplayPage.Layout);
            return items;
        }
    }
}
