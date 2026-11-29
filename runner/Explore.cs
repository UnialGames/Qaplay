using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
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
    /// 찾으면 처음 상태부터 거기까지 누른 것을 규칙 파일로 남긴다. 그 파일은 qaplay run으로 다시 돌릴 수 있다.
    /// 처음 상태로 되돌리는 방법: 게임의 reset, 없으면 러너가 게임을 새로 띄운다. 둘 다 안 되면 이어서 누르고 그 사실을 파일에 적는다.
    /// </summary>
    static class Explore
    {
        public const string DefaultFolder = "qaplay-explore";

        sealed class Finding
        {
            public string kind, message, file;
            public int steps, times = 1;
        }

        public static int Run(Args args)
        {
            int steps = args.Int("steps", 200), depth = args.Int("depth", 25);
            if (steps < 1 || depth < 1) throw new UsageException("--steps and --depth must be 1 or greater");
            // 시드를 주지 않으면 하나 정하고 알린다: 같은 시드로 다시 돌리면 같은 것을 누른다
            int seed = args.Given("seed") ? args.Int("seed", 0) : Environment.TickCount & 0xffff;
            IExploreStrategy strategy = ExploreStrategies.From(args.Get("strategy", "random"), seed);
            string folder = Path.GetFullPath(args.Get("out", DefaultFolder));

            GameTarget target = null;
            target = GameTarget.From(args, GameLink.From(args), () => Program.Connect(args, target, true));
            var findings = new List<Finding>();
            // 문제를 낸 요소는 다시 누르지 않는다: 같은 것만 되풀이해 찾지 않고 다른 문제를 찾으러 간다
            var avoid = new HashSet<string>();
            AgentClient client = null;
            int taken = 0, episode = 0;
            string stopped = null;
            Console.WriteLine("exploring: up to " + steps + " tap(s), seed " + seed + ", strategy " + strategy.Name);
            try
            {
                target.Launch();
                while (taken < steps && stopped == null)
                {
                    var path = new List<string>();
                    string start = null;
                    try
                    {
                        client ??= Program.Connect(args, target);
                        client.Exceptions.Clear();
                        start = Begin(client, target, seed, episode++, path, () =>
                        {
                            // 되돌리는 방법이 없는 게임: 새로 띄워 처음 상태에서 시작한다
                            client.Dispose();
                            client = null;
                            target.Stop(null, false);
                            target.Launch();
                            client = Program.Connect(args, target);
                            return client;
                        });
                        // 이 화면에서 눌러 봤는데 눌리지 않은 것(가려짐 등). 무엇이든 눌리면 화면이 바뀌었을 수 있어 비운다
                        var blocked = new HashSet<string>();
                        for (int taps = 0; taken < steps && taps < depth;)
                        {
                            UiDump dump = Dump(client);
                            var lines = new List<string>();
                            var selectors = new List<UiSelector>();
                            Candidates(dump, dump.roots, avoid, blocked, lines, selectors);
                            if (lines.Count == 0)
                            {
                                // 처음 상태인데 누를 것이 없으면 더 할 일이 없다. 가다가 막힌 것이면 처음으로 돌아간다
                                if (taps == 0) stopped = "nothing left to tap";
                                break;
                            }
                            int pick = strategy.Pick(lines);
                            taken++;
                            // 누르는 도중에 게임이 죽으면 이 줄이 마지막 스텝이다
                            path.Add(lines[pick]);
                            Dictionary<string, object> response = client.Request("tap", new Dictionary<string, object> { ["selector"] = selectors[pick].ToData() });
                            if (!true.Equals(response["ok"]))
                            {
                                path.RemoveAt(path.Count - 1);
                                blocked.Add(lines[pick]);
                                continue;
                            }
                            taps++;
                            blocked.Clear();
                            // 아무 값도 읽지 않는 요청을 하나 보내, 그 앞에 게임이 보낸 이벤트(예외)를 모두 받아 낸다
                            client.Request("get", new Dictionary<string, object> { ["keys"] = new List<string>() });
                            if (client.Exceptions.Count == 0) continue;
                            Found(findings, avoid, "exception", client.Exceptions[0], path, start, folder, seed, strategy.Name, null);
                            break;
                        }
                    }
                    catch (AgentLostException e)
                    {
                        // 크래시나 프리징: 이 연결은 끝났다. 띄운 게임이면 로그를 챙기고 다시 띄워 이어 간다
                        client?.Dispose();
                        client = null;
                        string kind = e.Kind, note = e.Message, log = null;
                        if (target.CanLaunch)
                        {
                            if (kind == "freeze" && target.LooksCrashed())
                            {
                                kind = "crash";
                                note = "the game crashed (it stopped responding first: " + note + ")";
                            }
                            string recovered = Program.Recover(target, kind, "explore-" + (findings.Count + 1) + "." + kind + ".log", out log);
                            if (!recovered.EndsWith("the game was restarted", StringComparison.Ordinal)) stopped = "the game is gone" + recovered;
                        }
                        else stopped = "the game is gone and the runner did not start it (give --app or --package to go on after a crash)";
                        if (Taps(path) > 0) Found(findings, avoid, kind, note, path, start, folder, seed, strategy.Name, log);
                        // 아무것도 누르지 않았는데 잃었으면 탐색이 찾은 것이 아니다. 다시 띄워도 같을 테니 멈춘다
                        else stopped ??= "the game was lost before any tap: " + note;
                    }
                }
            }
            finally
            {
                client?.Dispose();
                target.Stop(null, false);
            }

            if (stopped != null) Console.WriteLine("stopped: " + stopped);
            Console.WriteLine("explored " + taken + " tap(s): " + findings.Count + " finding(s)" + (findings.Count == 0 ? "" : " in " + folder));
            if (args.Json)
                Program.PrintJson(new Dictionary<string, object>
                {
                    ["taps"] = taken, ["seed"] = seed, ["strategy"] = strategy.Name, ["stopped"] = stopped,
                    ["findings"] = findings.ConvertAll(f => (object)new Dictionary<string, object>
                    {
                        ["kind"] = f.kind, ["message"] = f.message, ["steps"] = f.steps, ["times"] = f.times, ["file"] = f.file,
                    }),
                });
            return findings.Count == 0 ? 0 : 1;
        }

        // 처음 상태에서 시작하게 하고, 그렇게 한 방법을 경로의 첫 줄로 적는다. 돌려주는 값은 처음 상태가 아닐 때의 까닭(파일에 적는다)
        static string Begin(AgentClient client, GameTarget target, int seed, int episode, List<string> path, Func<AgentClient> relaunch)
        {
            string note = null;
            Dictionary<string, object> reset = client.Request("reset", new Dictionary<string, object>());
            if (true.Equals(reset["ok"])) path.Add("- reset: all");
            else if (target.CanLaunch)
            {
                // 방금 띄운 게임은 이미 처음 상태다
                if (episode > 0) client = relaunch();
            }
            else if (episode > 0) note = "the game has no reset and the runner did not start it: this path starts from where the taps before it left the game";
            else note = "the game has no reset and the runner did not start it: this path starts from the state the game was in";
            client.Exceptions.Clear();
            if (true.Equals(client.Request("seed", new Dictionary<string, object> { ["seed"] = seed })["ok"]))
                path.Add("- seed: " + seed.ToString(CultureInfo.InvariantCulture));
            return note;
        }

        static UiDump Dump(AgentClient client)
        {
            Dictionary<string, object> response = client.Request("dump", null);
            if (!true.Equals(response["ok"])) throw new IOException("dump failed: " + Json.Write(response["error"]));
            return UiDump.FromData((Dictionary<string, object>)response["result"]);
        }

        // 보이고 입력을 받는 요소들. 적는 셀렉터는 사람의 조작을 기록할 때와 같은 방법으로 정한다(재생하면 그 요소 하나가 걸린다)
        static void Candidates(UiDump dump, List<UiNode> nodes, HashSet<string> avoid, HashSet<string> blocked, List<string> lines, List<UiSelector> selectors)
        {
            foreach (UiNode node in nodes)
            {
                if (node.visible && node.interactable)
                {
                    UiSelector selector = RuleRecorder.SelectorFor(dump, node);
                    string line = RuleRecorder.TapLine(selector);
                    if (!avoid.Contains(line) && !blocked.Contains(line))
                    {
                        lines.Add(line);
                        selectors.Add(selector);
                    }
                }
                Candidates(dump, node.children, avoid, blocked, lines, selectors);
            }
        }

        static void Found(List<Finding> findings, HashSet<string> avoid, string kind, string message, List<string> path, string start,
            string folder, int seed, string strategy, string log)
        {
            string last = path[path.Count - 1];
            avoid.Add(last);
            string first = message.Split('\n')[0].Trim();
            // 같은 예외(첫 줄이 같다)를 다른 길로 또 만났으면 세기만 한다. 크래시와 프리징은 낸 요소를 다시 누르지 않으므로 되풀이되지 않는다
            Finding same = kind == "exception" ? findings.Find(f => f.kind == kind && f.message == first) : null;
            if (same != null)
            {
                same.times++;
                Console.WriteLine("  again: " + kind + " after " + Taps(path) + " tap(s): " + first);
                return;
            }

            var finding = new Finding { kind = kind, message = first, steps = Taps(path) };
            finding.file = Path.Combine(folder, "explore-" + (findings.Count + 1) + "-" + kind + ".yaml");
            var text = new StringBuilder();
            text.Append("# found by qaplay explore (seed ").Append(seed).Append(", strategy ").Append(strategy).Append("): ").Append(kind).Append('\n');
            foreach (string line in message.Split('\n'))
                if (line.Trim().Length > 0) text.Append("# ").Append(line.TrimEnd()).Append('\n');
            if (start != null) text.Append("# note: ").Append(start).Append('\n');
            if (log != null) text.Append("# game log: ").Append(log).Append('\n');
            text.Append("name: ").Append(Json.Write("explore: " + kind + ": " + first)).Append("\n---\n");
            foreach (string line in path) text.Append(line).Append('\n');
            Directory.CreateDirectory(folder);
            File.WriteAllText(finding.file, text.ToString(), new UTF8Encoding(false));
            findings.Add(finding);
            Console.WriteLine("  finding " + findings.Count + ": " + kind + " after " + finding.steps + " tap(s): " + first);
            Console.WriteLine("      " + last.Substring(2));
            Console.WriteLine("      path saved to " + finding.file + (log == null ? "" : "; log saved to " + log));
        }

        static int Taps(List<string> path) => path.FindAll(line => line.StartsWith("- tapOn:", StringComparison.Ordinal)).Count;
    }
}
