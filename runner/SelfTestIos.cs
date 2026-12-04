using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace Qaplay.Runner
{
    /// <summary>
    /// iOS 실행 대상의 검사. 실제 도구(devicectl, iproxy)와 기기 대신 가짜 도구와 가짜 게임을 쓴다:
    /// 대상이 도구를 언제 어떻게 부르는지, 앱이 죽은 것을 어떻게 아는지, 로그를 어떻게 남기는지를 본다.
    /// 도구의 명령줄 자체(XcodeTools)는 여기서 확인되지 않는다. Mac에서 기기로 확인한다(docs/ios.md).
    /// </summary>
    static class IosSelfTest
    {
        static void Check(bool condition, string what)
        {
            if (!condition) throw new InvalidOperationException("selftest failed: " + what);
        }

        sealed class FakeRun : IToolRun
        {
            public bool exited, disposed;
            public int code;
            public string said = "";

            public bool HasExited => exited;
            public int? ExitCode => exited ? code : (int?)null;
            public string Said => said;
            public void Dispose() => disposed = true;
        }

        /// <summary>가짜 adb: 받은 명령을 적고, 로그와 권한 목록은 정해 둔 것을 돌려준다.</summary>
        sealed class FakeAdb : AndroidTools
        {
            public readonly List<string> calls = new List<string>();
            public string logcat = "";
            /// <summary>pidof가 돌려줄 것(앱의 프로세스 번호, 떠 있지 않으면 빈 것). 부를 때마다 묻는다.</summary>
            public Func<string> pidof = () => "1234\n";

            public override string Run(params string[] arguments)
            {
                string line = string.Join(" ", arguments);
                calls.Add(line);
                if (line.EndsWith("logcat -d", StringComparison.Ordinal)) return logcat;
                if (line.Contains("pidof")) return pidof();
                if (line.Contains("dumpsys package")) return "requested permissions:\n  android.permission.CAMERA\ninstall permissions:\n";
                return "";
            }
        }

        sealed class FakeTools : IosTools
        {
            public readonly List<string> calls = new List<string>();
            public FakeRun forward, app;
            /// <summary>다음에 띄우는 앱이 뜨자마자 끝나게 한다(종료 코드와 도구가 한 말).</summary>
            public int? diesWith;
            public string diesSaying = "";

            public override List<Device> Devices() => new List<Device>();
            public override bool Installed(string udid, string bundle) => true;

            public override IToolRun Forward(string udid, int localPort, int devicePort)
            {
                calls.Add("forward " + udid + " " + localPort + ":" + devicePort);
                return forward = new FakeRun();
            }

            public override IToolRun Launch(string udid, string bundle, string logPath)
            {
                calls.Add("launch " + udid + " " + bundle);
                File.WriteAllText(logPath, "a line the game printed\n");
                return app = new FakeRun { exited = diesWith != null, code = diesWith ?? 0, said = diesSaying };
            }
        }

        // 가짜 게임: 접속마다 hello 하나에 답하고 상대가 끊을 때까지 둔다
        static TcpListener FakeGame()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            new Thread(() =>
            {
                try
                {
                    while (true)
                    {
                        TcpClient client = listener.AcceptTcpClient();
                        Stream stream = client.GetStream();
                        Frames.Read(stream);
                        Frames.Write(stream, "{\"type\":\"res\",\"id\":1,\"ok\":true,\"result\":{\"app\":\"fake\"}}");
                    }
                }
                catch (Exception e) when (e is SocketException || e is IOException || e is ObjectDisposedException)
                {
                    // 검사가 끝나 닫았다
                }
            }) { IsBackground = true }.Start();
            return listener;
        }

        public static void Run()
        {
            string folder = Path.Combine(Path.GetTempPath(), "qaplay-selftest-" + Guid.NewGuid().ToString("N"));
            TcpListener game = FakeGame();
            try
            {
                Directory.CreateDirectory(folder);
                int gamePort = ((IPEndPoint)game.LocalEndpoint).Port;
                GameTarget Pick(params string[] argv) => GameTarget.From(new Args(argv), GameLink.From(new Args(argv)), null);

                // ---- 대상 고르기: --platform ios ----
                GameTarget ios = Pick("run", "--platform", "ios", "--device", "00008110-000A", "--package", "com.game");
                Check(ios is IosTarget && ios.CanLaunch, "--platform ios with a device and a bundle ID: an iOS app the runner starts");
                GameTarget attached = Pick("run", "--platform", "ios", "--device", "00008110-000A");
                Check(attached is IosTarget && !attached.CanLaunch, "without a bundle ID: attach to the app running on the device");
                Check(Pick("run", "--device", "emulator-5554", "--adb", Path.Combine(folder, "adb")) is AndroidTarget, "a device without --platform is still Android");
                foreach (string[] bad in new[] { new[] { "run", "--platform", "tv", "--device", "x" }, new[] { "run", "--platform", "ios", "--package", "com.game" } })
                {
                    try { Pick(bad); Check(false, "a target that makes no sense is refused: " + string.Join(" ", bad)); }
                    catch (UsageException) { }
                }

                // ---- 포트 잇기: 접속할 때마다 불려도 한 번만 잇고, 끊겼으면 다시 잇는다 ----
                var tools = new FakeTools();
                var args = new Args(new[] { "run", "--artifacts", folder, "--launch-seconds", "2" });
                Func<AgentClient> connect = () => new AgentClient(new TcpClient("127.0.0.1", gamePort), 500);
                var target = new IosTarget(tools, "00008110-000A", "com.game", new GameTarget.Launching(args, GameLink.From(args), connect));
                target.Prepare(27275);
                target.Prepare(27275);
                Check(string.Join(",", tools.calls) == "forward 00008110-000A 27275:" + Defaults.AgentPort, "the port is forwarded once, to the agent's port on the device");
                FakeRun first = tools.forward;
                first.exited = true;
                target.Prepare(27275);
                Check(tools.calls.Count == 2 && first.disposed && tools.forward != first, "a forward that ended is started again");

                // ---- 띄우기: 앱을 띄우고 에이전트가 답할 때까지 기다린다 ----
                tools.calls.Clear();
                target.Launch();
                Check(string.Join(",", tools.calls) == "launch 00008110-000A com.game" && !target.HasExited && !target.LooksCrashed(), "the app is started and answers");

                // ---- 크래시: 앱의 콘솔을 쥔 도구가 끝났으면 앱이 끝난 것이다. 로그를 남기고 어떻게 끝났는지 적는다 ----
                FakeRun app = tools.app;
                app.exited = true;
                app.code = 11;
                Check(target.HasExited && target.LooksCrashed(), "the app is gone when its console ended");
                string saved = target.Stop("rule.crash.log", true);
                Check(saved == Path.Combine(folder, "rule.crash.log") && File.ReadAllText(saved).Contains("a line the game printed"), "what the game printed is saved under the name asked for");
                Check(target.ExitNote != null && target.ExitNote.Contains("11") && app.disposed, "how it ended is noted, and the console is let go");
                Check(target.Stop("again.log", false) == null && !target.HasExited, "nothing is left to stop");

                // ---- 다시 띄우기(크래시 뒤): 앞의 기록은 지운다 ----
                target.Launch();
                Check(target.ExitNote == null && tools.app != app, "started again from a clean state");
                Check(target.Stop(null, false) == null && tools.app.disposed, "stopping without a log name saves nothing");

                // ---- 뜨지 못한 앱: 도구가 한 말을 그대로 알린다. 한 말이 없으면 종료 코드 ----
                Func<AgentClient> nobody = () => throw new IOException("nobody is there");
                var broken = new IosTarget(tools, "00008110-000A", "com.missing", new GameTarget.Launching(args, GameLink.From(args), nobody));
                tools.diesWith = 1;
                tools.diesSaying = "The application is not installed";
                try { broken.Launch(); Check(false, "an app that is not there cannot be started"); }
                catch (UsageException e) { Check(e.Message.Contains("com.missing") && e.Message.Contains("not installed"), "the tool's words are passed on: " + e.Message); }
                tools.diesSaying = "";
                tools.diesWith = 3;
                try { broken.Launch(); Check(false, "an app that ends at once is reported"); }
                catch (IOException e) { Check(e.Message.Contains("exit code 3"), "with the exit code: " + e.Message); }

                // ---- 붙기만 하는 대상: 띄우지도 끝내지도 않는다 ----
                tools.calls.Clear();
                var watching = new IosTarget(tools, "00008110-000A", null, new GameTarget.Launching(args, GameLink.From(args), connect));
                watching.Launch();
                Check(tools.calls.Count == 0 && watching.Stop("x.log", false) == null, "an attached target starts and stops nothing");

                // ---- 띄워 둔 도구(실제 프로세스): 한 말을 파일에 쌓고, 끝난 것과 마지막 말을 안다 ----
                string toolLog = Path.Combine(folder, "tool.log");
                string[] shell = OperatingSystem.IsWindows() ? new[] { "cmd", "/c", "echo out&& echo err 1>&2&& exit 7" } : new[] { "/bin/sh", "-c", "echo out; echo err 1>&2; exit 7" };
                using (var tool = new ToolProcess(shell[0], toolLog, shell[1], shell[2]))
                {
                    long deadline = Environment.TickCount64 + 10000;
                    while (!(tool.HasExited && tool.Said.Contains("out") && tool.Said.Contains("err")) && Environment.TickCount64 < deadline) Thread.Sleep(20);
                    Check(tool.HasExited && tool.ExitCode == 7, "a tool that ended is seen, with its exit code");
                    Check(tool.Said.Contains("out") && tool.Said.Contains("err"), "what it said on both channels is kept: " + tool.Said);
                    string logged = new StreamReader(new FileStream(toolLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)).ReadToEnd();
                    Check(logged.Contains("out") && logged.Contains("err"), "and written to the log while it runs");
                }
                try { new ToolProcess(Path.Combine(folder, "no-such-tool"), null).Dispose(); Check(false, "a tool that is not there is reported"); }
                catch (UsageException e) { Check(e.Message.StartsWith("cannot run "), "with what could not be run"); }

                // ---- 기기 목록: devicectl의 JSON에서 UDID, 이름, 쓸 수 있는지 ----
                string json = ("{'devices': ["
                               + "{'identifier': 'A', 'hardwareProperties': {'udid': '00008110-000A', 'marketingName': 'iPhone 15', 'platform': 'iOS'},"
                               + " 'deviceProperties': {'name': 'QA iPhone'}, 'connectionProperties': {'pairingState': 'paired', 'tunnelState': 'disconnected', 'transportType': 'wired'}},"
                               + "{'hardwareProperties': {'udid': '00008030-000B', 'marketingName': 'iPad Air'}, 'connectionProperties': {'pairingState': 'paired', 'tunnelState': 'unavailable'}},"
                               + "{'hardwareProperties': {'udid': '00008030-000C'}, 'deviceProperties': {'name': 'New'}, 'connectionProperties': {'pairingState': 'unpaired', 'tunnelState': 'disconnected'}},"
                               + "{'deviceProperties': {'name': 'not a device'}}]}").Replace('\'', '"');
                List<IosTools.Device> devices = XcodeTools.ParseDevices((Dictionary<string, object>)Json.Parse(json));
                Check(devices.Count == 3 && devices[0].udid == "00008110-000A" && devices[0].name == "QA iPhone" && devices[0].ready,
                    "a paired device on a cable is ready even before a tunnel is up");
                Check(!devices[1].ready && devices[1].state == "unavailable" && devices[1].name == "iPad Air", "one that cannot be reached is not, and is named by its model");
                Check(!devices[2].ready && devices[2].state == "unpaired", "one that is not paired is not");
                Check(XcodeTools.ParseDevices(new Dictionary<string, object>()).Count == 0, "no devices at all");
                Check(IosTools.Only(devices) == "00008110-000A", "the one device that is ready is picked");
                try { IosTools.Only(devices.GetRange(1, 2)); Check(false, "no ready device is reported"); }
                catch (UsageException e) { Check(e.Message.StartsWith("no iOS device is connected (iPad Air is unavailable)"), "with what to do: " + e.Message); }
                devices.Add(new IosTools.Device { udid = "00008110-000D", ready = true });
                try { IosTools.Only(devices); Check(false, "two devices are not guessed between"); }
                catch (UsageException e) { Check(e.Message.Contains("(00008110-000A, 00008110-000D)") && e.Message.Contains("--device"), "the message lists them and says how to pick"); }

                // ---- 설정: target.kind가 ios이면 기기는 iOS다. 명령줄에 다른 대상을 주면 쓰지 않는다 ----
                string file = Path.Combine(folder, "qaplay.json");
                File.WriteAllText(file, "{\"target\": {\"kind\": \"ios\", \"package\": \"com.game\", \"device\": \"00008110-000A\"}}");
                Args With(params string[] argv)
                {
                    var given = new Args(argv);
                    ProjectSettings.Load(file).ApplyTo(given);
                    return given;
                }
                Args fromSettings = With("run");
                Check(fromSettings.Get("platform", null) == "ios" && fromSettings.Get("package", null) == "com.game" && fromSettings.Get("device", null) == "00008110-000A",
                    "an ios target gives the platform, the bundle ID and the device");
                Check(GameTarget.From(fromSettings, GameLink.From(fromSettings), null) is IosTarget, "and that picks the iOS target");
                Args android = With("run", "--platform", "android", "--device", "emulator-5554");
                Check(android.Get("package", null) == null && android.Get("platform", null) == "android", "an Android device on the command line drops the ios values");
                Check(With("run", "--app", "Game.exe").Get("device", null) == null, "--app on the command line drops the ios target");

                // ---- Android도 도구를 받는다: 포트 잇기, 처음 상태에서 띄우기, 크래시 판정, 로그 남기기 ----
                var adb = new FakeAdb();
                var phone = new AndroidTarget(adb, "emulator-5554", "com.game", new GameTarget.Launching(args, GameLink.From(args), connect));
                phone.Prepare(27275);
                Check(adb.calls[0] == "-s emulator-5554 forward tcp:27275 tcp:" + Defaults.AgentPort, "the port is forwarded to the agent's port on the device");
                phone.Launch();
                int cleared = adb.calls.IndexOf("-s emulator-5554 logcat -c"), stopped = adb.calls.IndexOf("-s emulator-5554 shell am force-stop com.game");
                int started = adb.calls.IndexOf("-s emulator-5554 shell monkey -p com.game -c android.intent.category.LAUNCHER 1");
                Check(cleared > 0 && cleared < stopped && stopped < started, "the log is cleared and the app stopped before it is started: " + string.Join(" | ", adb.calls));
                Check(adb.calls.Exists(c => c.Contains("pm grant com.game android.permission.CAMERA")), "the permissions it asks for are given first (no dialog over the game)");
                Check(!phone.LooksCrashed(), "an app that left no crash in the log has not crashed");
                Check(!phone.HasExited, "an app that is running has not exited");
                adb.pidof = () => "";
                Check(phone.HasExited, "an app whose process is gone has exited (serve reports it)");
                adb.pidof = () => "1234\n";
                adb.logcat = "I/Unity: started\nE/AndroidRuntime: FATAL EXCEPTION: main\n";
                Check(phone.LooksCrashed(), "a FATAL EXCEPTION in the log is a crash");
                adb.calls.Clear();
                string phoneLog = phone.Stop("rule.crash.log", true);
                Check(phoneLog == Path.Combine(folder, "rule.crash.log") && File.ReadAllText(phoneLog).Contains("FATAL EXCEPTION"), "the device log is saved under the name asked for");
                Check(adb.calls[^1] == "-s emulator-5554 shell am force-stop com.game", "and the app is stopped");
                var watchingPhone = new AndroidTarget(adb, "emulator-5554", null, new GameTarget.Launching(args, GameLink.From(args), connect));
                adb.calls.Clear();
                watchingPhone.Launch();
                Check(adb.calls.Count == 0 && watchingPhone.Stop("x.log", false) == null, "without a package it only attaches");
                Check(!watchingPhone.HasExited, "and an app it did not start is never said to have exited");

                // ---- 뜨다가 죽은 앱: launch-seconds를 다 기다리지 않고 바로 알린다. 뜨기 전(프로세스가 아직 없을 때)은 죽은 것이 아니다 ----
                int asked = 0;
                adb.pidof = () => (++asked) switch { 1 => "", 2 => "1234\n", _ => "" };
                var dying = new AndroidTarget(adb, "emulator-5554", "com.game", new GameTarget.Launching(args, GameLink.From(args), nobody));
                long began = Environment.TickCount64;
                try { dying.Launch(); Check(false, "an app that dies while starting is reported"); }
                catch (IOException e)
                {
                    Check(e.Message.Contains("exited while starting") && Environment.TickCount64 - began < 1500,
                        "at once, not after launch-seconds: " + e.Message + " (" + (Environment.TickCount64 - began) + " ms)");
                }
            }
            finally
            {
                game.Stop();
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }
    }
}
