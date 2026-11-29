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
    /// 다음에 누를 요소를 고르는 방법(전략). 지금은 무작위 하나다.
    /// 새 방법(덜 가 본 곳 먼저 등)은 이것을 하나 더 만들어 ExploreStrategies에 넣는다.
    /// </summary>
    interface IExploreStrategy
    {
        string Name { get; }

        /// <summary>지금 화면에서 누를 수 있는 것들(규칙 파일의 tapOn 줄) 가운데 하나의 번호.</summary>
        int Pick(IReadOnlyList<string> candidates);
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
        public int Pick(IReadOnlyList<string> candidates) => m_Random.Next(candidates.Count);
    }

    static class ExploreStrategies
    {
        public static IExploreStrategy From(string name, int seed)
        {
            switch (name)
            {
                case "random": return new RandomStrategy(seed);
                default: throw new UsageException("--strategy must be random");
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
            /// <summary>처음 상태에서 다시 돌려 같은 일이 났는지. 다시 돌리지 않았으면 null.</summary>
            public bool? reproduced;
            public int times = 1;
            public string bug;

            public string First => FirstLine(evidence);
        }

        readonly Args m_Args;
        readonly int m_Steps, m_Depth, m_Seed, m_Replays;
        readonly IExploreStrategy m_Strategy;
        readonly string m_Folder;
        readonly BugStore m_Bugs;
        readonly GameTarget m_Target;
        readonly List<Finding> m_Findings = new List<Finding>();
        // 문제를 낸 요소는 다시 누르지 않는다: 같은 것만 되풀이해 찾지 않고 다른 문제를 찾으러 간다
        readonly HashSet<string> m_Avoid = new HashSet<string>();
        AgentClient m_Client;
        Dictionary<string, object> m_Hello;
        // 방금 띄워서 이미 처음 상태인지, 지금까지 몇 번 처음으로 돌아갔는지
        bool m_Fresh;
        int m_Begun;
        string m_Stopped;

        Explore(Args args)
        {
            m_Args = args;
            m_Steps = args.Int("steps", 200);
            m_Depth = args.Int("depth", 25);
            m_Replays = args.Int("replays", 30);
            if (m_Steps < 1 || m_Depth < 1) throw new UsageException("--steps and --depth must be 1 or greater");
            // 시드를 주지 않으면 하나 정하고 알린다: 같은 시드로 다시 돌리면 같은 것을 누른다
            m_Seed = args.Given("seed") ? args.Int("seed", 0) : Environment.TickCount & 0xffff;
            m_Strategy = ExploreStrategies.From(args.Get("strategy", "random"), m_Seed);
            m_Folder = Path.GetFullPath(args.Get("out", DefaultFolder));
            m_Bugs = BugStore.ForAutoReports(args);
            m_Target = GameTarget.From(args, GameLink.From(args), () => Program.Connect(args, m_Target, true));
        }

        public static int Run(Args args, ProjectSettings settings, IssueTrackers trackers)
        {
            var explore = new Explore(args);
            int taken = explore.Walk();
            List<Finding> findings = explore.m_Findings;
            // 이번에 올린 버그를 이슈 관리 도구에도 보낸다. 보내지 못해도 탐색 결과는 그대로다
            if (explore.m_Bugs != null && settings.Issues != null && findings.Exists(f => f.bug != null)) BugCommands.Sync(explore.m_Bugs, settings, trackers);

            if (explore.m_Stopped != null) Console.WriteLine("stopped: " + explore.m_Stopped);
            int reproduced = findings.FindAll(f => f.reproduced == true).Count;
            Console.WriteLine("explored " + taken + " tap(s): " + findings.Count + " finding(s)"
                              + (findings.Count == 0 ? "" : " (" + reproduced + " reproduced) in " + explore.m_Folder));
            if (args.Json)
                Program.PrintJson(new Dictionary<string, object>
                {
                    ["taps"] = taken, ["seed"] = explore.m_Seed, ["strategy"] = explore.m_Strategy.Name, ["stopped"] = explore.m_Stopped,
                    ["findings"] = findings.ConvertAll(f => (object)new Dictionary<string, object>
                    {
                        ["kind"] = f.kind, ["message"] = f.First, ["found"] = f.found, ["steps"] = f.taps.Count, ["reproduced"] = f.reproduced,
                        ["times"] = f.times, ["file"] = f.file, ["bug"] = f.bug,
                    }),
                });
            return findings.Count == 0 ? 0 : 1;
        }

        // 누르며 돌아다닌다. 누른 횟수(눌리지 않은 시도 포함)를 돌려준다
        int Walk()
        {
            int taken = 0;
            Console.WriteLine("exploring: up to " + m_Steps + " tap(s), seed " + m_Seed + ", strategy " + m_Strategy.Name);
            try
            {
                m_Target.Launch();
                m_Fresh = true;
                while (taken < m_Steps && m_Stopped == null)
                {
                    var taps = new List<Step>();
                    List<string> begin = null;
                    string note = null;
                    try
                    {
                        begin = Begin(out note);
                        // 이 화면에서 눌러 봤는데 눌리지 않은 것(가려짐 등). 무엇이든 눌리면 화면이 바뀌었을 수 있어 비운다
                        var blocked = new HashSet<string>();
                        while (taken < m_Steps && taps.Count < m_Depth)
                        {
                            UiDump dump = Dump();
                            var candidates = new List<Step>();
                            Candidates(dump, dump.roots, blocked, candidates);
                            if (candidates.Count == 0)
                            {
                                // 처음 상태인데 누를 것이 없으면 더 할 일이 없다. 가다가 막힌 것이면 처음으로 돌아간다
                                if (taps.Count == 0) m_Stopped = "nothing left to tap";
                                break;
                            }
                            Step step = candidates[m_Strategy.Pick(candidates.ConvertAll(c => c.line))];
                            taken++;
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
                            if (happened.Length == 0) continue;
                            Found("exception", happened, begin, taps, note, null);
                            break;
                        }
                    }
                    catch (AgentLostException e)
                    {
                        string kind = Lost(e, "explore-" + (taps.Count == 0 ? "start" : Slug(taps[taps.Count - 1].selector)) + ".log", out string what, out string log);
                        if (taps.Count > 0) Found(kind, what, begin, taps, note, log);
                        // 아무것도 누르지 않았는데 잃었으면 탐색이 찾은 것이 아니다. 다시 띄워도 같을 테니 멈춘다
                        else m_Stopped ??= "the game was lost before any tap: " + what;
                    }
                }
            }
            finally
            {
                m_Client?.Dispose();
                m_Target.Stop(null, false);
            }
            return taken;
        }

        // ---- 게임을 다루는 조각들: 찾을 때와 다시 돌릴 때 함께 쓴다 ----

        // 처음 상태에서 시작하게 하고, 그렇게 한 방법을 경로의 첫 줄들로 돌려준다. note는 처음 상태가 아닐 때의 까닭(파일에 적는다)
        List<string> Begin(out string note)
        {
            var lines = new List<string>();
            note = null;
            m_Client ??= Program.Connect(m_Args, m_Target);
            m_Hello ??= m_Client.Info;
            if (true.Equals(m_Client.Request("reset", new Dictionary<string, object>())["ok"])) lines.Add("- reset: all");
            else if (m_Target.CanLaunch)
            {
                // 되돌리는 방법이 없는 게임: 새로 띄워 처음 상태에서 시작한다(방금 띄웠으면 이미 처음 상태다)
                if (!m_Fresh)
                {
                    m_Client.Dispose();
                    m_Client = null;
                    m_Target.Stop(null, false);
                    m_Target.Launch();
                    m_Client = Program.Connect(m_Args, m_Target);
                }
            }
            else
                note = "the game has no reset and the runner did not start it: this path starts from "
                       + (m_Begun > 0 ? "where the taps before it left the game" : "the state the game was in");
            m_Fresh = false;
            m_Begun++;
            m_Client.Exceptions.Clear();
            if (true.Equals(m_Client.Request("seed", new Dictionary<string, object> { ["seed"] = m_Seed })["ok"]))
                lines.Add("- seed: " + m_Seed.ToString(CultureInfo.InvariantCulture));
            return lines;
        }

        UiDump Dump()
        {
            Dictionary<string, object> response = m_Client.Request("dump", null);
            if (!true.Equals(response["ok"])) throw new IOException("dump failed: " + Json.Write(response["error"]));
            return UiDump.FromData((Dictionary<string, object>)response["result"]);
        }

        // 요소 하나를 누른다. 눌리지 않았으면 null, 눌렸고 아무 일 없으면 "", 예외가 났으면 그 메시지와 스택. 게임을 잃으면 AgentLostException
        string Tap(UiSelector selector, int timeoutMs)
        {
            Dictionary<string, object> response = m_Client.Request("tap", new Dictionary<string, object> { ["selector"] = selector.ToData(), ["timeoutMs"] = timeoutMs });
            if (!true.Equals(response["ok"])) return null;
            // 아무 값도 읽지 않는 요청을 하나 보내, 그 앞에 게임이 보낸 이벤트(예외)를 모두 받아 낸다
            m_Client.Request("get", new Dictionary<string, object> { ["keys"] = new List<string>() });
            if (m_Client.Exceptions.Count == 0) return "";
            string exception = m_Client.Exceptions[0];
            m_Client.Exceptions.Clear();
            return exception;
        }

        // 게임을 잃었다(크래시나 프리징). 띄운 게임이면 로그를 챙기고 다시 띄워 이어 간다. 그럴 수 없으면 탐색을 멈춘다. 종류를 돌려준다
        string Lost(AgentLostException e, string logName, out string what, out string log)
        {
            m_Client?.Dispose();
            m_Client = null;
            string kind = e.Kind;
            what = e.Message;
            log = null;
            if (!m_Target.CanLaunch)
            {
                m_Stopped = "the game is gone and the runner did not start it (give --app or --package to go on after a crash)";
                return kind;
            }
            if (kind == "freeze" && m_Target.LooksCrashed())
            {
                kind = "crash";
                what = "the game crashed (it stopped responding first: " + what + ")";
            }
            string recovered = Program.Recover(m_Target, kind, logName, out log);
            if (recovered.EndsWith("the game was restarted", StringComparison.Ordinal)) m_Fresh = true;
            else m_Stopped = "the game is gone" + recovered;
            return kind;
        }

        // 보이고 입력을 받는 요소들. 적는 셀렉터는 사람의 조작을 기록할 때와 같은 방법으로 정한다(재생하면 그 요소 하나가 걸린다)
        void Candidates(UiDump dump, List<UiNode> nodes, HashSet<string> blocked, List<Step> into)
        {
            foreach (UiNode node in nodes)
            {
                if (node.visible && node.interactable)
                {
                    UiSelector selector = RuleRecorder.SelectorFor(dump, node);
                    string line = RuleRecorder.TapLine(selector);
                    if (!m_Avoid.Contains(line) && !blocked.Contains(line)) into.Add(new Step { line = line, selector = selector });
                }
                Candidates(dump, node.children, blocked, into);
            }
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

            var finding = new Finding { kind = kind, name = name, evidence = evidence, begin = begin, taps = new List<Step>(taps), found = taps.Count, note = note, log = log };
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
            if (finding.reproduced != true || m_Bugs == null) return;

            // 버그로 올린다. qaplay run이 그 규칙을 돌려 실패했을 때와 같은 모습이다
            var outcome = new Outcome { file = finding.file, evidence = kind == "exception" ? evidence : null, logPath = log };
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
                    if (happened.Length > 0) return finding.kind == "exception" && FirstLine(happened) == finding.First;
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
            if (kind != "exception") return "explore-" + kind + "-" + Slug(last.selector);
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(BugStore.Fingerprint(kind, "", evidence)));
            return "explore-exception-" + Slug(FirstLine(evidence).Split(':')[0]) + "-" + Convert.ToHexString(hash, 0, 4).ToLowerInvariant();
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
