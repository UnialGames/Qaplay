using System.Collections.Generic;
using UnityEditor;
using static Qaplay.Editor.QaplayUi;

namespace Qaplay.Editor
{
    // 설정 화면 "1. 게임과 실행"의 "UI 시스템" 부분: 설정의 ui. 게임 안의 에이전트가 읽는다(에디터의 Play는 바로, QA 빌드는 빌드할 때 넣는다)
    sealed partial class QaplaySettingsProvider
    {
        static readonly (string name, string label)[] UiSystems = { ("ugui", "uGUI (Canvas)"), ("uitk", "UI Toolkit (UIDocument)") };

        void DrawUiSystems()
        {
            Title(L("UI systems", "UI 시스템"));
            Hint(L("Which UI systems qaplay reads and taps. A project that uses both keeps both on: their elements are found with the same rules. "
                   + "Turn off the one the game does not use. A QA build gets this when it is built: build again after a change.",
                "qaplay가 읽고 누를 UI 시스템입니다. 둘을 함께 쓰는 프로젝트는 둘 다 켜 둡니다: 두 쪽의 요소를 같은 규칙으로 찾습니다. "
                + "게임이 쓰지 않는 쪽은 끕니다. QA 빌드에는 빌드할 때 들어가므로 바꾼 뒤 다시 빌드합니다."));

            // 적지 않았으면 모두 켜진 것이다
            var on = new List<string>();
            if (m_Settings.TryGetValue("ui", out object value) && value is List<object> list)
                foreach (object name in list) on.Add(name as string);
            else foreach ((string name, _) in UiSystems) on.Add(name);

            foreach ((string name, string label) in UiSystems)
            {
                bool was = on.Contains(name);
                bool now = EditorGUILayout.ToggleLeft(label, was);
                if (now == was) continue;
                var next = new List<object>();
                foreach ((string other, _) in UiSystems)
                    if (other == name ? now : on.Contains(other)) next.Add(other);
                // 하나는 켜져 있어야 한다. 모두 켜면 적지 않는다(기본값)
                if (next.Count == 0) continue;
                Change(json =>
                {
                    if (next.Count == UiSystems.Length) json.Remove("ui");
                    else json["ui"] = next;
                });
            }
        }
    }
}
