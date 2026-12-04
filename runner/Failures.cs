using System;

namespace Qaplay.Runner
{
    /// <summary>
    /// 버그임이 분명한 실패의 종류마다 한 줄인 표. 종류의 이름으로 갈리는 판단은 이 파일에만 있다:
    /// 종류를 더하면 줄 하나를 더한다. 표에 없는 실패 코드(요소를 찾지 못함 등)는 버그로 올리지 않고, 다시 돌려 본다.
    /// </summary>
    sealed class Failure
    {
        public const string Exception = "exception", Crash = "crash", Freeze = "freeze";

        static readonly Failure[] Table =
        {
            //          종류       심각도      연결을 잃는가  제목의 앞말
            new Failure(Exception, "major",    false,         null),
            new Failure(Crash,     "critical", true,          "Crash"),
            new Failure(Freeze,    "critical", true,          "Freeze"),
        };

        public readonly string Kind;
        /// <summary>버그 리포트에 초안으로 채우는 심각도.</summary>
        public readonly string Severity;
        /// <summary>게임과의 연결을 잃는 종류다. 아니면 게임이 알린 글(예외의 내용)이 증거이고, 같은 버그인지도 그 글로 가린다.</summary>
        public readonly bool Lost;
        readonly string m_Title;

        Failure(string kind, string severity, bool lost, string title)
        {
            Kind = kind;
            Severity = severity;
            Lost = lost;
            m_Title = title;
        }

        /// <summary>표의 그 줄. 표에 없는 코드면 null.</summary>
        public static Failure Of(string kind) => Array.Find(Table, f => f.Kind == kind);

        /// <summary>버그임이 분명하다: 버그 리포트로 바로 올리고, 가끔만 나더라도 다시 돌려서 덮지 않는다.</summary>
        public static bool IsBug(string kind) => Of(kind) != null;

        /// <summary>연결을 잃는 종류인가(크래시, 프리징).</summary>
        public static bool IsLost(string kind) => Of(kind)?.Lost == true;

        /// <summary>게임이 알린 글이 증거인 종류인가(예외).</summary>
        public static bool HasEvidence(string kind) => Of(kind)?.Lost == false;

        /// <summary>프로세스가 죽은 종류인가. 죽은 것이면 정리할 때 크래시 덤프를 챙긴다.</summary>
        public static bool Died(string kind) => kind == Crash;

        /// <summary>새 버그의 제목.</summary>
        public string Title(string ruleName, string evidence) => Lost ? m_Title + " while running " + ruleName : evidence.Split('\n')[0].Trim();

        /// <summary>
        /// 응답이 없어 프리징으로 보였어도 프로세스가 죽어 있으면 크래시다. 다시 가른 종류를 돌려주고 설명을 고친다.
        /// 러너가 띄운 게임에서만 부른다(붙기만 한 게임의 프로세스는 볼 수 없다).
        /// </summary>
        public static string Settle(string kind, GameTarget target, ref string note)
        {
            if (kind != Freeze || !target.LooksCrashed()) return kind;
            note = "the game crashed (it stopped responding first: " + note + ")";
            return Crash;
        }
    }

    /// <summary>옵션의 기본값. 값을 읽는 곳, 사용법, settings가 보여 주는 곳이 같은 상수를 쓴다.</summary>
    static class Defaults
    {
        public const int Retries = 1, LaunchSeconds = 60, FreezeSeconds = 10, MeasureSeconds = 5;
        public const string Artifacts = "qaplay-artifacts", ConnectFrom = "runner", Platform = "android";
    }
}
