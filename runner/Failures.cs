using System;
using System.IO;
using System.Threading;

namespace Qaplay.Runner
{
    /// <summary>
    /// 다시 돌리지 않는 실패의 종류마다 한 줄인 표. 종류의 이름으로 갈리는 판단은 이 파일에만 있다:
    /// 종류를 더하면 줄 하나를 더한다. 표에 없는 실패 코드(요소를 찾지 못함 등)는 버그로 올리지 않고, 다시 돌려 본다.
    /// </summary>
    sealed class Failure
    {
        public const string Exception = "exception", Crash = "crash", Freeze = "freeze", Stopped = "stopped", Cancelled = "cancelled";

        static readonly Failure[] Table =
        {
            //          종류       버그인가  심각도      연결을 잃는가  제목의 앞말
            new Failure(Exception, true,    "major",    false,         null),
            new Failure(Crash,     true,    "critical", true,          "Crash"),
            new Failure(Freeze,    true,    "critical", true,          "Freeze"),
            // 러너가 띄우지 않고 붙기만 한 게임(에디터의 Play 등)의 연결이 닫혔다: 사람이 멈췄을 수 있어 버그로 보지 않는다
            new Failure(Stopped,   false,   null,       true,          null),
            // 사람이 실행을 멈췄다(에디터의 멈추기, Ctrl+C)
            new Failure(Cancelled, false,   null,       true,          null),
        };

        public readonly string Kind;
        /// <summary>버그임이 분명하다: 버그 리포트로 바로 올린다.</summary>
        public readonly bool Bug;
        /// <summary>버그 리포트에 초안으로 채우는 심각도.</summary>
        public readonly string Severity;
        /// <summary>게임과의 연결을 잃는 종류다. 아니면 게임이 알린 글(예외의 내용)이 증거이고, 같은 버그인지도 그 글로 가린다.</summary>
        public readonly bool Lost;
        readonly string m_Title;

        Failure(string kind, bool bug, string severity, bool lost, string title)
        {
            Kind = kind;
            Bug = bug;
            Severity = severity;
            Lost = lost;
            m_Title = title;
        }

        /// <summary>표의 그 줄. 표에 없는 코드면 null.</summary>
        public static Failure Of(string kind) => Array.Find(Table, f => f.Kind == kind);

        /// <summary>버그임이 분명하다: 버그 리포트로 바로 올리고, 가끔만 나더라도 다시 돌려서 덮지 않는다.</summary>
        public static bool IsBug(string kind) => Of(kind)?.Bug == true;

        /// <summary>실패하면 다시 돌려 볼 종류인가. 표에 있는 종류는 다시 돌리지 않는다.</summary>
        public static bool Reruns(string kind) => Of(kind) == null;

        /// <summary>실행이 끝까지 가지 못한 종류인가(게임이 멈춤, 사람이 멈춤). 그 규칙의 결과는 남기지 않는다.</summary>
        public static bool Interrupts(string kind) => kind == Stopped || kind == Cancelled;

        /// <summary>연결을 잃는 버그인가(크래시, 프리징).</summary>
        public static bool IsLost(string kind) => Of(kind) is { Bug: true, Lost: true };

        /// <summary>게임이 알린 글이 증거인 종류인가(예외).</summary>
        public static bool HasEvidence(string kind) => Of(kind)?.Lost == false;

        /// <summary>프로세스가 죽은 종류인가. 죽은 것이면 정리할 때 크래시 덤프를 챙긴다.</summary>
        public static bool Died(string kind) => kind == Crash;

        /// <summary>새 버그의 제목.</summary>
        public string Title(string ruleName, string evidence) => Lost ? m_Title + " while running " + ruleName : evidence.Split('\n')[0].Trim();

        /// <summary>
        /// 연결을 잃은 종류를 다시 가른다. 러너가 띄운 게임이면 응답이 없어 프리징으로 보였어도 프로세스가 죽어 있으면 크래시다.
        /// 붙기만 한 게임은 프로세스를 볼 수 없다: 연결이 닫힌 것은 사람이 멈춘 것(Play를 끔)일 수 있어 stopped로 둔다.
        /// 다시 가른 종류를 돌려주고 설명을 고친다.
        /// </summary>
        public static string Settle(string kind, GameTarget target, ref string note)
        {
            if (!target.CanLaunch)
            {
                if (kind != Crash) return kind;
                note = "the connection to the game closed: it was stopped (Play was turned off) or it crashed. The runner did not start it, so it cannot "
                       + "tell which and does not report a bug (give --app or --package to have crashes told apart): " + note;
                return Stopped;
            }
            if (kind != Freeze || !target.LooksCrashed()) return kind;
            note = "the game crashed (it stopped responding first: " + note + ")";
            return Crash;
        }
    }

    /// <summary>
    /// 사람이 실행을 멈추라고 했는지. Ctrl+C, 또는 --stop-on-input이면 표준 입력의 "stop" 한 줄(에디터의 멈추기)로 멈춘다.
    /// 게임을 기다리는 곳(AgentClient)과 규칙 사이(RuleRun, Explore)가 이것을 본다.
    /// </summary>
    static class RunStop
    {
        static volatile string s_Reason;

        /// <summary>멈춘 까닭. 멈추라고 하지 않았으면 null.</summary>
        public static string Reason => s_Reason;
        public static bool Requested => s_Reason != null;

        public static void Request(string reason)
        {
            if (s_Reason == null) s_Reason = reason;
        }

        /// <summary>멈추라는 말을 듣기 시작한다. 실행하는 명령(run, explore)만 부른다.</summary>
        public static void Listen(bool fromInput)
        {
            Console.CancelKeyPress += (_, e) =>
            {
                if (Requested) return; // 두 번째 Ctrl+C는 바로 끝낸다
                e.Cancel = true;
                Request("stopped with Ctrl+C");
                Console.Error.WriteLine("qaplay: stopping (press Ctrl+C again to quit at once)");
            };
            if (!fromInput) return;
            new Thread(() =>
            {
                try
                {
                    string line;
                    while ((line = Console.In.ReadLine()) != null)
                        if (line.Trim() == "stop")
                        {
                            Request("stopped from the editor");
                            return;
                        }
                }
                catch (IOException)
                {
                    // 입력이 닫혔다
                }
            }) { IsBackground = true, Name = "stop-on-input" }.Start();
        }
    }

    /// <summary>옵션의 기본값과 러너의 버전. 값을 읽는 곳, 사용법, settings가 보여 주는 곳이 같은 상수를 쓴다.</summary>
    static class Defaults
    {
        // 설정 파일에도 있는 값의 기본은 SettingsSchema에 있다(에디터와 같이 쓴다)
        public static readonly int Retries = SettingsSchema.Run["retries"].Default, LaunchSeconds = SettingsSchema.Run["launchSeconds"].Default,
            FreezeSeconds = SettingsSchema.Run["freezeSeconds"].Default;
        public static readonly string ConnectFrom = SettingsSchema.ConnectFrom[0];
        public const int MeasureSeconds = 5;
        public const string Artifacts = "qaplay-artifacts", Platform = "android";
        /// <summary>게임 안의 에이전트가 기다리는 포트.</summary>
        public const int AgentPort = SettingsSchema.AgentPort;

        /// <summary>이 러너의 버전(qaplay.csproj의 Version). Unity 패키지의 버전과 같은 것이 함께 배포된다.</summary>
        public static string Version
        {
            get
            {
                // "0.1.0+커밋" 모양으로 들어 있다. 버전만 쓴다
                string full = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(Defaults).Assembly)?.InformationalVersion ?? "0.0.0";
                return full.Split('+')[0];
            }
        }
    }
}
