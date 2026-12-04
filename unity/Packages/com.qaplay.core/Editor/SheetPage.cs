using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Qaplay.Editor.QaplayUi;

namespace Qaplay.Editor
{
    // 설정 화면 "2. TC 시트": 팀이 TC를 적는 시트를 잇는다(설정의 sheet). 종류(Google Sheets, Excel, CSV, 모듈이 더한 것)와 단계는 러너가 답한다(qaplay connect)
    sealed class SheetPage : SettingsPage
    {
        readonly ConnectSection m_Sheet;
        List<(string tc, string rule)> m_Cases;

        public SheetPage() : base(QaplayPage.Sheet)
        {
            m_Sheet = new ConnectSection("sheet", "sheet", new ConnectSection.Words
            {
                notConnected = () => L("Not connected. Choose the kind of sheet your team writes test cases in, then go through the steps from 1.",
                    "아직 잇지 않았습니다. 팀이 TC를 적는 시트의 종류를 고르고, 1번부터 차례대로 하세요."),
                changing = () => L("Connecting another sheet. The one connected now stays until you press Connect at the end.",
                    "다른 시트로 바꾸는 중입니다. 끝에서 \"연결\"을 누르기 전까지는 지금 이어진 시트가 그대로입니다."),
                connectedNote = () => L("qaplay run writes each test case's latest result there, and a row in the summary.", "qaplay run을 돌리면 TC마다의 최신 결과와 요약 한 줄이 여기에 적힙니다."),
                disconnect = () => L("Disconnect the sheet? The sheet itself is not changed; results just stop going there.",
                    "시트 연결을 끊을까요? 시트 자체는 그대로이고, 결과가 더는 거기에 적히지 않습니다."),
                noKinds = () => L("The runner on this PC told no kinds of sheet. Check that it is this package's version (Preferences > qaplay).",
                    "이 PC의 러너가 시트의 종류를 알리지 않았습니다. 이 패키지와 같은 버전인지 보세요(Preferences > qaplay)."),
                buttons = section =>
                {
                    if (GUILayout.Button(L("Read the test cases", "TC 불러오기"), GUILayout.Height(24))) LoadCases(section);
                },
                below = _ => DrawCases(),
            });
        }

        protected override string Intro => L("Optional. Connect the sheet where your team writes test cases: qaplay run writes each test case's latest result and a summary there.",
            "골라서 씁니다. 팀이 TC를 적는 시트를 이으면 qaplay run이 TC마다의 최신 결과와 요약을 거기에 적습니다.");

        protected override void Activate(bool runner)
        {
            m_Cases = null;
            if (runner) m_Sheet.OnEnable(m_Settings);
        }

        protected override void Draw(bool runner)
        {
            if (runner) m_Sheet.OnGUI(m_Settings);
        }

        void LoadCases(ConnectSection section)
        {
            QaplayRunner.Result result = Call(L("Reading the test cases...", "TC를 읽는 중..."), "tc", "list", "--settings", SettingsFile, "--json");
            m_Cases = RunnerAnswers.Cases(result);
            section.Done = null;
            section.Problem = m_Cases == null ? L("The test cases could not be read.\n", "TC를 읽지 못했습니다.\n") + result.error : null;
        }

        void DrawCases()
        {
            if (m_Cases != null)
            {
                Title(L("Test cases", "TC 목록"));
                Hint(m_Cases.Count == 0
                    ? L("No test cases yet. Write them in the sheet, one per row.", "아직 TC가 없습니다. 시트에 한 줄에 하나씩 적으세요.")
                    : m_Cases.Count + L(" test case(s)", "개의 TC"));
                foreach ((string tc, string rule) in m_Cases) EditorGUILayout.LabelField(tc + "   " + L("rule: ", "규칙: ") + rule);
            }
            Title(L("Linking a rule to a test case", "규칙과 TC 잇기"));
            Hint(L("Write the test case number at the top of the rule file: tc: TC-012. The sheet's rule status is looked up in the rules folders (page 1).",
                "규칙 파일의 머리말에 TC 번호를 적습니다: tc: TC-012. 시트의 규칙 상태는 규칙 폴더(1번 페이지)에서 찾습니다."));
        }
    }
}
