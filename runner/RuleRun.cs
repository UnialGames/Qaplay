using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;

namespace Qaplay.Runner
{
    /// <summary>
    /// 규칙 파일 하나를 (다시 돌리기까지) 돌린다: 읽기, 시도마다 게임 다루기, 예외 모으기, 실패한 화면 찍기, 게임을 잃으면 복구.
    /// 세션, 버그 저장소, 배치 예외를 받는다. run과 bugs verify가 Program.Execute를 거쳐 쓴다.
    /// </summary>
    sealed class RuleRun
    {
        readonly GameSession m_Session;
        readonly BugStore m_Bugs;
        readonly LayoutExceptions m_Exceptions;
        readonly DeviceMeter m_Device;
        readonly Dictionary<string, object> m_Hello;
        readonly int m_Retries;
        readonly string m_Artifacts;
        readonly bool m_Screens;

        /// <param name="bugs">버그임이 분명한 실패를 올릴 곳. 없으면 올리지 않는다.</param>
        /// <param name="hello">처음 붙었을 때 게임이 알린 것(버그 리포트에 적는다).</param>
        /// <param name="screens">실패한 화면을 찍어 둔다(실행 리포트에 들어간다).</param>
        public RuleRun(GameSession session, BugStore bugs, LayoutExceptions exceptions, DeviceMeter device, Dictionary<string, object> hello,
                       int retries, string artifacts, bool screens)
        {
            m_Session = session;
            m_Bugs = bugs;
            m_Exceptions = exceptions;
            m_Device = device;
            m_Hello = hello;
            m_Retries = retries;
            m_Artifacts = artifacts;
            m_Screens = screens;
        }

        public Outcome Run(string file)
        {
            var outcome = new Outcome { file = file };
            var watch = Stopwatch.StartNew();
            try
            {
                outcome.rule = RuleReader.Read(File.ReadAllText(file));
            }
            catch (FormatException e)
            {
                // 문법이 틀린 규칙은 한 줄도 실행하지 않고, 다시 돌리지도 않는다
                outcome.Fail("syntax_error", e.Message);
            }
            if (outcome.rule != null) outcome.RunWithRetries(m_Retries, attempt => Try(outcome, attempt));
            outcome.seconds = watch.Elapsed.TotalSeconds;
            return outcome;
        }

        /// <summary>버그임이 분명한 실패(예외, 크래시, 프리징)를 버그 리포트로 올린다. 올렸거나 모았으면 그 한 줄, 아니면 null.</summary>
        public string Register(Outcome outcome) => m_Bugs?.RecordAuto(outcome, m_Hello);

        RuleResult Try(Outcome outcome, int attempt)
        {
            try
            {
                // 다시 돌릴 때는 게임을 새로 띄워 처음 상태에서 시작한다
                if (attempt > 0 && m_Session.CanLaunch) m_Session.Restart();
                IAgentChannel client = m_Session.Client; // 앞에서 연결을 잃었으면 다시 붙는다
                client.Exceptions.Clear();
                RuleResult result = Attempt(outcome.rule, client, out outcome.ignored);
                if (result.memory != null) outcome.SaveMemory(result, m_Artifacts);
                outcome.frames = result.frames;
                outcome.device = result.device;
                // 아무 값도 읽지 않는 요청을 하나 보내, 그 앞에 게임이 보낸 이벤트를 모두 받아 낸다
                client.Request("get", new Dictionary<string, object> { ["keys"] = new List<string>() });
                if (client.Exceptions.Count > 0)
                {
                    outcome.evidence = client.Exceptions[0];
                    result = new RuleResult
                    {
                        code = Failure.Exception,
                        message = string.Join("\n", client.Exceptions) + (result.passed ? "" : "\nalso: " + result),
                    };
                }
                // 실패한 그 화면을 남긴다. 다시 돌려 통과해도(불안정) 실패했던 시도의 화면이 남는다
                if (!result.passed && m_Screens) outcome.screenshot = Screenshot(client) ?? outcome.screenshot;
                return result;
            }
            catch (AgentLostException e)
            {
                // 크래시나 프리징: 이 연결은 끝났다. 띄운 게임이면 로그를 챙기고 다시 띄운다
                string stem = Path.GetFileNameWithoutExtension(outcome.file);
                LostGame lost = m_Session.Lost(e, kind => stem + "." + kind + ".log");
                if (m_Session.CanLaunch && !Failure.Interrupts(lost.kind)) outcome.logPath = lost.log;
                return new RuleResult { code = lost.kind, message = lost.what + lost.note };
            }
            catch (Exception e) when (e is IOException || e is SocketException || e is FormatException)
            {
                m_Session.Drop();
                return new RuleResult { code = "not_connected", message = e.Message };
            }
        }

        // 지금 화면을 PNG로. 그리지 않는 게임(배치 모드)이나 이 명령을 모르는 에이전트면 null
        static byte[] Screenshot(IAgentChannel client)
        {
            Dictionary<string, object> response = client.Request("screenshot", null);
            if (!true.Equals(response["ok"])) return null;
            return ((Dictionary<string, object>)response["result"])["png"] is string png ? Convert.FromBase64String(png) : null;
        }

        RuleResult Attempt(Rule rule, IAgentChannel client, out int ignored)
        {
            RuleResult result = null;
            int skipped = 0;
            AgentCall call = (cmd, a, onResponse) =>
            {
                // device는 에이전트의 명령이 아니다. OS에서 읽어야 하는 값이라 러너가 답한다
                if (cmd == "device") return m_Device.Call(a, onResponse);
                // 배치 검사의 결과에서 예외로 등록된 문제를 뺀 뒤에 판정하게 한다
                if (cmd == "layout")
                    return client.Call(cmd, a, response =>
                    {
                        if (true.Equals(response["ok"])) skipped += m_Exceptions.Filter((Dictionary<string, object>)response["result"]);
                        onResponse(response);
                    });
                return client.Call(cmd, a, onResponse);
            };
            IEnumerator run = RuleRunner.Run(rule, call, r => result = r);
            while (run.MoveNext()) { }
            ignored = skipped;
            return result;
        }
    }
}
