using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace Qaplay.Runner
{
    /// <summary>
    /// 자동 탐색의 검사. 실제 게임 대신 화면 두 개짜리 가짜 게임을 쓴다:
    /// 첫 화면의 "열기"를 눌러야 팝업이 뜨고, 팝업의 "펑"을 누르면 문제가 난다(예외, 또는 연결이 끊김).
    /// </summary>
    static class ExploreSelfTest
    {
        static void Check(bool condition, string what)
        {
            if (!condition) throw new InvalidOperationException("selftest failed: " + what);
        }

        sealed class FakeShop
        {
            readonly string m_Boom; // exception, once(처음 한 번만 예외), crash
            readonly bool m_HasReset, m_Empty;
            readonly int m_Decoys;
            bool m_Popup;
            int m_Booms;
            public readonly List<string> tapped = new List<string>();
            /// <summary>tap으로 받은 셀렉터들(JSON).</summary>
            public readonly List<string> asked = new List<string>();
            public readonly int port;

            public FakeShop(string boom, bool hasReset, bool empty = false, int decoys = 0, bool listen = true)
            {
                m_Decoys = decoys;
                m_Boom = boom;
                m_HasReset = hasReset;
                m_Empty = empty;
                if (!listen) return; // 소켓 없이 Handle만 부른다
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                port = ((IPEndPoint)listener.LocalEndpoint).Port;
                new Thread(() =>
                {
                    while (true)
                    {
                        try
                        {
                            using TcpClient client = listener.AcceptTcpClient();
                            Serve(client.GetStream());
                        }
                        catch (Exception e) when (e is IOException || e is SocketException)
                        {
                            // 상대가 끊었다. 다음 접속을 받는다
                        }
                    }
                }) { IsBackground = true }.Start();
            }

            static UiNode Node(string name, string type, string text = null, string id = null, bool visible = true, bool interactable = true) =>
                new UiNode { name = name, type = type, text = text, id = id, visible = visible, interactable = interactable, w = 0.1f, h = 0.1f };

            UiDump Screen()
            {
                var dump = new UiDump { screenWidth = 100, screenHeight = 100 };
                UiNode canvas = Node("Canvas", "Node", interactable: false);
                dump.roots.Add(canvas);
                if (m_Empty) return dump;
                canvas.children.Add(Node("OpenButton", "Button", "열기", "home.open"));
                // 이름과 글자가 같은 둘: 순서(index)로 적어야 한다
                canvas.children.Add(Node("Item", "Button", "A"));
                canvas.children.Add(Node("Item", "Button", "A"));
                // 눌러도 아무 일 없는 버튼들
                for (int n = 0; n < m_Decoys; n++) canvas.children.Add(Node("Decoy" + n, "Button"));
                canvas.children.Add(Node("Hidden", "Button", visible: false));
                canvas.children.Add(Node("Disabled", "Button", interactable: false));
                if (!m_Popup) return dump;
                UiNode popup = Node("Popup", "Node", interactable: false);
                canvas.children.Add(popup);
                popup.children.Add(Node("BoomButton", "Button", "펑"));
                popup.children.Add(Node("CloseButton", "Button", "닫기: 지금"));
                return dump;
            }

            static UiSelector Selector(Dictionary<string, object> map) => new UiSelector
            {
                id = map.GetValueOrDefault("id") as string, name = map.GetValueOrDefault("name") as string, text = map.GetValueOrDefault("text") as string,
                within = map.GetValueOrDefault("within") is Dictionary<string, object> within ? Selector(within) : null,
                index = map.TryGetValue("index", out object index) ? Convert.ToInt32(index) : (int?)null,
            };

            void Serve(Stream stream)
            {
                while (true)
                {
                    List<string> frames = Handle((Dictionary<string, object>)Json.Parse(Frames.Read(stream)));
                    if (frames == null) return; // 답하지 않고 연결을 끊는다
                    foreach (string frame in frames) Frames.Write(stream, frame);
                }
            }

            /// <summary>요청 하나에 게임이 보낼 프레임들(이벤트, 그다음 응답). 크래시면 null.</summary>
            public List<string> Handle(Dictionary<string, object> request)
            {
                var frames = new List<string>();
                object id = request["id"];
                void Ok(object result) => frames.Add(Json.Write(new Dictionary<string, object> { ["type"] = "res", ["id"] = id, ["ok"] = true, ["result"] = result }));
                void Fail(string code) => frames.Add(Json.Write(new Dictionary<string, object>
                {
                    ["type"] = "res", ["id"] = id, ["ok"] = false, ["error"] = new Dictionary<string, object> { ["code"] = code, ["message"] = code },
                }));
                var empty = new Dictionary<string, object>();
                switch ((string)request["cmd"])
                {
                    case "reset":
                        if (!m_HasReset) { Fail("no_reset"); break; }
                        m_Popup = false;
                        Ok(empty);
                        break;
                    case "dump":
                        Ok(Screen().ToData());
                        break;
                    case "tap":
                    {
                        var args = (Dictionary<string, object>)request["args"];
                        asked.Add(Json.Write(args["selector"]));
                        UiNode node;
                        try { node = UiFinder.FindOne(Screen(), Selector((Dictionary<string, object>)args["selector"])).node; }
                        catch (QaplayException e) { Fail(e.code); break; } // 지금 화면에 없는 요소
                        if (m_Boom == "no-input") { Fail("no_input"); break; } // 탭이 게임에 전달되지 않는 프로젝트
                        // 팝업이 떠 있으면 뒤의 것은 가려져 눌리지 않는다
                        if (m_Popup && node.name != "BoomButton" && node.name != "CloseButton") { Fail("not_tappable"); break; }
                        tapped.Add(node.name);
                        if (node.name == "OpenButton") m_Popup = true;
                        if (node.name == "CloseButton") m_Popup = false;
                        if (node.name == "BoomButton")
                        {
                            if (m_Boom == "crash") return null;
                            if (m_Boom == "exception" || m_Booms++ == 0)
                                frames.Add("{\"type\":\"evt\",\"name\":\"exception\",\"data\":{\"message\":\"Boom: it broke\",\"stack\":\"at Shop.Boom ()\\n\"}}");
                        }
                        Ok(empty);
                        break;
                    }
                    default: // hello, seed, get
                        Ok(empty);
                        break;
                }
                return frames;
            }
        }

        /// <summary>소켓 없이 가짜 게임에 바로 묻는 연결. 주고받는 값은 소켓으로 갈 때처럼 JSON을 거친다.</summary>
        sealed class InMemoryGame : IAgentChannel
        {
            readonly FakeShop m_Shop;
            long m_Id;

            public InMemoryGame(FakeShop shop)
            {
                m_Shop = shop;
                Info = Request("hello", null)["result"] as Dictionary<string, object>;
            }

            public Dictionary<string, object> Info { get; }
            public List<string> Exceptions { get; } = new List<string>();

            public Dictionary<string, object> Request(string cmd, Dictionary<string, object> args)
            {
                var request = (Dictionary<string, object>)Json.Parse(Json.Write(new Dictionary<string, object>
                {
                    ["type"] = "req", ["id"] = ++m_Id, ["cmd"] = cmd, ["args"] = args ?? new Dictionary<string, object>(),
                }));
                List<string> frames = m_Shop.Handle(request) ?? throw new AgentLostException(Failure.Crash, "the connection to the game was lost (during " + cmd + ")");
                Dictionary<string, object> response = null;
                foreach (string frame in frames)
                {
                    var message = (Dictionary<string, object>)Json.Parse(frame);
                    if ("evt".Equals(message["type"]))
                    {
                        var data = (Dictionary<string, object>)message["data"];
                        Exceptions.Add((data["message"] + "\n" + data["stack"]).TrimEnd());
                    }
                    else response = message;
                }
                return response;
            }

            public System.Collections.IEnumerator Call(string cmd, Dictionary<string, object> args, Action<Dictionary<string, object>> onResponse)
            {
                onResponse(Request(cmd, args));
                yield break;
            }

            public void Dispose()
            {
            }
        }

        /// <summary>정해 둔 순서대로 누르는 전략: 목록의 줄 가운데 그 이름이 든 것을 고른다. 없으면 첫째.</summary>
        sealed class ScriptedStrategy : IExploreStrategy
        {
            readonly string[] m_Names;
            int m_Next;
            public readonly List<string> began = new List<string>();

            public ScriptedStrategy(params string[] names) => m_Names = names;

            public string Name => "scripted";

            public void Begin() => began.Add("begin");

            public int Pick(string screen, IReadOnlyList<string> lines)
            {
                string name = m_Names[m_Next % m_Names.Length];
                for (int n = 0; n < lines.Count; n++)
                    if (lines[n].Contains(name)) return n;
                return 0;
            }

            public void Tapped(string screen, string line) => m_Next++;
        }

        // 게임도 소켓도 없이: 가짜 전략과 메모리 안의 가짜 게임을 끼워 탐색 하나를 돌린다
        static void WithoutAGame()
        {
            string folder = Path.Combine(Path.GetTempPath(), "qaplay-selftest-" + Guid.NewGuid().ToString("N"));
            TextWriter output = Console.Out;
            try
            {
                var shop = new FakeShop("exception", true, listen: false);
                var strategy = new ScriptedStrategy("OpenButton", "BoomButton");
                var session = new GameSession(new AttachedTarget(), null, () => new InMemoryGame(shop));
                var args = new Args(new[] { "explore", "--steps", "2", "--replays", "0", "--out", folder, "--bugs", "off" });
                var settings = ProjectSettings.Load(Path.Combine(Path.GetTempPath(), "qaplay-selftest-no-settings.json"));
                var explore = new Runner.Explore(args, settings, session, strategy, 7, null, null);
                var said = new StringWriter();
                Console.SetOut(said);
                explore.Walk();
                explore.Report(args);
                Console.SetOut(output);
                Check(string.Join(",", shop.tapped) == "OpenButton,BoomButton" && said.ToString().Contains("finding 1: exception after 2 tap(s): Boom: it broke"),
                    "the strategy that was plugged in picks the taps, and the finding is the same as over a socket: " + said);
                string file = Only(folder, "explore-exception-Boom-*.yaml");
                Check(File.ReadAllText(file).Contains("- seed: 7\n- tapOn: { id: home.open }\n- tapOn: { name: BoomButton }\n") && strategy.began.Count >= 1,
                    "the seed given goes to the game and the path is saved");
            }
            finally
            {
                Console.SetOut(output);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        static int Explore(TextWriter said, params string[] argv) => ExploreWith(null, said, argv);

        // 설정 파일이 있으면 러너가 하듯 그 값을 명령의 값으로 넣고 돌린다
        static int ExploreWith(string settingsFile, TextWriter said, params string[] argv)
        {
            TextWriter output = Console.Out;
            Console.SetOut(said);
            try
            {
                var args = new Args(argv);
                ProjectSettings settings = ProjectSettings.Load(settingsFile ?? Path.Combine(Path.GetTempPath(), "qaplay-selftest-no-settings.json"));
                settings.ApplyTo(args);
                return Runner.Explore.Run(args, settings, null);
            }
            finally
            {
                Console.SetOut(output);
            }
        }

        static string Only(string folder, string pattern)
        {
            string[] files = Directory.Exists(folder) ? Directory.GetFiles(folder, pattern) : new string[0];
            Check(files.Length == 1, "one file " + pattern + " in " + folder + " (found " + files.Length + ")");
            return files[0];
        }

        public static void Run()
        {
            Shrinking();
            Guided();
            WithoutAGame();
            StepsForABug();
            string folder = Path.Combine(Path.GetTempPath(), "qaplay-selftest-" + Guid.NewGuid().ToString("N"));
            const string seed = "5";
            try
            {
                // ---- 찾기만(--replays 0): 팝업을 열고 "펑"을 눌러야 예외가 난다. 거기까지 누른 것을 그대로 규칙 파일로 남긴다 ----
                var shop = new FakeShop("exception", true);
                var said = new StringWriter();
                string found = Path.Combine(folder, "a");
                int code = Explore(said, "explore", "--port", shop.port.ToString(), "--strategy", "random", "--seed", seed, "--steps", "80", "--replays", "0", "--out", found, "--bugs", "off");
                Check(code == 1, "an exception is found; exit code 1: " + said);
                string file = Only(found, "explore-exception-Boom-*.yaml");
                string raw = File.ReadAllText(file);
                string[] lines = raw.TrimEnd().Split('\n');
                Check(lines[0] == "# found by qaplay explore (seed " + seed + ", strategy random): exception" && raw.Contains("# Boom: it broke\n# at Shop.Boom ()\n"),
                    "the file says how it was found and what happened");
                Check(raw.Contains("name: \"explore: exception: Boom: it broke\"\n---\n- reset: all\n- seed: " + seed + "\n"), "the path starts from the first state, with the seed");
                Check(lines[lines.Length - 1] == "- tapOn: { name: BoomButton }", "and ends with the tap that broke the game: " + lines[lines.Length - 1]);
                Check(raw.Contains("- tapOn: { id: home.open }"), "an element with an ID is written by its ID");
                Check(RuleReader.Read(raw).name == "explore: exception: Boom: it broke", "the file is a rule that qaplay run reads");
                Check(!raw.Contains("# reproduced") && said.ToString().Contains("not replayed"), "--replays 0: the path is saved as it was found");
                int taps = Array.FindAll(lines, line => line.StartsWith("- tapOn:")).Length;
                Check(taps > 2, "this seed finds it the long way round, so there is something to shorten (" + taps + " taps)");
                Check(!shop.tapped.Contains("Hidden") && !shop.tapped.Contains("Disabled"), "what is hidden or disabled is never tapped");
                Check(shop.tapped.FindAll(name => name == "BoomButton").Count == 1, "the element that broke the game is not tapped again");
                Check(shop.asked.Contains("{\"name\":\"Item\",\"within\":{\"name\":\"Canvas\"},\"index\":0}") && shop.asked.Contains("{\"name\":\"Item\",\"within\":{\"name\":\"Canvas\"},\"index\":1}"),
                    "elements that look the same are told apart by their order");
                Check(said.ToString().Contains("finding 1: exception after " + taps + " tap(s): Boom: it broke") && said.ToString().Contains("explored 80 tap(s): 1 finding(s) (0 reproduced) in " + found),
                    "the output tells what was found: " + said);

                // ---- 확인하고 줄이기: 처음 상태에서 다시 돌려 재현되면, 없어도 되는 탭을 뺀다. 재현된 것은 버그로 올린다 ----
                shop = new FakeShop("exception", true);
                said = new StringWriter();
                string bugs = Path.Combine(folder, "bugs");
                Explore(said, "explore", "--port", shop.port.ToString(), "--strategy", "random", "--seed", seed, "--steps", "80", "--out", Path.Combine(folder, "b"), "--bugs", bugs);
                file = Only(Path.Combine(folder, "b"), "explore-exception-Boom-*.yaml");
                string text = File.ReadAllText(file);
                Check(text.EndsWith("---\n- reset: all\n- seed: " + seed + "\n- tapOn: { id: home.open }\n- tapOn: { name: BoomButton }\n"),
                    "only the taps that are needed are left: open the popup, tap the button: " + text);
                Check(text.Contains("# reproduced: yes, replayed from the first state (2 of " + taps + " taps were needed)") && said.ToString().Contains("reproduced with 2 of " + taps + " tap(s)"),
                    "and the file says so: " + said);
                Check(Path.GetFileName(file) == Path.GetFileName(Only(found, "explore-exception-Boom-*.yaml")), "the same problem gets the same file name in every run");
                Check(said.ToString().Contains("bug 0001 registered") && File.ReadAllText(Path.Combine(bugs, "0001", "steps.yaml")) == text,
                    "a reproduced finding is registered as a bug with the path as its steps: " + said);
                Check(said.ToString().Contains("1 finding(s) (1 reproduced)"), "the summary counts what was reproduced");

                // 같은 시드면 같은 것을 누르고, 같은 문제는 같은 버그로 모인다
                var again = new FakeShop("exception", true);
                said = new StringWriter();
                Explore(said, "explore", "--port", again.port.ToString(), "--strategy", "random", "--seed", seed, "--steps", "80", "--out", Path.Combine(folder, "again"), "--bugs", bugs);
                Check(File.ReadAllText(Only(Path.Combine(folder, "again"), "explore-exception-Boom-*.yaml")) == text && string.Join(",", again.tapped) == string.Join(",", shop.tapped),
                    "the same seed taps the same things");
                Check(said.ToString().Contains("bug 0001 seen 2 times") && !Directory.Exists(Path.Combine(bugs, "0002")), "the same problem found again is the same bug: " + said);
                var other = new FakeShop("exception", true);
                Explore(new StringWriter(), "explore", "--port", other.port.ToString(), "--strategy", "random", "--seed", "4", "--steps", "80", "--out", Path.Combine(folder, "other"), "--bugs", "off");
                Check(string.Join(",", other.tapped) != string.Join(",", shop.tapped), "another seed taps other things");

                // ---- 다시 돌리니 나지 않는 것: 줄이지 않고 그대로 남기되 그렇게 적는다. 버그로 올리지 않는다 ----
                var once = new FakeShop("once", true);
                said = new StringWriter();
                bugs = Path.Combine(folder, "bugs-once");
                code = Explore(said, "explore", "--port", once.port.ToString(), "--strategy", "random", "--seed", seed, "--steps", "80", "--out", Path.Combine(folder, "once"), "--bugs", bugs);
                text = File.ReadAllText(Only(Path.Combine(folder, "once"), "explore-exception-Boom-*.yaml"));
                Check(code == 1 && text.Contains("# reproduced: no.") && Array.FindAll(text.Split('\n'), line => line.StartsWith("- tapOn:")).Length == taps,
                    "what does not happen again is kept as it was found, and marked: " + text);
                Check(said.ToString().Contains("NOT reproduced") && !said.ToString().Contains("registered") && !Directory.Exists(Path.Combine(bugs, "0001")), "and it is not registered as a bug");

                // ---- 되돌릴 방법이 없는 게임에 붙었을 때: 이어서 누르고, 처음 상태가 아니라고 파일에 적는다. 다시 돌려 볼 수 없다 ----
                var stateful = new FakeShop("exception", false);
                said = new StringWriter();
                Explore(said, "explore", "--port", stateful.port.ToString(), "--strategy", "random", "--seed", seed, "--steps", "80", "--out", Path.Combine(folder, "noreset"), "--bugs", "off");
                text = File.ReadAllText(Only(Path.Combine(folder, "noreset"), "explore-exception-Boom-*.yaml"));
                Check(text.Contains("# note: the game has no reset and the runner did not start it") && !text.Contains("- reset") && !text.Contains("# reproduced"),
                    "a path that may not start from the first state says so, and is not replayed");

                // ---- 연결이 끊긴다. 붙기만 한 게임은 크래시인지 사람이 멈춘 것(Play를 끔)인지 모른다: 찾은 것으로 남기지 않고 거기서 멈춘다 ----
                var crashing = new FakeShop("crash", true);
                said = new StringWriter();
                code = Explore(said, "explore", "--port", crashing.port.ToString(), "--strategy", "random", "--seed", seed, "--steps", "80", "--out", Path.Combine(folder, "crash"), "--bugs", "off");
                Check(code == 0 && !File.Exists(Path.Combine(folder, "crash", "explore-crash-BoomButton.yaml")), "a closed connection of an attached game is not a finding");
                Check(said.ToString().Contains("stopped: the connection to the game closed") && said.ToString().Contains("give --app or --package"),
                    "and exploring stops with why and what to do: " + said);

                // ---- 누를 것이 없는 화면: 찾은 것 없이 끝난다 ----
                var blank = new FakeShop("exception", true, true);
                said = new StringWriter();
                code = Explore(said, "explore", "--port", blank.port.ToString(), "--out", Path.Combine(folder, "blank"), "--bugs", "off");
                Check(code == 0 && said.ToString().Contains("stopped: nothing left to tap") && said.ToString().Contains("explored 0 tap(s): 0 finding(s)") && !Directory.Exists(Path.Combine(folder, "blank")),
                    "nothing to tap: no findings, exit code 0: " + said);

                // ---- 덜 눌러 본 것 먼저(guided): 한 번도 누르지 않은 요소가 있으면 그것부터 누른다. 아무 일 없는 버튼이 많아도 곧 닿는다 ----
                int guidedWorst = 0, guidedSum = 0, randomSum = 0;
                for (int n = 1; n <= 10; n++)
                    foreach (string strategy in new[] { "guided", "random" })
                    {
                        var busy = new FakeShop("exception", true, false, 8);
                        Explore(new StringWriter(), "explore", "--port", busy.port.ToString(), "--strategy", strategy, "--seed", n.ToString(), "--steps", "400", "--replays", "0",
                            "--out", Path.Combine(folder, "busy"), "--bugs", "off");
                        int at = busy.asked.IndexOf("{\"name\":\"BoomButton\"}") + 1;
                        Check(at > 0, strategy + " finds it within 400 taps (seed " + n + ")");
                        if (strategy == "random") randomSum += at;
                        else
                        {
                            guidedSum += at;
                            guidedWorst = Math.Max(guidedWorst, at);
                        }
                    }
                if (Environment.GetEnvironmentVariable("QAPLAY_SELFTEST_SAY") != null)
                    Console.Error.WriteLine("explore, 13 elements, 10 seeds: guided " + guidedSum + " taps in all (worst " + guidedWorst + "), random " + randomSum);
                Check(guidedWorst <= 26, "guided gets to every element in about two rounds of them (13 elements, worst " + guidedWorst + ")");
                Check(guidedSum < randomSum, "and sooner than random over ten seeds (" + guidedSum + " against " + randomSum + ")");

                // ---- 설정: 고르는 방법과 횟수는 설정에서 오고, 누르지 않을 요소는 그 안쪽까지 절대 누르지 않는다 ----
                string settingsFile = Path.Combine(folder, "qaplay.json");
                File.WriteAllText(settingsFile, "{\"explore\": {\"strategy\": \"random\", \"steps\": 40, \"replays\": 0, \"avoid\": [{\"name\": \"Popup\"}, {\"text\": \"A\"}]}}");
                var careful = new FakeShop("exception", true);
                said = new StringWriter();
                code = ExploreWith(settingsFile, said, "explore", "--port", careful.port.ToString(), "--seed", seed, "--out", Path.Combine(folder, "careful"), "--bugs", "off");
                Check(said.ToString().Contains("exploring: up to 40 tap(s), seed " + seed + ", strategy random"), "the strategy and the counts come from the settings: " + said);
                Check(code == 0 && careful.tapped.Contains("OpenButton") && !careful.asked.Exists(a => a.Contains("BoomButton") || a.Contains("CloseButton") || a.Contains("Item")),
                    "what the settings say never to tap is never tapped, nor anything inside it: " + string.Join(" ", careful.asked));
                said = new StringWriter();
                ExploreWith(settingsFile, said, "explore", "--port", careful.port.ToString(), "--strategy", "guided", "--steps", "3", "--seed", seed, "--out", Path.Combine(folder, "careful"), "--bugs", "off");
                Check(said.ToString().Contains("up to 3 tap(s), seed " + seed + ", strategy guided"), "the command line wins over the settings");
                said = new StringWriter();
                Explore(said, "explore", "--port", blank.port.ToString(), "--seed", seed, "--out", Path.Combine(folder, "blank"), "--bugs", "off");
                Check(said.ToString().Contains("strategy guided"), "guided is the default");

                // ---- 탭이 게임에 전달되지 않는 프로젝트(no_input): 가려진 요소처럼 넘기지 않고 바로 멈춘다 ----
                var deaf = new FakeShop("no-input", true);
                try
                {
                    Explore(new StringWriter(), "explore", "--port", deaf.port.ToString(), "--seed", seed, "--out", Path.Combine(folder, "deaf"), "--bugs", "off");
                    Check(false, "exploring a game that taps cannot reach is refused");
                }
                catch (UsageException e) { Check(e.Message == "no_input" && deaf.asked.Count == 1, "at the first tap, with what the game said: " + e.Message + " after " + deaf.asked.Count); }

                foreach (string[] bad in new[] { new[] { "explore", "--strategy", "clever" }, new[] { "explore", "--steps", "0" }, new[] { "explore", "--depth", "0" } })
                {
                    try { Explore(new StringWriter(), bad); Check(false, "bad usage is refused: " + string.Join(" ", bad)); }
                    catch (UsageException) { }
                }
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        static int Bugs(TextWriter said, params string[] argv)
        {
            TextWriter output = Console.Out;
            Console.SetOut(said);
            try
            {
                return BugCommands.Run(new Args(argv), ProjectSettings.Load(Path.Combine(Path.GetTempPath(), "qaplay-selftest-no-settings.json")), null, Modules.None);
            }
            finally
            {
                Console.SetOut(output);
            }
        }

        // qaplay bugs explore: 재현 스텝이 없는 버그의 문제를 탐색으로 다시 찾아 스텝으로 붙인다
        static void StepsForABug()
        {
            string folder = Path.Combine(Path.GetTempPath(), "qaplay-selftest-" + Guid.NewGuid().ToString("N"));
            try
            {
                string bugs = Path.Combine(folder, "bugs");
                var store = new BugStore(bugs);
                const string log = "[Log] shop opened\n[Exception] Boom: it broke\nat Shop.Boom ()\n[Log] later\n";
                // 테스터의 제보처럼: 스텝은 비어 있고 로그만 있다
                string Report(BugStore into, string title, string kind, string logText)
                {
                    Dictionary<string, object> bug = into.Create(kind, title);
                    string id = (string)bug["id"];
                    File.WriteAllText(Path.Combine(into.FolderOf(id), "steps.yaml"), "");
                    if (logText != null) File.WriteAllText(Path.Combine(into.FolderOf(id), "log.txt"), logText);
                    return id;
                }
                string[] Command(string id, int port, string where, params string[] more)
                {
                    var argv = new List<string> { "bugs", "explore", id, "--port", port.ToString(), "--strategy", "random", "--seed", "5", "--steps", "80", "--bugs", where, "--out", Path.Combine(folder, "paths") };
                    argv.AddRange(more);
                    return argv.ToArray();
                }
                const string shortest = "---\n- reset: all\n- seed: 5\n- tapOn: { id: home.open }\n- tapOn: { name: BoomButton }\n";

                // ---- 로그에 예외가 남은 제보: 그 예외가 다시 날 때까지 탐색하고, 확인하고 줄인 경로를 스텝으로 둔다 ----
                Report(store, "팝업에서 누르면 에러", "manual", log);
                var said = new StringWriter();
                int code = Bugs(said, Command("1", new FakeShop("exception", true).port, bugs));
                string steps = File.ReadAllText(Path.Combine(bugs, "0001", "steps.yaml"));
                Check(code == 0 && steps.EndsWith(shortest), "the bug gets the shortest path found as its steps: " + said);
                Check(said.ToString().Contains("bug 0001: looking for Boom: it broke") && said.ToString().Contains("bug 0001: steps found by exploring (2 tap(s))"), "and says so: " + said);
                Check(said.ToString().Contains("stopped: found what was looked for") && !said.ToString().Contains("explored 80 tap(s)"), "exploring stops there");
                Dictionary<string, object> found = store.Load("0001");
                Check("explore".Equals(found["stepsFrom"]) && "exception|Boom|at Shop.Boom ()".Equals(found["fingerprint"]) && Convert.ToInt32(found["count"]) == 1,
                    "the bug remembers where the steps came from, and what to recognise the problem by next time");
                Check(store.All().Count == 1 && !said.ToString().Contains("registered"), "what was looked for is not registered as another bug");

                // ---- 스텝이 이미 있으면 바꾸라고 해야 바꾼다 ----
                try { Bugs(new StringWriter(), Command("1", new FakeShop("exception", true).port, bugs)); Check(false, "steps that are there are not replaced"); }
                catch (UsageException e) { Check(e.Message.Contains("already has steps") && e.Message.Contains("--replace"), "unless asked: " + e.Message); }
                Check(Bugs(new StringWriter(), Command("1", new FakeShop("exception", true).port, bugs, "--replace")) == 0, "--replace looks again");

                // ---- 알아볼 것이 없는 제보: 로그에 예외가 없고 크래시도 프리징도 아니다 ----
                string plain = Report(store, "버튼 색이 이상해요", "manual", "[Log] nothing wrong here\n");
                try { Bugs(new StringWriter(), Command(plain, new FakeShop("exception", true).port, bugs)); Check(false, "a bug with nothing to recognise is refused"); }
                catch (UsageException e) { Check(e.Message.Contains("nothing to recognise"), "with why: " + e.Message); }

                // ---- 다른 예외를 찾는 제보: 못 찾는다. 가다가 만난 문제는 여느 탐색처럼 버그로 올라간다(여기서는 이미 있는 0001로 모인다) ----
                string other = Report(store, "다른 에러", "manual", "[Exception] Other: not this one\nat Elsewhere ()\n");
                said = new StringWriter();
                code = Bugs(said, Command(other, new FakeShop("exception", true).port, bugs));
                Check(code == 1 && said.ToString().Contains("bug " + other + ": not found") && File.ReadAllText(Path.Combine(bugs, other, "steps.yaml")) == "", "what is not found leaves the bug as it was: " + said);
                Check(said.ToString().Contains("bug 0001 seen 2 times") && said.ToString().Contains("explored 80 tap(s)"), "other problems met on the way are registered as usual: " + said);

                // ---- 한 번만 나는 문제: 찾았어도 다시 나지 않으면 스텝으로 두지 않는다 ----
                string rare = Report(store, "가끔 에러", "manual", log);
                said = new StringWriter();
                code = Bugs(said, Command(rare, new FakeShop("once", true).port, bugs));
                Check(code == 1 && said.ToString().Contains("not again when replayed") && File.ReadAllText(Path.Combine(bugs, rare, "steps.yaml")) == "", "only a path that was reproduced becomes the steps: " + said);

                // ---- 자동으로 올라갔던 예외 버그(스텝이 없어짐): 제목과, 같은 버그를 가리는 값으로 알아본다 ----
                string second = Path.Combine(folder, "bugs2");
                var auto = new BugStore(second);
                string lostSteps = Report(auto, "Boom: it broke", "exception", null);
                Check(Bugs(new StringWriter(), Command(lostSteps, new FakeShop("exception", true).port, second)) == 0
                      && File.ReadAllText(Path.Combine(second, lostSteps, "steps.yaml")).EndsWith(shortest), "an exception bug is recognised by its title");

                // ---- 크래시 버그: 종류로 알아본다. 붙기만 한 게임은 연결이 닫혀도 크래시인지 멈춘 것인지 모른다: 멈춘 것으로 보고 찾았다고 하지 않는다 ----
                string crash = Report(auto, "Crash while running shop", "crash", null);
                said = new StringWriter();
                code = Bugs(said, Command(crash, new FakeShop("crash", true).port, second));
                Check(code == 1 && said.ToString().Contains("bug " + crash + ": looking for a crash") && said.ToString().Contains("stopped: the connection to the game closed")
                      && said.ToString().Contains("bug " + crash + ": not found") && File.ReadAllText(Path.Combine(second, crash, "steps.yaml")) == "",
                    "an attached game whose connection closes is stopped, not a crash: " + said);
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        // 전략만 따로: 덜 눌러 본 것 먼저
        static void Guided()
        {
            string[] both = { "a", "b" };
            for (int seed = 1; seed <= 20; seed++)
            {
                // 고른 것이 가려져 눌리지 않았으면(Tapped가 오지 않는다) 눌러 본 것으로 세지 않는다: 다른 것이 눌린 뒤에도 그것이 먼저다
                var guided = new GuidedStrategy(seed);
                guided.Begin();
                int missed = guided.Pick("screen", both);
                guided.Tapped("screen", both[1 - missed]);
                Check(guided.Pick("screen", both) == missed, "a tap that did not land is not counted as tapped (seed " + seed + ")");
                // 눌러 본 것보다 한 번도 누르지 않은 것이 먼저다. 화면이 달라도 그렇다
                guided.Tapped("screen", both[missed]);
                Check(guided.Pick("another screen", new[] { "a", "b", "c" }) == 2, "an element never tapped anywhere comes first");
                guided.Tapped("another screen", "c");
                // 모두 눌러 봤으면 이 화면에서 덜 누른 것이 먼저다
                Check(guided.Pick("another screen", new[] { "a", "c" }) == 0, "then the one tapped less on this screen");
            }
        }

        // 줄이기만 따로: 열 개 가운데 둘(c, g)이 있어야 마지막 탭(z)에서 같은 일이 난다
        static void Shrinking()
        {
            var taps = new List<Runner.Explore.Step>();
            foreach (char c in "abcdefghijz") taps.Add(new Runner.Explore.Step { line = c.ToString() });
            string Lines(List<Runner.Explore.Step> steps) => string.Join("", steps.ConvertAll(step => step.line));
            int trials = 0;
            bool Needs(List<Runner.Explore.Step> steps, string needed)
            {
                trials++;
                string lines = Lines(steps);
                foreach (char c in needed)
                    if (lines.IndexOf(c) < 0) return false;
                return true;
            }

            Check(Lines(Runner.Explore.Shrink(taps, steps => Needs(steps, "cgz"), () => true)) == "cgz", "the taps that are not needed are taken out");
            Check(trials <= 20, "in a few replays, not one per tap removed (" + trials + ")");
            trials = 0;
            Check(Lines(Runner.Explore.Shrink(taps, steps => Needs(steps, "z"), () => true)) == "z" && trials == 1, "when the last tap alone is enough, one replay finds that out");
            Check(Lines(Runner.Explore.Shrink(taps, steps => Needs(steps, "abcdefghijz"), () => true)) == "abcdefghijz", "when every tap is needed, nothing is taken out");
            // 다시 돌릴 횟수가 바닥나도 남는 것은 재현이 확인된 경로다
            trials = 0;
            string partly = Lines(Runner.Explore.Shrink(taps, steps => Needs(steps, "cgz"), () => trials < 5));
            Check(trials == 5 && partly.Contains("c") && partly.Contains("g") && partly.EndsWith("z") && partly.Length < taps.Count, "out of replays: what is left still reproduces (" + partly + ")");
        }
    }
}
