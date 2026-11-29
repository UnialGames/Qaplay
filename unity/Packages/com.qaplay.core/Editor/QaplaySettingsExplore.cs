using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Qaplay.Editor.QaplayUi;

namespace Qaplay.Editor
{
    // 설정 화면 "1. 게임과 실행"의 "자동 탐색" 부분: 설정의 explore. 러너(qaplay explore)가 읽는다
    sealed partial class QaplaySettingsProvider
    {
        // 러너의 ExploreStrategies와 같은 이름. 첫째가 기본값이다
        static readonly string[] ExploreStrategies = { "guided", "random" };
        static readonly string[] AvoidKinds = { "id", "name", "text", "type" };

        int m_NewAvoidKind;
        string m_NewAvoidValue = "";

        void DrawExplore()
        {
            Title(L("Exploring", "자동 탐색"));
            Hint(L("qaplay explore taps what can be tapped, looking for exceptions, crashes and freezes. What it finds is replayed, shortened to the taps that are needed, "
                   + "saved as a rule file and registered as a bug.",
                "qaplay explore가 누를 수 있는 것을 스스로 눌러 가며 예외, 크래시, 프리징을 찾습니다. 찾은 것은 다시 돌려 확인하고, 필요한 탭만 남겨 규칙 파일로 남기고, 버그로 올립니다."));

            Dictionary<string, object> explore = Part(m_Settings, "explore");
            int index = Mathf.Max(0, Array.IndexOf(ExploreStrategies, Text(explore, "strategy")));
            int picked = EditorGUILayout.Popup(new GUIContent(L("Next tap", "다음에 누를 것"),
                    L("Least tapped first reaches every element sooner. Anything is plain random.", "덜 눌러 본 것 먼저가 모든 요소에 더 빨리 닿습니다. 아무것이나는 순수한 무작위입니다.")),
                index, new[] { L("Least tapped first (guided)", "덜 눌러 본 것 먼저 (guided)"), L("Anything (random)", "아무것이나 (random)") });
            if (picked != index) Change(json => Section(json, "explore")["strategy"] = ExploreStrategies[picked]);

            void Field(string key, string english, string korean, int fallback, int least, string help)
            {
                int now = Number(explore, key, fallback);
                int value = Mathf.Max(least, EditorGUILayout.DelayedIntField(new GUIContent(L(english, korean), help), now));
                if (value != now) Change(json => Section(json, "explore")[key] = value);
            }
            Field("steps", "Taps in one run", "한 번에 누르는 횟수", 200, 1,
                L("How many taps qaplay explore makes. Taps that did not land are counted too.", "qaplay explore가 누르는 횟수입니다. 눌리지 않은 시도도 셉니다."));
            Field("depth", "Start over after (taps)", "처음으로 돌아가는 간격(탭)", 25, 1,
                L("After this many taps without finding anything, the game goes back to the first state. It keeps the paths short.", "이만큼 누르고도 찾지 못하면 게임을 처음 상태로 되돌립니다. 경로가 길어지지 않게 합니다."));
            Field("replays", "Replays to confirm and shorten", "확인하고 줄일 때 다시 돌리는 횟수", 30, 0,
                L("At most this many replays for each finding. 0 saves the path as it was found, and registers no bug.", "찾은 것 하나에 다시 돌리는 횟수의 한도입니다. 0이면 찾은 그대로 남기고 버그로 올리지 않습니다."));

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField(L("Never tap", "누르지 않을 요소"), EditorStyles.boldLabel);
            Hint(L("Exploring taps anything it can. List what it must never tap: payment, log out, links that leave the game. Everything inside a listed element is left alone too.",
                "탐색은 누를 수 있으면 무엇이든 누릅니다. 눌리면 안 되는 것을 적어 두세요: 결제, 로그아웃, 게임 밖으로 나가는 링크. 적은 요소의 안쪽도 누르지 않습니다."));
            var avoid = new List<object>();
            if (explore != null && explore.TryGetValue("avoid", out object value) && value is List<object> list) avoid.AddRange(list);
            for (int n = 0; n < avoid.Count; n++)
            {
                int at = n;
                var parts = new List<string>();
                if (avoid[n] is Dictionary<string, object> selector)
                    foreach (KeyValuePair<string, object> pair in selector) parts.Add(pair.Key + ": " + pair.Value);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(string.Join(", ", parts));
                    if (GUILayout.Button(L("Remove", "빼기"), GUILayout.Width(70)))
                        Change(json =>
                        {
                            var kept = new List<object>(avoid);
                            kept.RemoveAt(at);
                            if (kept.Count == 0) Section(json, "explore").Remove("avoid");
                            else Section(json, "explore")["avoid"] = kept;
                        });
                }
            }
            if (avoid.Count == 0) Hint(L("(none yet)", "(아직 없음)"));
            using (new EditorGUILayout.HorizontalScope())
            {
                m_NewAvoidKind = EditorGUILayout.Popup(m_NewAvoidKind, new[] { "ID", L("Name", "이름"), L("Text", "글자"), L("Type", "종류") }, GUILayout.Width(90));
                m_NewAvoidValue = EditorGUILayout.TextField(m_NewAvoidValue);
                using (new EditorGUI.DisabledScope(m_NewAvoidValue.Trim().Length == 0))
                    if (GUILayout.Button(L("Add", "더하기"), GUILayout.Width(70)))
                    {
                        string kind = AvoidKinds[m_NewAvoidKind], text = m_NewAvoidValue.Trim();
                        Change(json => Section(json, "explore")["avoid"] = new List<object>(avoid) { new Dictionary<string, object> { [kind] = text } });
                        m_NewAvoidValue = "";
                        GUI.FocusControl(null);
                    }
            }
            Hint(L("The name, text and ID of an element are in qaplay > Dump UI, or in qaplay dump.", "요소의 이름, 글자, ID는 qaplay > Dump UI나 qaplay dump에서 볼 수 있습니다."));
        }
    }
}
