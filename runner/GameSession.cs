using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;

namespace Qaplay.Runner
{
    /// <summary>게임과 주고받는 길. 실제로는 AgentClient(소켓)이고, 자체 검사는 메모리 안의 가짜 게임을 끼운다.</summary>
    interface IAgentChannel : IDisposable
    {
        /// <summary>hello의 결과: 앱, 플랫폼, 화면 크기 등.</summary>
        Dictionary<string, object> Info { get; }

        /// <summary>게임에서 난 C# 예외(메시지와 스택). 받은 순서대로 쌓인다. 읽은 쪽이 비운다.</summary>
        List<string> Exceptions { get; }

        /// <summary>요청 하나를 보내고 응답을 기다린다. 게임을 잃으면 AgentLostException.</summary>
        Dictionary<string, object> Request(string cmd, Dictionary<string, object> args);

        /// <summary>RuleRunner와 RuleChecker에 넘기는 AgentCall.</summary>
        IEnumerator Call(string cmd, Dictionary<string, object> args, Action<Dictionary<string, object>> onResponse);
    }

    /// <summary>게임을 잃은 뒤에 정리한 것.</summary>
    sealed class LostGame
    {
        /// <summary>실패의 종류(크래시, 프리징, 멈춤 등). 붙기만 한 게임의 끊김은 멈춤으로 가른다.</summary>
        public string kind;
        /// <summary>무슨 일이었는지.</summary>
        public string what;
        /// <summary>복구에서 덧붙일 말("; log saved to ...; the game was restarted"). 복구하지 않았으면 "".</summary>
        public string note = "";
        /// <summary>남긴 게임 로그의 경로. 없으면 null.</summary>
        public string log;
        /// <summary>게임을 다시 띄웠다(처음 상태다).</summary>
        public bool restarted;
    }

    /// <summary>
    /// 게임 하나와의 세션: 게임이 도는 곳(대상), 지금의 연결, 잃었을 때의 복구. 명령의 값에서 만드는 곳은 From 하나다.
    /// 규칙 실행(run, bugs verify)과 탐색이 함께 쓴다.
    /// </summary>
    sealed class GameSession : IDisposable
    {
        public readonly GameTarget Target;
        /// <summary>게임과 잇는 방법. 검사용 세션에는 없다(null).</summary>
        public readonly GameLink Link;
        readonly Func<IAgentChannel> m_Open;
        IAgentChannel m_Client;

        public GameSession(GameTarget target, GameLink link, Func<IAgentChannel> open)
        {
            Target = target;
            Link = link;
            m_Open = open;
        }

        /// <summary>명령의 값(명령줄과 프로젝트 설정)에서 대상과 잇는 방법을 고른다. 띄우거나 붙지는 않는다.</summary>
        public static GameSession From(Args args)
        {
            GameLink link = GameLink.From(args);
            GameTarget target = null;
            // 띄운 게임의 에이전트가 답하는지는 그 대상을 거쳐 붙어 본다
            target = GameTarget.From(args, link, () => Open(args, link, target, true));
            return new GameSession(target, link, () => Open(args, link, target, false));
        }

        /// <summary>게임에 붙기만 한다(띄우지 않는다): dump, check 같은 한 번의 명령.</summary>
        public static AgentClient Attach(Args args)
        {
            GameLink link = GameLink.From(args);
            return Open(args, link, GameTarget.From(args, link, null), false);
        }

        public static int LaunchMs(Args args) => args.Int("launch-seconds", Defaults.LaunchSeconds) * 1000;

        /// <summary>
        /// 누가 접속을 거는지는 GameLink가 정하고(러너가 게임에, 또는 게임이 러너에), 이어진 뒤는 같다.
        /// probing: 띄운 게임이 답하는지 되풀이해 보는 중이다. 게임이 접속해 오기를 오래 기다리지 않는다(그 사이에 게임이 끝났는지 봐야 한다).
        /// </summary>
        static AgentClient Open(Args args, GameLink link, GameTarget target, bool probing) =>
            new AgentClient(link.Open(target, probing ? 1000 : LaunchMs(args)), args.Int("freeze-seconds", Defaults.FreezeSeconds) * 1000);

        public bool CanLaunch => Target.CanLaunch;

        public void Launch() => Target.Launch();

        /// <summary>지금의 연결. 없거나 잃었으면 붙는다. 닿지 못하면 IOException.</summary>
        public IAgentChannel Client => m_Client ??= m_Open();

        /// <summary>연결을 놓는다. 다음 Client에서 다시 붙는다.</summary>
        public void Drop()
        {
            m_Client?.Dispose();
            m_Client = null;
        }

        /// <summary>게임을 끝내고 새로 띄운다: 처음 상태에서 시작한다.</summary>
        public void Restart()
        {
            Drop();
            Target.Stop(null, false);
            Target.Launch();
        }

        /// <summary>
        /// 게임을 잃었다(크래시, 프리징, 끊김). 연결을 놓고 종류를 가른다. 러너가 띄운 게임이고 실행을 멈출 일이 아니면
        /// 로그를 챙기고(logName이 종류를 받아 이름을 정한다. null이면 남기지 않는다) 다시 띄운다.
        /// </summary>
        public LostGame Lost(AgentLostException e, Func<string, string> logName)
        {
            Drop();
            var lost = new LostGame { what = e.Message };
            lost.kind = Failure.Settle(e.Kind, Target, ref lost.what);
            if (Failure.Interrupts(lost.kind) || !Target.CanLaunch) return lost;
            try
            {
                lost.log = Target.Stop(logName?.Invoke(lost.kind), Failure.Died(lost.kind));
                if (Target.ExitNote != null) lost.note += "; " + Target.ExitNote;
                if (lost.log != null) lost.note += "; log saved to " + lost.log;
                Target.Launch();
                lost.note += "; the game was restarted";
                lost.restarted = true;
            }
            catch (Exception x) when (x is IOException || x is SocketException || x is UsageException)
            {
                lost.note += "; could not restart the game: " + x.Message;
            }
            return lost;
        }

        /// <summary>연결을 놓고 게임을 끝낸다. saveLogAs가 있으면 게임의 로그를 남기고 그 경로를 돌려준다.</summary>
        public string Stop(string saveLogAs = null)
        {
            Drop();
            return Target.Stop(saveLogAs, false);
        }

        public void Dispose() => Stop();
    }
}
