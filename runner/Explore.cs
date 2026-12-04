using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Qaplay
{
    // UiNode는 Unity 패키지와 같은 파일이고, 그 안의 owner가 이 이름을 쓴다. 러너에는 어댑터가 없다
    public interface IUiAdapter
    {
    }
}

namespace Qaplay.Runner
{
    /// <summary>
    /// 다음에 누를 요소를 고르는 방법(전략): 무작위(random), 덜 눌러 본 것 먼저(guided). 설정의 explore.strategy나 --strategy로 고른다.
    /// 새 방법은 이것을 하나 더 만들어 ExploreStrategies에 넣는다.
    /// </summary>
    interface IExploreStrategy
    {
        string Name { get; }

        /// <summary>게임이 처음 상태로 돌아갔다. 다음 Pick은 앞의 탭에서 이어진 화면이 아니다.</summary>
        void Begin();

        /// <summary>
        /// 지금 화면에서 누를 수 있는 것들(규칙 파일의 tapOn 줄) 가운데 하나의 번호.
        /// screen은 그 화면이 어느 화면인지 가리는 값이다(누를 수 있는 요소가 같으면 같은 화면).
        /// </summary>
        int Pick(string screen, IReadOnlyList<string> candidates);

        /// <summary>고른 것이 실제로 눌렸다. 가려져서 눌리지 않은 것은 알리지 않는다: 눌러 본 것으로 세면 안 된다.</summary>
        void Tapped(string screen, string line);
    }

    /// <summary>아무것이나 누른다. 같은 시드와 같은 화면이면 같은 것을 고른다.</summary>
    sealed class RandomStrategy : IExploreStrategy
    {
        readonly Random m_Random;

        public RandomStrategy(int seed)
        {
            m_Random = new Random(seed);
        }

        public string Name => "random";

        public void Begin()
        {
        }

        public int Pick(string screen, IReadOnlyList<string> candidates) => m_Random.Next(candidates.Count);

        public void Tapped(string screen, string line)
        {
        }
    }

    /// <summary>
    /// 덜 눌러 본 것을 먼저 누른다. 차례로 본다: 어느 화면에서든 그 요소를 누른 횟수가 적은 것, 이 화면에서 누른 횟수가 적은 것,
    /// 눌렀을 때 가는 화면을 덜 가 본 것(어디로 가는지 아직 모르는 것이 가장 먼저). 그래도 같으면 무작위다.
    /// 무작위와 달리, 한 번도 눌러 보지 않은 요소가 화면에 있으면 그것부터 누른다.
    /// </summary>
    sealed class GuidedStrategy : IExploreStrategy
    {
        readonly Random m_Random;
        // 요소를 누른 횟수(어느 화면에서든). 그 아래는 열쇠가 "화면 + 요소": 그 화면에서 그 요소를 누른 횟수와, 누른 뒤에 간 화면
        readonly Dictionary<string, int> m_Everywhere = new Dictionary<string, int>();
        readonly Dictionary<string, int> m_Taps = new Dictionary<string, int>();
        readonly Dictionary<string, string> m_Leads = new Dictionary<string, string>();
        readonly Dictionary<string, int> m_Visits = new Dictionary<string, int>();
        string m_Last;

        public GuidedStrategy(int seed)
        {
            m_Random = new Random(seed);
        }

        public string Name => "guided";

        public void Begin() => m_Last = null;

        public int Pick(string screen, IReadOnlyList<string> candidates)
        {
            // 앞에서 눌린 것이 이 화면으로 이끌었다. 눌리지 않아 같은 화면에서 다시 고르는 것은 세지 않는다
            if (m_Last != null)
            {
                m_Leads[m_Last] = screen;
                m_Visits[screen] = m_Visits.GetValueOrDefault(screen) + 1;
                m_Last = null;
            }

            var best = new List<int>();
            long least = long.MaxValue;
            for (int n = 0; n < candidates.Count; n++)
            {
                string key = screen + "\n" + candidates[n];
                // 화면이 조금만 달라져도(버튼 하나가 꺼짐) 다른 화면으로 세므로, 화면과 상관없이 센 횟수를 먼저 본다
                long score = m_Everywhere.GetValueOrDefault(candidates[n]) * 1000000000000L + m_Taps.GetValueOrDefault(key) * 1000000L
                             + (m_Leads.TryGetValue(key, out string leads) ? 1 + m_Visits.GetValueOrDefault(leads) : 0);
                if (score < least)
                {
                    least = score;
                    best.Clear();
                }
                if (score == least) best.Add(n);
            }
            return best[m_Random.Next(best.Count)];
        }

        public void Tapped(string screen, string line)
        {
            m_Last = screen + "\n" + line;
            m_Taps[m_Last] = m_Taps.GetValueOrDefault(m_Last) + 1;
            m_Everywhere[line] = m_Everywhere.GetValueOrDefault(line) + 1;
        }
    }

    static class ExploreStrategies
    {
        // 이름과 기본값은 SettingsSchema.ExploreStrategies에 있다(에디터와 같이 쓴다). 이름마다 여기에 구현이 있는지 자체 검사가 본다
        public static IExploreStrategy From(string name, int seed)
        {
            switch (name)
            {
                case "random": return new RandomStrategy(seed);
                case "guided": return new GuidedStrategy(seed);
                default: throw new UsageException("--strategy must be " + string.Join(" or ", SettingsSchema.ExploreStrategies));
            }
        }
    }

    /// <summary>
    /// qaplay explore: 화면의 누를 수 있는 요소를 스스로 눌러 가며 예외, 크래시, 프리징을 찾는다.
    /// 찾으면 처음 상태에서 다시 돌려 재현되는지 확인하고, 없어도 재현되는 탭을 빼서 줄인 뒤, 그 경로를 규칙 파일로 남긴다.
    /// 재현된 것은 버그 리포트로 올린다(qaplay run이 올리는 것과 같은 길).
    /// 처음 상태로 되돌리는 방법: 게임의 reset, 없으면 러너가 게임을 새로 띄운다. 둘 다 안 되면 이어서 누르고 그 사실을 파일에 적는다.
    /// </summary>
    sealed class Explore
    {
        public const string DefaultFolder = "qaplay-explore";
        // 다시 돌릴 때 요소가 나타나기를 기다리는 시간. 찾을 때는 화면을 읽고 바로 눌렀지만, 다시 돌릴 때는 읽지 않고 이어서 누른다
        const int ReplayTapMs = 2000;

        internal sealed class Step
        {
            public string line;
            public UiSelector selector;
        }

        sealed class Finding
        {
            public string kind, name, file, log, note;
            /// <summary>무슨 일인지: 예외는 메시지와 스택, 크래시와 프리징은 러너가 본 것.</summary>
            public string evidence;
            public List<string> begin;
            public List<Step> taps;
            /// <summary>찾았을 때의 탭 수(줄이기 전).</summary>
            public int found;
            /// <summary>탐색을 시작하고 몇 번째 탭에서 찾았는지(눌리지 않은 시도 포함).</summary>
            public int at;
            /// <summary>처음 상태에서 다시 돌려 같은 일이 났는지. 다시 돌리지 않았으면 null.</summary>
            public bool? reproduced;
            public int times = 1;
            public string bug;

            public string First => FirstLine(evidence);
        }

        readonly int m_Steps, m_Depth, m_Seed, m_Replays;
        readonly IExploreStrategy m_Strategy;
        readonly string m_Folder;
        readonly BugStore m_Bugs;
        readonly GameSession m_Session;
        readonly List<Finding> m_Findings = new List<Finding>();
        // 문제를 낸 요소는 다시 누르지 않는다: 같은 것만 되풀이해 찾지 않고 다른 문제를 찾으러 간다
        readonly HashSet<string> m_Avoid = new HashSet<string>();
        // 설정의 explore.avoid: 절대 누르지 않을 요소들(결제, 로그아웃 등). 걸린 요소의 안쪽도 누르지 않는다
        readonly List<UiSelector> m_Never = new List<UiSelector>();
        Dictionary<string, object> m_Hello;
        // 찾는 것이 따로 있을 때(qaplay bugs explore): 종류와 무슨 일인지를 받아 그것인지 답한다. 찾으면 m_Hit에 두고 멈춘다
        readonly Func<string, string, bool> m_Wanted;
        Finding m_Hit;
        // 방금 띄워서 이미 처음 상태인지, 지금까지 몇 번 처음으로 돌아갔는지
        bool m_Fresh;
        int m_Begun, m_Taken;
        string m_Stopped;

        IAgentChannel Client => m_Session.Client;

        /// <param name="session">게임과의 세션. 탐색이 띄우고 끝낸다.</param>
        /// <param name="strategy">다음에 누를 것을 고르는 방법. seed는 게임에도 알린다(같은 시드로 다시 돌리면 같은 것을 누른다).</param>
        /// <param name="bugs">재현된 것을 올릴 곳. 없으면 올리지 않는다.</param>
        /// <param name="wanted">찾는 것이 따로 있을 때(qaplay bugs explore). 없으면 null.</param>
        internal Explore(Args args, ProjectSettings settings, GameSession session, IExploreStrategy strategy, int seed, BugStore bugs, Func<string, string, bool> wanted)
        {
            m_Wanted = wanted;
            m_Session = session;
            m_Strategy = strategy;
            m_Seed = seed;
            m_Bugs = bugs;
            if (settings.Explore?.GetValueOrDefault("avoid") is List<object> never)
                foreach (object entry in never)
                {
                    var map = (Dictionary<string, object>)entry;
                    m_Never.Add(new UiSelector
                    {
                        id = map.GetValueOrDefault("id") as string, name = map.GetValueOrDefault("name") as string,
                        type = map.GetValueOrDefault("type") as string, text = map.GetValueOrDefault("text") as string,
                    });
                }
            m_Steps = args.Int("steps", SettingsSchema.Explore["steps"].Default);
            m_Depth = args.Int("depth", SettingsSchema.Explore["depth"].Default);
            m_Replays = args.Int("replays", SettingsSchema.Explore["replays"].Default);
            if (m_Steps < 1 || m_Depth < 1) throw new UsageException("--steps and --depth must be 1 or greater");
            m_Folder = Path.GetFullPath(args.Get("out", DefaultFolder));
        }

        // 조립: 명령의 값에서 시드, 고르는 방법, 세션, 버그 저장소를 만든다
        static Explore Assemble(Args args, ProjectSettings settings, Func<string, string, bool> wanted)
        {
            // 시드를 주지 않으면 하나 정하고 알린다: 같은 시드로 다시 돌리면 같은 것을 누른다
            int seed = args.Given("seed") ? args.Int("seed", 0) : Environment.TickCount & 0xffff;
            IExploreStrategy strategy = ExploreStrategies.From(args.Get("strategy", SettingsSchema.ExploreStrategies[0]), seed);
            return new Explore(args, settings, GameSession.From(args), strategy, seed, BugStore.ForAutoReports(args), wanted);
        }

        public static int Run(Args args, ProjectSettings settings, IssueTrackers trackers)
        {
            Explore explore = Assemble(args, settings, null);
            explore.Walk();
            // 이번에 올린 버그를 이슈 관리 도구에도 보낸다. 보내지 못해도 탐색 결과는 그대로다
            if (explore.m_Bugs != null && settings.Issues != null && explore.m_Findings.Exists(f => f.bug != null)) BugCommands.Sync(explore.m_Bugs, settings, trackers);
            explore.Report(args);
            return explore.m_Findings.Count == 0 ? 0 : 1;
        }

        /// <summary>찾던 것을 찾았을 때 부른 쪽에 넘기는 것.</summary>
        internal sealed class Hit
        {
            public string kind, evidence, file, log;
            /// <summary>처음 상태에서 다시 돌려 같은 일이 났는지. 다시 돌려 보지 못했으면 null.</summary>
            public bool? reproduced;
            public int steps;
        }

        /// <summary>
        /// 그것(wanted가 참이라고 답하는 문제)을 찾을 때까지 탐색한다. 찾으면 거기서 멈추고 돌려준다. 못 찾으면 null.
        /// 그것은 버그로 올리지 않는다: 부른 쪽이 가진 버그에 붙인다. 가다가 만난 다른 문제는 여느 탐색처럼 남기고 올린다.
        /// </summary>
        internal static Hit Look(Args args, ProjectSettings settings, Func<string, string, bool> wanted)
        {
            Explore explore = Assemble(args, settings, wanted);
            explore.Walk();
            explore.Report(args);
            Finding hit = explore.m_Hit;
            return hit == null ? null : new Hit { kind = hit.kind, evidence = hit.evidence, file = hit.file, log = hit.log, reproduced = hit.reproduced, steps = hit.taps.Count };
        }

        internal void Report(Args args)
        {
            if (m_Stopped != null) Console.WriteLine("stopped: " + m_Stopped);
            int reproduced = m_Findings.FindAll(f => f.reproduced == true).Count;
            Console.WriteLine("explored " + m_Taken + " tap(s): " + m_Findings.Count + " finding(s)"
                              + (m_Findings.Count == 0 ? "" : " (" + reproduced + " reproduced) in " + m_Folder));
            if (args.Json)
                JsonOut.Print(new Dictionary<string, object>
                {
                    ["taps"] = m_Taken, ["seed"] = m_Seed, ["strategy"] = m_Strategy.Name, ["stopped"] = m_Stopped,
                    ["findings"] = m_Findings.ConvertAll(f => (object)new Dictionary<string, object>
                    {
                        ["kind"] = f.kind, ["message"] = f.First, ["at"] = f.at, ["found"] = f.found, ["steps"] = f.taps.Count, ["reproduced"] = f.reproduced,
                        ["times"] = f.times, ["file"] = f.file, ["bug"] = f.bug,
                    }),
                });
        }

        // 누르며 돌아다닌다. 누른 횟수(눌리지 않은 시도 포함)는 m_Taken에 센다
        internal void Walk()
        {
            Console.WriteLine("exploring: up to " + m_Steps + " tap(s), seed " + m_Seed + ", strategy " + m_Strategy.Name);
            try
            {
                m_Session.Launch();
                m_Fresh = true;
                while (m_Taken < m_Steps && m_Stopped == null)
                {
                    var taps = new List<Step>();
                    List<string> begin = null;
                    string note = null;
                    try
                    {
                        begin = Begin(out note);
                        m_Strategy.Begin();
                        // 이 화면에서 눌러 봤는데 눌리지 않은 것(가려짐 등). 무엇이든 눌리면 화면이 바뀌었을 수 있어 비운다
                        var blocked = new HashSet<string>();
                        while (m_Taken < m_Steps && taps.Count < m_Depth)
                        {
                            UiDump dump = Dump();
                            var all = new List<Step>();
                            Candidates(dump, dump.roots, Never(dump), all);
                            // 어느 화면인지는 누를 수 있는 요소 전부로 가린다. 고르는 것은 그 가운데 아직 눌러 볼 만한 것이다
                            string screen = string.Join("\n", all.ConvertAll(c => c.line));
                            List<Step> candidates = all.FindAll(c => !m_Avoid.Contains(c.line) && !blocked.Contains(c.line));
                            if (candidates.Count == 0)
                            {
                                // 처음 상태인데 누를 것이 없으면 더 할 일이 없다. 가다가 막힌 것이면 처음으로 돌아간다
                                if (taps.Count == 0) m_Stopped = "nothing left to tap";
                                break;
                            }
                            Step step = candidates[m_Strategy.Pick(screen, candidates.ConvertAll(c => c.line))];
                            m_Taken++;
                            // 누르는 도중에 게임이 죽으면 이 탭이 마지막 스텝이다
                            taps.Add(step);
                            string happened = Tap(step.selector, 0);
                            if (happened == null)
                            {
                                taps.RemoveAt(taps.Count - 1);
                                blocked.Add(step.line);
                                continue;
                            }
                            blocked.Clear();
                            m_Strategy.Tapped(screen, step.line);
                            if (happened.Length == 0) continue;
                            Found(Failure.Exception, happened, begin, taps, note, null);
                            break;
                        }
                    }
                    catch (AgentLostException e)
                    {
                        string kind = Lost(e, "explore-" + (taps.Count == 0 ? "start" : Slug(taps[taps.Count - 1].selector)) + ".log", out string what, out string log);
                        if (Failure.Interrupts(kind)) m_Stopped ??= what;
                        else if (taps.Count > 0) Found(kind, what, begin, taps, note, log);
                        // 아무것도 누르지 않았는데 잃었으면 탐색이 찾은 것이 아니다. 다시 띄워도 같을 테니 멈춘다
                        else m_Stopped ??= "the game was lost before any tap: " + what;
                    }
                }
            }
            finally
            {
                m_Session.Stop();
            }
        }

        // ---- 게임을 다루는 조각들: 찾을 때와 다시 돌릴 때 함께 쓴다 ----

        // 처음 상태에서 시작하게 하고, 그렇게 한 방법을 경로의 첫 줄들로 돌려준다. note는 처음 상태가 아닐 때의 까닭(파일에 적는다)
        List<string> Begin(out string note)
        {
            var lines = new List<string>();
            note = null;
            m_Hello ??= Client.Info;
            if (true.Equals(Client.Request("reset", new Dictionary<string, object>())["ok"])) lines.Add("- reset: all");
            else if (m_Session.CanLaunch)
            {
                // 되돌리는 방법이 없는 게임: 새로 띄워 처음 상태에서 시작한다(방금 띄웠으면 이미 처음 상태다)
                if (!m_Fresh) m_Session.Restart();
            }
            else
                note = "the game has no reset and the runner did not start it: this path starts from "
                       + (m_Begun > 0 ? "where the taps before it left the game" : "the state the game was in");
            m_Fresh = false;
            m_Begun++;
            Client.Exceptions.Clear();
            if (true.Equals(Client.Request("seed", new Dictionary<string, object> { ["seed"] = m_Seed })["ok"]))
                lines.Add("- seed: " + m_Seed.ToString(CultureInfo.InvariantCulture));
            return lines;
        }

        UiDump Dump()
        {
            Dictionary<string, object> response = Client.Request("dump", null);
            if (!true.Equals(response["ok"])) throw new IOException("dump failed: " + Json.Write(response["error"]));
            return UiDump.FromData((Dictionary<string, object>)response["result"]);
        }

        // 요소 하나를 누른다. 눌리지 않았으면 null, 눌렸고 아무 일 없으면 "", 예외가 났으면 그 메시지와 스택. 게임을 잃으면 AgentLostException
        string Tap(UiSelector selector, int timeoutMs)
        {
            Dictionary<string, object> response = Client.Request("tap", new Dictionary<string, object> { ["selector"] = selector.ToData(), ["timeoutMs"] = timeoutMs });
            if (!true.Equals(response["ok"]))
            {
                // 탭이 게임에 전달되지 않는 설정이면 무엇을 눌러도 같다. 가려진 요소처럼 넘기지 않고 멈춘다
                var error = (Dictionary<string, object>)response["error"];
                if ("no_input".Equals(error["code"])) throw new UsageException((string)error["message"]);
                return null;
            }
            // 아무 값도 읽지 않는 요청을 하나 보내, 그 앞에 게임이 보낸 이벤트(예외)를 모두 받아 낸다
            Client.Request("get", new Dictionary<string, object> { ["keys"] = new List<string>() });
            if (Client.Exceptions.Count == 0) return "";
            string exception = Client.Exceptions[0];
            Client.Exceptions.Clear();
            return exception;
        }

        // 게임을 잃었다(크래시나 프리징). 띄운 게임이면 로그를 챙기고 다시 띄워 이어 간다(세션이 한다). 그럴 수 없으면 탐색을 멈춘다. 종류를 돌려준다
        string Lost(AgentLostException e, string logName, out string what, out string log)
        {
            LostGame lost = m_Session.Lost(e, logName == null ? null : _ => logName);
            what = lost.what;
            log = lost.log;
            if (Failure.Interrupts(lost.kind)) return lost.kind;
            if (!m_Session.CanLaunch) m_Stopped = "the game is gone and the runner did not start it (give --app or --package to go on after a crash)";
            else if (lost.restarted) m_Fresh = true;
            else m_Stopped = "the game is gone" + lost.note;
            return lost.kind;
        }

        // 보이고 입력을 받는 요소들. 적는 셀렉터는 사람의 조작을 기록할 때와 같은 방법으로 정한다(재생하면 그 요소 하나가 걸린다)
        static void Candidates(UiDump dump, List<UiNode> nodes, HashSet<UiNode> never, List<Step> into)
        {
            foreach (UiNode node in nodes)
            {
                if (never.Contains(node)) continue; // 그 안쪽도 누르지 않는다
                if (node.visible && node.interactable)
                {
                    UiSelector selector = RuleRecorder.SelectorFor(dump, node);
                    into.Add(new Step { line = RuleRecorder.TapLine(selector), selector = selector });
                }
                Candidates(dump, node.children, never, into);
            }
        }

        // 지금 화면에서 설정의 "누르지 않을 요소"에 걸리는 것들
        HashSet<UiNode> Never(UiDump dump)
        {
            var never = new HashSet<UiNode>();
            foreach (UiSelector selector in m_Never)
                foreach (UiMatch match in UiFinder.Find(dump, selector))
                    never.Add(match.node);
            return never;
        }

        // ---- 찾은 것: 확인하고, 줄이고, 남기고, 올린다 ----

        void Found(string kind, string evidence, List<string> begin, List<Step> taps, string note, string log)
        {
            Step last = taps[taps.Count - 1];
            m_Avoid.Add(last.line);
            string name = NameOf(kind, evidence, last);
            // 같은 문제를 다른 길로 또 만났으면 세기만 한다
            Finding same = m_Findings.Find(f => f.name == name);
            if (same != null)
            {
                same.times++;
                Console.WriteLine("  again: " + kind + " after " + taps.Count + " tap(s): " + FirstLine(evidence));
                return;
            }

            var finding = new Finding { kind = kind, name = name, evidence = evidence, begin = begin, taps = new List<Step>(taps), found = taps.Count, at = m_Taken, note = note, log = log };
            finding.file = Path.Combine(m_Folder, name + ".yaml");
            m_Findings.Add(finding);
            Console.WriteLine("  finding " + m_Findings.Count + ": " + kind + " after " + finding.found + " tap(s): " + finding.First);
            Console.WriteLine("      " + last.line.Substring(2));

            // 처음 상태로 갈 수 있을 때만 다시 돌려 볼 수 있다
            if (note == null && m_Replays > 0 && m_Stopped == null) Confirm(finding);
            Save(finding);
            Console.WriteLine("      " + (finding.reproduced == null ? "not replayed"
                                  : finding.reproduced == false ? "NOT reproduced when replayed from the first state"
                                  : "reproduced with " + finding.taps.Count + " of " + finding.found + " tap(s)"));
            Console.WriteLine("      path saved to " + finding.file + (log == null ? "" : "; log saved to " + log));
            // 찾던 것이면 여기서 멈춘다. 따로 버그로 올리지 않는다: 부른 쪽이 그 버그에 붙인다
            if (m_Wanted != null && m_Hit == null && m_Wanted(kind, evidence))
            {
                m_Hit = finding;
                m_Stopped ??= "found what was looked for";
                return;
            }
            if (finding.reproduced != true || m_Bugs == null) return;

            // 버그로 올린다. qaplay run이 그 규칙을 돌려 실패했을 때와 같은 모습이다
            var outcome = new Outcome { file = finding.file, evidence = Failure.HasEvidence(kind) ? evidence : null, logPath = log };
            outcome.Fail(kind, kind + ": " + evidence);
            string registered = m_Bugs.RecordAuto(outcome, m_Hello);
            finding.bug = outcome.bugId;
            if (registered != null) Console.WriteLine("      " + registered);
        }

        // 처음 상태에서 다시 돌려 같은 일이 나는지 본다. 나면 없어도 되는 탭을 뺀다. 다시 돌리는 횟수는 --replays까지다
        void Confirm(Finding finding)
        {
            int left = m_Replays;
            bool Same(List<Step> taps)
            {
                left--;
                return Replay(taps, finding);
            }
            finding.reproduced = Same(finding.taps);
            if (finding.reproduced == true) finding.taps = Shrink(finding.taps, Same, () => left > 0 && m_Stopped == null);
        }

        bool Replay(List<Step> taps, Finding finding)
        {
            if (m_Stopped != null) return false;
            try
            {
                Begin(out _);
                foreach (Step step in taps)
                {
                    string happened = Tap(step.selector, ReplayTapMs);
                    if (happened == null) return false; // 이 길로는 거기까지 가지 못한다
                    if (happened.Length > 0) return Failure.HasEvidence(finding.kind) && FirstLine(happened) == finding.First;
                }
                return false;
            }
            catch (AgentLostException e)
            {
                return Lost(e, null, out _, out _) == finding.kind;
            }
        }

        /// <summary>
        /// 없어도 같은 일이 나는 탭을 뺀다. 마지막 탭(문제를 낸 것)은 늘 남기고, 앞의 것을 큰 덩어리부터 빼 본다: 전부, 절반, ..., 하나씩.
        /// same은 그 탭들만으로 같은 일이 나는지(다시 돌려 본다), more는 더 돌려 봐도 되는지다.
        /// </summary>
        // ponytail: 덩어리 크기마다 한 번씩만 훑는다. 더 줄일 수 있는 경로가 남을 수 있다. 그때는 줄어들지 않을 때까지 되풀이한다
        internal static List<Step> Shrink(List<Step> taps, Func<List<Step>, bool> same, Func<bool> more)
        {
            var kept = new List<Step>(taps);
            for (int chunk = kept.Count - 1; chunk >= 1; chunk = chunk == 1 ? 0 : (chunk + 1) / 2)
                for (int at = 0; at + chunk <= kept.Count - 1 && more();)
                {
                    var trial = new List<Step>(kept);
                    trial.RemoveRange(at, chunk);
                    if (same(trial)) kept = trial;
                    else at += chunk;
                }
            return kept;
        }

        void Save(Finding finding)
        {
            var text = new StringBuilder();
            text.Append("# found by qaplay explore (seed ").Append(m_Seed).Append(", strategy ").Append(m_Strategy.Name).Append("): ").Append(finding.kind).Append('\n');
            foreach (string line in finding.evidence.Split('\n'))
                if (line.Trim().Length > 0) text.Append("# ").Append(line.TrimEnd()).Append('\n');
            if (finding.reproduced == true)
                text.Append("# reproduced: yes, replayed from the first state (").Append(finding.taps.Count).Append(" of ").Append(finding.found).Append(" taps were needed)\n");
            else if (finding.reproduced == false)
                text.Append("# reproduced: no. Replayed from the first state it did not happen: it may depend on timing, or on something this path does not start from\n");
            if (finding.note != null) text.Append("# note: ").Append(finding.note).Append('\n');
            if (finding.log != null) text.Append("# game log: ").Append(finding.log).Append('\n');
            text.Append("name: ").Append(Json.Write("explore: " + finding.kind + ": " + finding.First)).Append("\n---\n");
            foreach (string line in finding.begin) text.Append(line).Append('\n');
            foreach (Step step in finding.taps) text.Append(step.line).Append('\n');
            Directory.CreateDirectory(m_Folder);
            File.WriteAllText(finding.file, text.ToString(), new UTF8Encoding(false));
        }

        // 파일의 이름이자 같은 문제인지 가리는 값. 실행이 달라도 같은 문제는 같은 이름이라 같은 버그로 모인다:
        // 예외는 종류와 맨 위 호출 지점(버그 리포트와 같은 기준), 크래시와 프리징은 누른 요소다
        static string NameOf(string kind, string evidence, Step last)
        {
            if (!Failure.HasEvidence(kind)) return "explore-" + kind + "-" + Slug(last.selector);
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(BugStore.Fingerprint(kind, "", evidence)));
            return "explore-" + kind + "-" + Slug(FirstLine(evidence).Split(':')[0]) + "-" + Convert.ToHexString(hash, 0, 4).ToLowerInvariant();
        }

        static string Slug(UiSelector selector) =>
            Slug(selector.id ?? selector.name ?? selector.text ?? "element") + (selector.index == null ? "" : "-" + selector.index);

        static string Slug(string text)
        {
            var slug = new StringBuilder();
            foreach (char c in text.Trim())
                if (slug.Length < 40) slug.Append(char.IsLetterOrDigit(c) || c == '.' || c == '_' ? c : '-');
            return slug.Length == 0 ? "element" : slug.ToString();
        }

        static string FirstLine(string text) => text.Split('\n')[0].Trim();
    }
}
