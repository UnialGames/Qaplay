using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using UnityEditor;
using UnityEngine;
using static Qaplay.Editor.QaplayUi;

namespace Qaplay.Editor
{
    // 설정 화면 "1. 게임과 실행"의 "UI 시스템"(설정의 ui)과 "연결 방향"(설정의 connect) 부분.
    // 게임 안의 에이전트가 읽는다(에디터의 Play는 바로, QA 빌드는 빌드할 때 넣는다). 연결 방향은 러너도 읽는다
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

        // ---- 연결 방향 ----

        static List<string> s_Addresses;
        string m_TokenProblem;

        // 이 PC가 네트워크에서 쓰는 주소들(게임이 찾아올 주소를 고를 때 보여 준다)
        static List<string> Addresses()
        {
            if (s_Addresses != null) return s_Addresses;
            s_Addresses = new List<string>();
            foreach (NetworkInterface network in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (network.OperationalStatus != OperationalStatus.Up || network.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (UnicastIPAddressInformation address in network.GetIPProperties().UnicastAddresses)
                    if (address.Address.AddressFamily == AddressFamily.InterNetwork) s_Addresses.Add(address.Address.ToString());
            }
            return s_Addresses;
        }

        void DrawConnection()
        {
            Title(L("Connection", "연결 방향"));
            Hint(L("Who connects to whom. Keep the first for the editor, PC builds and devices on a USB cable. "
                   + "Pick the second for devices this PC cannot reach over USB (remote devices, device clouds): the game then connects to the runner on this PC. "
                   + "A QA build gets this when it is built: build again after a change.",
                "누가 접속을 거는지입니다. 에디터, PC 빌드, USB로 이은 기기는 첫째로 둡니다. "
                + "USB로 닿지 못하는 기기(원격 기기, 클라우드 기기)는 둘째를 고릅니다: 그러면 게임이 이 PC의 러너에 접속합니다. "
                + "QA 빌드에는 빌드할 때 들어가므로 바꾼 뒤 다시 빌드합니다."));
            Dictionary<string, object> connect = Part(m_Settings, "connect");
            int was = Mathf.Max(0, System.Array.IndexOf(SettingsSchema.ConnectFrom, Text(connect, "from")));
            int now = EditorGUILayout.Popup(L("Direction", "방향"), was, new[]
            {
                L("The runner connects to the game (default)", "러너가 게임에 접속 (기본)"),
                L("The game connects to the runner", "게임이 러너에 접속"),
            });
            if (now != was)
                Change(json =>
                {
                    // 기본값은 적지 않는다. 적어 둔 주소와 포트는 다시 고를 때를 위해 둔다
                    Dictionary<string, object> section = Section(json, "connect");
                    if (now > 0) section["from"] = SettingsSchema.ConnectFrom[now];
                    else section.Remove("from");
                    if (section.Count == 0) json.Remove("connect");
                });
            if (was == 0) return;

            string host = Text(connect, "host").Length == 0 ? "127.0.0.1" : Text(connect, "host");
            string hostNow = EditorGUILayout.DelayedTextField(L("Address of this PC", "이 PC의 주소"), host).Trim();
            if (hostNow != host && hostNow.Length > 0) Change(json => Section(json, "connect")["host"] = hostNow);
            Hint(L("The address the game uses to reach this PC. 127.0.0.1 is a game on this PC (the editor, a PC build). The Android emulator reaches this PC at 10.0.2.2. "
                   + "Addresses of this PC on the network: ",
                     "게임이 이 PC를 찾아오는 주소입니다. 127.0.0.1은 이 PC 안의 게임(에디터, PC 빌드)입니다. Android 에뮬레이터는 10.0.2.2로 이 PC에 닿습니다. "
                     + "네트워크에서 이 PC의 주소: ")
                 + (Addresses().Count == 0 ? L("(none found)", "(찾지 못함)") : string.Join(", ", Addresses())));
            int port = Number(connect, "port", SettingsSchema.ConnectPort.Default);
            int portNow = SettingsSchema.ConnectPort.Clamp(EditorGUILayout.DelayedIntField(new GUIContent(L("Port", "포트"),
                L("The port the runner waits on. Change it only when another program uses it.", "러너가 기다리는 포트입니다. 다른 프로그램이 쓸 때만 바꿉니다.")), port));
            if (portNow != port) Change(json => Section(json, "connect")["port"] = portNow);

            // 토큰: 이 PC의 사용자 폴더에 둔다(설정 파일에는 넣지 않는다). 러너가 만든다
            bool token = AgentSettings.LocalToken() != null;
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(L("Token", "토큰"), token ? L("On this PC", "이 PC에 있음") : L("None", "없음"));
                using (new EditorGUI.DisabledScope(QaplayRunner.Find() == null))
                    if (GUILayout.Button(token ? L("Make a new one", "새로 만들기") : L("Make a token", "토큰 만들기"), GUILayout.Width(140))
                        && (!token || EditorUtility.DisplayDialog("qaplay",
                            L("QA builds made with the current token are turned away until they are built again. Make a new token?",
                                "지금 토큰으로 만든 QA 빌드는 다시 빌드할 때까지 접속하지 못합니다. 새로 만들까요?"), L("Make", "만들기"), L("Cancel", "취소"))))
                    {
                        QaplayRunner.Result result = Call(L("Making a token...", "토큰을 만드는 중..."), "token", "new");
                        m_TokenProblem = result.code == 0 ? null : L("The token could not be made: ", "토큰을 만들지 못했습니다: ") + result.error;
                    }
            }
            if (m_TokenProblem != null) EditorGUILayout.HelpBox(m_TokenProblem, MessageType.Warning);
            Hint(token
                ? L("Devices on the network can connect: the runner lets in only a game that shows this token. It is kept in your user folder ("
                    + AgentSettings.TokenFile + ") and goes into a QA build when it is built, never into the settings file. "
                    + "Another PC or CI that builds or runs uses the same token through the environment variable QAPLAY_TOKEN. "
                    + "The first time, Windows may ask whether the runner may accept connections: allow it.",
                    "네트워크의 기기가 접속할 수 있습니다: 러너는 이 토큰을 내보이는 게임만 들입니다. 토큰은 사용자 폴더("
                    + AgentSettings.TokenFile + ")에 있고 QA 빌드에는 빌드할 때 들어갑니다. 설정 파일에는 들어가지 않습니다. "
                    + "빌드하거나 실행하는 다른 PC와 CI는 같은 토큰을 환경 변수 QAPLAY_TOKEN으로 씁니다. "
                    + "처음 실행할 때 Windows가 러너의 접속 허용을 물으면 허용합니다.")
                : L("Without a token the runner lets in only a game on this PC (the editor, a PC build). Make one to let devices on the network connect.",
                    "토큰이 없으면 러너는 이 PC 안의 게임(에디터, PC 빌드)만 들입니다. 네트워크의 기기가 접속하게 하려면 토큰을 만듭니다."));
        }
    }
}
