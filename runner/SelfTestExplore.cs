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
            readonly string m_Boom; // exception, crash
            readonly bool m_HasReset, m_Empty;
            bool m_Popup;
            public readonly List<string> tapped = new List<string>();
            /// <summary>tap으로 받은 셀렉터들(JSON).</summary>
            public readonly List<string> asked = new List<string>();
            public readonly int port;

            public FakeShop(string boom, bool hasReset, bool empty = false)
            {
                m_Boom = boom;
                m_HasReset = hasReset;
                m_Empty = empty;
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
                    var request = (Dictionary<string, object>)Json.Parse(Frames.Read(stream));
                    object id = request["id"];
                    void Ok(object result) => Frames.Write(stream, Json.Write(new Dictionary<string, object> { ["type"] = "res", ["id"] = id, ["ok"] = true, ["result"] = result }));
                    void Fail(string code) => Frames.Write(stream, Json.Write(new Dictionary<string, object>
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
                            UiNode node = UiFinder.FindOne(Screen(), Selector((Dictionary<string, object>)args["selector"])).node;
                            // 팝업이 떠 있으면 뒤의 것은 가려져 눌리지 않는다
                            if (m_Popup && node.name != "BoomButton" && node.name != "CloseButton") { Fail("not_tappable"); break; }
                            tapped.Add(node.name);
                            if (node.name == "OpenButton") m_Popup = true;
                            if (node.name == "CloseButton") m_Popup = false;
                            if (node.name == "BoomButton")
                            {
                                if (m_Boom == "crash") return; // 답하지 않고 연결을 끊는다
                                Frames.Write(stream, "{\"type\":\"evt\",\"name\":\"exception\",\"data\":{\"message\":\"Boom: it broke\",\"stack\":\"at Shop.Boom ()\\n\"}}");
                            }
                            Ok(empty);
                            break;
                        }
                        default: // hello, seed, get
                            Ok(empty);
                            break;
                    }
                }
            }
        }

        static int Explore(TextWriter said, params string[] argv)
        {
            TextWriter output = Console.Out;
            Console.SetOut(said);
            try
            {
                return Runner.Explore.Run(new Args(argv));
            }
            finally
            {
                Console.SetOut(output);
            }
        }

        public static void Run()
        {
            string folder = Path.Combine(Path.GetTempPath(), "qaplay-selftest-" + Guid.NewGuid().ToString("N"));
            try
            {
                // ---- 예외: 팝업을 열고 "펑"을 눌러야 난다. 거기까지의 길을 규칙 파일로 남긴다 ----
                var shop = new FakeShop("exception", true);
                var said = new StringWriter();
                string found = Path.Combine(folder, "a");
                int code = Explore(said, "explore", "--port", shop.port.ToString(), "--seed", "3", "--steps", "80", "--out", found);
                string file = Path.Combine(found, "explore-1-exception.yaml");
                Check(code == 1 && File.Exists(file), "an exception is found and saved; exit code 1: " + said);
                string text = File.ReadAllText(file);
                string[] lines = text.TrimEnd().Split('\n');
                Check(lines[0] == "# found by qaplay explore (seed 3, strategy random): exception" && text.Contains("# Boom: it broke\n# at Shop.Boom ()\n"),
                    "the file says how it was found and what happened");
                Check(text.Contains("name: \"explore: exception: Boom: it broke\"\n---\n- reset: all\n- seed: 3\n"), "the path starts from the first state, with the seed");
                Check(lines[lines.Length - 1] == "- tapOn: { name: BoomButton }", "and ends with the tap that broke the game: " + lines[lines.Length - 1]);
                Check(text.Contains("- tapOn: { id: home.open }"), "an element with an ID is written by its ID");
                Rule rule = RuleReader.Read(text);
                Check(rule.name == "explore: exception: Boom: it broke", "the file is a rule that qaplay run reads");
                Check(!shop.tapped.Contains("Hidden") && !shop.tapped.Contains("Disabled"), "what is hidden or disabled is never tapped");
                Check(shop.tapped.Contains("Item") && shop.tapped.FindAll(name => name == "BoomButton").Count == 1, "the element that broke the game is not tapped again");
                Check(said.ToString().Contains("finding 1: exception after ") && said.ToString().Contains("explored 80 tap(s): 1 finding(s) in " + found),
                    "the output tells what was found: " + said);
                Check(!Directory.Exists(Path.Combine(found, "..", "b")), "nothing else is written");

                // 같은 시드면 같은 것을 누른다
                var again = new FakeShop("exception", true);
                Explore(new StringWriter(), "explore", "--port", again.port.ToString(), "--seed", "3", "--steps", "80", "--out", Path.Combine(folder, "again"));
                Check(File.ReadAllText(Path.Combine(folder, "again", "explore-1-exception.yaml")) == text && string.Join(",", again.tapped) == string.Join(",", shop.tapped),
                    "the same seed taps the same things");
                var other = new FakeShop("exception", true);
                Explore(new StringWriter(), "explore", "--port", other.port.ToString(), "--seed", "4", "--steps", "80", "--out", Path.Combine(folder, "other"));
                Check(string.Join(",", other.tapped) != string.Join(",", shop.tapped), "another seed taps other things");

                // 이름과 글자가 같은 요소는 순서로 가른다
                Check(shop.asked.Contains("{\"name\":\"Item\",\"within\":{\"name\":\"Canvas\"},\"index\":0}") && shop.asked.Contains("{\"name\":\"Item\",\"within\":{\"name\":\"Canvas\"},\"index\":1}"),
                    "elements that look the same are told apart by their order: " + string.Join(" ", shop.asked));

                // ---- 되돌릴 방법이 없는 게임에 붙었을 때: 이어서 누르고, 처음 상태가 아니라고 파일에 적는다 ----
                var stateful = new FakeShop("exception", false);
                said = new StringWriter();
                Explore(said, "explore", "--port", stateful.port.ToString(), "--seed", "3", "--steps", "80", "--out", Path.Combine(folder, "noreset"));
                text = File.ReadAllText(Path.Combine(folder, "noreset", "explore-1-exception.yaml"));
                Check(text.Contains("# note: the game has no reset and the runner did not start it") && !text.Contains("- reset"), "a path that may not start from the first state says so");

                // ---- 크래시: 연결이 끊긴다. 붙기만 한 게임은 다시 띄울 수 없어 거기서 멈춘다 ----
                var crashing = new FakeShop("crash", true);
                said = new StringWriter();
                code = Explore(said, "explore", "--port", crashing.port.ToString(), "--seed", "3", "--steps", "80", "--out", Path.Combine(folder, "crash"));
                text = File.ReadAllText(Path.Combine(folder, "crash", "explore-1-crash.yaml"));
                Check(code == 1 && text.TrimEnd().EndsWith("- tapOn: { name: BoomButton }"), "a crash is saved with the tap that was in flight");
                Check(said.ToString().Contains("stopped: the game is gone and the runner did not start it"), "and exploring stops with what to do: " + said);

                // ---- 누를 것이 없는 화면: 찾은 것 없이 끝난다 ----
                var blank = new FakeShop("exception", true, true);
                said = new StringWriter();
                code = Explore(said, "explore", "--port", blank.port.ToString(), "--out", Path.Combine(folder, "blank"));
                Check(code == 0 && said.ToString().Contains("stopped: nothing left to tap") && said.ToString().Contains("explored 0 tap(s): 0 finding(s)") && !Directory.Exists(Path.Combine(folder, "blank")),
                    "nothing to tap: no findings, exit code 0: " + said);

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
    }
}
