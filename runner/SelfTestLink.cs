using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace Qaplay.Runner
{
    /// <summary>연결 방향의 검사: 방법 고르기, 러너가 기다리고 (가짜) 게임이 접속해 오는 길, 토큰.</summary>
    static class LinkSelfTest
    {
        static void Check(bool condition, string what)
        {
            if (!condition) throw new InvalidOperationException("selftest failed: " + what);
        }

        // 가짜 게임: 러너에 접속해 greeting을 보낸다. app이 있으면 hello와 그다음 요청 하나에 답한다(hello의 app으로 누구인지 알린다)
        static void Dial(int port, byte[] greeting, string app)
        {
            var game = new TcpClient("127.0.0.1", port);
            Stream stream = game.GetStream();
            stream.Write(greeting, 0, greeting.Length);
            if (app == null) return;
            new Thread(() =>
            {
                try
                {
                    Frames.Read(stream);
                    Frames.Write(stream, "{\"type\":\"res\",\"id\":1,\"ok\":true,\"result\":{\"app\":\"" + app + "\"}}");
                    Frames.Read(stream);
                    Frames.Write(stream, "{\"type\":\"res\",\"id\":2,\"ok\":true,\"result\":{}}");
                    Frames.Read(stream); // 상대가 끊을 때까지 기다린다
                }
                catch (IOException)
                {
                    // 상대가 끊었다
                }
            }) { IsBackground = true }.Start();
        }

        static byte[] Frame(string json)
        {
            var stream = new MemoryStream();
            Frames.Write(stream, json);
            return stream.ToArray();
        }

        static byte[] Greeting(string token) =>
            Frame("{\"type\":\"evt\",\"name\":\"connect\",\"data\":{" + (token == null ? "" : "\"token\":\"" + token + "\"") + "}}");

        // 기다리기 시작하고 그 포트를 돌려준다(러너가 PC 빌드를 띄울 때와 같은 길)
        static int Listening(GameLink link, out ProcessStartInfo told)
        {
            told = new ProcessStartInfo("game.exe");
            link.Tell(told);
            return link.Port;
        }

        public static void Run()
        {
            // ---- 방법 고르기 ----
            GameLink direct = GameLink.From(new Args(new[] { "run" }));
            Check(direct is ToGameLink && direct.Port == Defaults.AgentPort, "by default the runner connects to the game");
            Listening(direct, out ProcessStartInfo toldDirect);
            Check(string.Join(" ", toldDirect.ArgumentList) == "-qaplay-port 27275", "a PC build is told the port to listen on");
            GameLink waiting = GameLink.From(new Args(new[] { "run", "--connect-from", "game", "--connect-port", "27399" }));
            Check(waiting is FromGameLink && waiting.Port == 27399, "--connect-from game: the runner waits for the game");
            Check(GameLink.From(new Args(new[] { "run", "--connect-from", "game" })).Port == GameLink.ListenPort, "on its own port by default");
            try { GameLink.From(new Args(new[] { "run", "--connect-from", "both" })); Check(false, "a wrong direction is refused"); }
            catch (UsageException) { }

            // ---- 토큰 없이: 이 PC 안의 게임이 접속해 온다. 이어진 뒤는 같다 ----
            var local = new FromGameLink(0, null);
            int port = Listening(local, out ProcessStartInfo toldLocal);
            Check(string.Join(" ", toldLocal.ArgumentList) == "-qaplay-connect 127.0.0.1:" + port, "a PC build is told where the runner waits");
            Dial(port, Greeting(null), "first");
            using (var client = new AgentClient(local.Open(null, 3000), 500))
            {
                Check("first".Equals(client.Info["app"]), "the game that connected answers hello");
                Check(true.Equals(client.Request("get", null)["ok"]), "requests and responses are the same after connecting");
            }
            // 연결이 끝나면 게임은 같은 포트로 다시 접속해 온다
            Dial(port, Greeting(null), "again");
            using (var client = new AgentClient(local.Open(null, 3000), 500))
                Check("again".Equals(client.Info["app"]), "the same port takes the next connection");
            // 아무도 오지 않으면 얼마나 기다렸는지와 무엇을 볼지 알린다
            try { local.Open(null, 200); Check(false, "nobody connected"); }
            catch (IOException e) { Check(e.Message.StartsWith("no game connected to port " + port) && e.Message.Contains("qaplay token new"), "waiting ends with what to check: " + e.Message); }

            // ---- 토큰: 맞는 게임만 들인다. 틀린 토큰, 토큰 없음, 게임이 아닌 것, 터무니없이 큰 첫 프레임은 버리고 다음 것을 기다린다 ----
            var guarded = new FromGameLink(0, "secret", IPAddress.Loopback);
            port = Listening(guarded, out ProcessStartInfo toldGuarded);
            Check(toldGuarded.Environment["QAPLAY_TOKEN"] == "secret", "a PC build the runner starts gets the token through the environment, not the command line");
            Dial(port, Greeting("nope"), null);
            Dial(port, Greeting(null), null);
            Dial(port, Frame("{\"type\":\"req\",\"id\":1,\"cmd\":\"hello\"}"), null);
            Dial(port, new byte[] { 0x7f, 0xff, 0xff, 0xff }, null);
            Dial(port, Greeting("secret"), "right");
            using (var client = new AgentClient(guarded.Open(null, 3000), 500))
                Check("right".Equals(client.Info["app"]), "only the game with the right token is let in");
            Dial(port, Greeting("nope"), null);
            try { guarded.Open(null, 300); Check(false, "a wrong token is never let in"); }
            catch (IOException e) { Check(e.Message.Contains("5 connection(s) were turned away") && e.Message.Contains("another token"), "and the message says they were turned away: " + e.Message); }

            // ---- 토큰을 두는 곳: 환경 변수가 먼저, 그다음 사용자 폴더. 설정 파일에는 없다 ----
            string folder = Path.Combine(Path.GetTempPath(), "qaplay-selftest-" + Guid.NewGuid().ToString("N"));
            string oldHome = Environment.GetEnvironmentVariable("QAPLAY_HOME"), oldToken = Environment.GetEnvironmentVariable("QAPLAY_TOKEN");
            TextWriter output = Console.Out;
            try
            {
                Console.SetOut(TextWriter.Null);
                Environment.SetEnvironmentVariable("QAPLAY_HOME", Path.Combine(folder, "home"));
                Environment.SetEnvironmentVariable("QAPLAY_TOKEN", null);
                Check(GameToken.Read(out string from) == null && from == null, "no token at first");
                Check(GameToken.Command(new Args(new[] { "token", "new" })) == 0, "qaplay token new");
                string made = GameToken.Read(out from);
                Check(made != null && made.Length == 48 && from == "file" && File.Exists(Path.Combine(folder, "home", "token")), "the new token is kept in the user folder");
                GameToken.Command(new Args(new[] { "token", "new" }));
                Check(GameToken.Read(out _) != made, "a new one replaces it");
                Environment.SetEnvironmentVariable("QAPLAY_TOKEN", " from-ci \n");
                Check(GameToken.Read(out from) == "from-ci" && from == "environment", "QAPLAY_TOKEN wins over the file");
                try { GameToken.Command(new Args(new[] { "token", "show", "extra" })); Check(false, "bad usage is refused"); }
                catch (UsageException) { }
            }
            finally
            {
                Console.SetOut(output);
                Environment.SetEnvironmentVariable("QAPLAY_HOME", oldHome);
                Environment.SetEnvironmentVariable("QAPLAY_TOKEN", oldToken);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }
    }
}
