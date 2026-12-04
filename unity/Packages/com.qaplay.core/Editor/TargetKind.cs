using System;
using UnityEditor.Build;
using static Qaplay.Editor.QaplayUi;

namespace Qaplay.Editor
{
    /// <summary>
    /// 실행 대상의 종류(editor, pc, android, ios)마다 화면에 보이는 말과 Unity의 빌드 대상. 화면에서 종류의 이름으로 가르는 곳은 여기뿐이다.
    /// 이름의 목록은 러너와 같이 쓰는 SettingsSchema.TargetKinds이고 순서도 같다(에디터 검사가 본다). 러너 쪽의 짝은 runner/Platform.cs다.
    /// </summary>
    public sealed class TargetKind
    {
        public static readonly TargetKind Editor = new TargetKind("editor", NamedBuildTarget.Standalone, ("Editor (Play)", "에디터(Play)"),
            ("The runner attaches to the game you start with Play in this editor.", "러너가 이 에디터에서 Play로 띄운 게임에 붙습니다."));

        public static readonly TargetKind Pc = new TargetKind("pc", NamedBuildTarget.Standalone, ("PC build", "PC 빌드"),
            ("The runner starts this build, and starts it again after a crash or a freeze.", "러너가 이 빌드를 띄우고, 죽거나 멈추면 다시 띄웁니다."));

        public static readonly TargetKind Android = new TargetKind("android", NamedBuildTarget.Android, ("Android", "Android"),
            ("The runner installs nothing: install the QA build first. It starts the app, and starts it again after a crash or a freeze.",
                "러너는 설치하지 않습니다: QA 빌드를 먼저 설치하세요. 러너가 앱을 띄우고, 죽거나 멈추면 다시 띄웁니다."))
        {
            m_App = ("App's package name", "앱의 패키지 이름"),
            m_Ask = ("Give the app's package name.", "앱의 패키지 이름을 적으세요."),
            m_NotReady = (" (unlock it and allow USB debugging)", " (기기의 잠금을 풀고 USB 디버깅을 허용하세요)"),
            m_NoDevice = ("No device is connected. Connect one with USB debugging on, or start the emulator.", "연결된 기기가 없습니다. USB 디버깅을 켠 기기를 연결하거나 에뮬레이터를 띄우세요."),
        };

        public static readonly TargetKind Ios = new TargetKind("ios", NamedBuildTarget.iOS, ("iOS", "iOS"),
            ("Needs a Mac with Xcode 16 or later and iproxy (brew install libimobiledevice), and a device with iOS 17 or later connected by cable. "
             + "The runner installs nothing: install the QA build first (Xcode). It starts the app, and starts it again after a crash or a freeze. "
             + "A permission prompt of iOS cannot be answered by the runner: answer it once by hand.",
                "Xcode 16 이상과 iproxy(brew install libimobiledevice)가 있는 Mac, 케이블로 연결한 iOS 17 이상의 기기가 필요합니다. "
                + "러너는 설치하지 않습니다: QA 빌드를 먼저 설치하세요(Xcode). 러너가 앱을 띄우고, 죽거나 멈추면 다시 띄웁니다. "
                + "iOS가 띄우는 권한 창은 러너가 누를 수 없습니다: 처음 한 번 직접 눌러 두세요."))
        {
            m_App = ("App's bundle ID", "앱의 번들 ID"),
            m_Ask = ("Give the app's bundle ID.", "앱의 번들 ID를 적으세요."),
            m_NotReady = (" (unlock it and trust this Mac)", " (기기의 잠금을 풀고 이 Mac을 신뢰하세요)"),
            m_NoDevice = ("No device is connected. Connect one with a cable, unlock it and trust this Mac.", "연결된 기기가 없습니다. 케이블로 연결하고, 잠금을 풀고, 이 Mac을 신뢰하세요."),
        };

        public static readonly TargetKind[] All = { Editor, Pc, Android, Ios };

        /// <summary>설정의 target.kind로 찾는다. 적지 않았거나 모르는 이름이면 에디터.</summary>
        public static TargetKind Of(string name) => Array.Find(All, kind => kind.Name == name) ?? Editor;

        public readonly string Name;
        /// <summary>QA 빌드를 켜고 끄는 Unity의 빌드 대상.</summary>
        public readonly NamedBuildTarget Build;
        readonly (string en, string ko) m_Label, m_Hint;
        (string en, string ko) m_App, m_Ask, m_NotReady, m_NoDevice;

        TargetKind(string name, NamedBuildTarget build, (string, string) label, (string, string) hint)
        {
            Name = name;
            Build = build;
            m_Label = label;
            m_Hint = hint;
        }

        public string Label => L(m_Label.en, m_Label.ko);
        public string Hint => L(m_Hint.en, m_Hint.ko);

        /// <summary>기기 위의 앱이다(Android, iOS): 앱의 이름과 기기를 고른다.</summary>
        public bool IsDevice => m_App.en != null;
        /// <summary>앱의 이름 칸의 이름.</summary>
        public string App => L(m_App.en, m_App.ko);
        /// <summary>앱의 이름을 적으라는 말.</summary>
        public string Ask => L(m_Ask.en, m_Ask.ko);
        /// <summary>쓸 수 없는 기기 뒤에 붙이는, 무엇을 하면 되는지.</summary>
        public string NotReady => L(m_NotReady.en, m_NotReady.ko);
        public string NoDevice => L(m_NoDevice.en, m_NoDevice.ko);
    }
}
