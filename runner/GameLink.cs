using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Qaplay.Runner
{
    /// <summary>
    /// 게임과의 연결을 얻는 방법(전략): 러너가 게임에 접속하거나(ToGameLink: 에디터, PC 빌드, USB로 이은 기기),
    /// 러너가 기다리고 게임이 접속한다(FromGameLink: 원격 기기, 클라우드 기기). 어느 쪽이든 연결된 소켓 하나를 내주고,
    /// 그 뒤의 일(hello, 요청과 응답, 생존 신호, Python 중계)은 같다. 설정의 connect.from이 고른다.
    /// </summary>
    abstract class GameLink
    {
        /// <summary>게임이 접속해 오는 방식에서 러너가 기다리는 포트의 기본값.</summary>
        public const int ListenPort = 27277;

        public abstract int Port { get; }

        /// <summary>사람에게 보여 줄 말: 어디로 잇는지.</summary>
        public abstract string Where { get; }

        /// <summary>
        /// 게임과의 연결 하나. 닿지 못하면 IOException. waitMs는 게임이 접속해 오기를 기다리는 방식에서 얼마나 기다릴지다.
        /// </summary>
        public abstract TcpClient Open(GameTarget target, int waitMs);

        /// <summary>러너가 띄우는 PC 빌드에 어떻게 이을지 알려 준다(실행 인자, 환경 변수).</summary>
        public abstract void Tell(ProcessStartInfo start);

        static readonly Dictionary<int, FromGameLink> s_Listening = new Dictionary<int, FromGameLink>();

        /// <summary>명령의 값(명령줄과 프로젝트 설정)에서 방법을 고른다. 방법을 가르는 조건은 여기에만 있다.</summary>
        public static GameLink From(Args args)
        {
            string from = args.Get("connect-from", Defaults.ConnectFrom);
            if (from == "runner") return new ToGameLink(args.Get("host", "127.0.0.1"), args.Int("port", Program.AgentPort));
            if (from != "game") throw new UsageException("--connect-from must be runner or game");
            int port = args.Int("connect-port", ListenPort);
            // 기다리는 포트는 이 프로세스에서 한 번만 연다: 게임은 연결이 끝날 때마다 같은 포트로 다시 접속해 온다
            lock (s_Listening)
            {
                if (!s_Listening.TryGetValue(port, out FromGameLink link)) s_Listening[port] = link = new FromGameLink(port, GameToken.Read(out _));
                return link;
            }
        }
    }

    /// <summary>러너가 게임에 접속한다. 러너는 항상 자기 쪽 포트로 접속하고, 그 포트가 게임에 닿게 하는 것은 대상이 한다(Android: adb forward).</summary>
    sealed class ToGameLink : GameLink
    {
        readonly string m_Host;

        public ToGameLink(string host, int port)
        {
            m_Host = host;
            Port = port;
        }

        public override int Port { get; }
        public override string Where => m_Host + ":" + Port;

        public override TcpClient Open(GameTarget target, int waitMs)
        {
            target.Prepare(Port);
            var game = new TcpClient { NoDelay = true };
            try
            {
                game.Connect(m_Host, Port);
                return game;
            }
            catch (SocketException e)
            {
                game.Close();
                throw new IOException("cannot reach the game at " + Where + " (is it running, in Play mode or as a QA build?): " + e.Message);
            }
        }

        public override void Tell(ProcessStartInfo start)
        {
            start.ArgumentList.Add("-qaplay-port");
            start.ArgumentList.Add(Port.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>
    /// 러너가 기다리고 게임이 접속한다. 게임은 접속하면 먼저 자기를 알린다(connect 이벤트). 토큰이 있으면 다른 기기의 접속도 받고
    /// 토큰이 맞는 게임만 들인다. 토큰이 없으면 이 PC 안에서 오는 접속만 받는다(요구사항: 기본은 localhost, 밖으로 열 때는 토큰).
    /// </summary>
    // ponytail: 암호화하지 않는다. 같은 네트워크에서 엿보는 사람은 토큰을 읽을 수 있다. 믿을 수 없는 네트워크를 지나야 하면 그때 TLS를 넣는다
    sealed class FromGameLink : GameLink
    {
        // 접속한 게임이 자기를 알릴 때까지 기다리는 시간, 그 알림의 최대 크기, 한 번 붙었던 게임이 다시 접속해 오기를 기다리는 시간
        const int GreetMs = 5000, GreetBytes = 4096, AgainMs = 10000;

        readonly int m_AskedPort;
        readonly string m_Token;
        readonly IPAddress m_Bind;
        TcpListener m_Listener;
        bool m_Seen;
        int m_TurnedAway;

        /// <param name="bind">기다릴 주소. 주지 않으면 토큰이 있을 때 모든 주소, 없을 때 이 PC 안.</param>
        public FromGameLink(int port, string token, IPAddress bind = null)
        {
            m_AskedPort = port;
            m_Token = token;
            m_Bind = bind ?? (token == null ? IPAddress.Loopback : IPAddress.Any);
        }

        public override int Port => m_Listener == null ? m_AskedPort : ((IPEndPoint)m_Listener.LocalEndpoint).Port;
        public override string Where => "port " + Port + " of this PC (the game connects to the runner)";

        void Listen()
        {
            if (m_Listener != null) return;
            var listener = new TcpListener(m_Bind, m_AskedPort);
            try
            {
                listener.Start();
            }
            catch (SocketException e)
            {
                throw new UsageException("cannot wait for the game on port " + m_AskedPort + " (is another runner using it?): " + e.Message);
            }
            m_Listener = listener;
        }

        public override TcpClient Open(GameTarget target, int waitMs)
        {
            Listen();
            // 붙어 있던 게임은 연결이 끝나면 곧바로 다시 접속해 온다. 오지 않으면 죽은 것이니 오래 기다리지 않는다
            if (m_Seen) waitMs = Math.Min(waitMs, AgainMs);
            long deadline = Environment.TickCount64 + waitMs;
            // 처음 오래 기다릴 때는 멈춘 것처럼 보이지 않게 한 번 알린다(띄운 게임이 답하는지 보는 짧은 기다림과 다시 붙을 때는 알리지 않는다)
            if (!m_Seen && waitMs > 2000 && !m_Listener.Pending())
                Console.Error.WriteLine("qaplay: waiting for the game to connect to port " + Port + " of this PC (up to " + waitMs / 1000 + " s)");
            while (true)
            {
                if (!m_Listener.Pending())
                {
                    if (Environment.TickCount64 > deadline) throw new IOException(NoGame(waitMs));
                    Thread.Sleep(20);
                    continue;
                }
                TcpClient game = m_Listener.AcceptTcpClient();
                if (Greeted(game))
                {
                    m_Seen = true;
                    game.NoDelay = true;
                    return game;
                }
                // 죽은 게임이 남긴 연결, 토큰이 틀린 게임, 게임이 아닌 것: 버리고 다음 것을 기다린다
                m_TurnedAway++;
                game.Close();
            }
        }

        string NoGame(int waitMs)
        {
            string message = "no game connected to port " + Port + " of this PC within " + (waitMs + 999) / 1000
                             + " s (is the QA build running, and does connect.host in its settings reach this PC?)";
            if (m_Token == null) message += "; without a token only a game on this PC is let in (qaplay token new, then build the game again)";
            if (m_TurnedAway > 0)
                message += "; " + m_TurnedAway + " connection(s) were turned away" + (m_Token == null ? "" : " (a game built with another token must be built again)");
            return message;
        }

        // 접속한 쪽이 먼저 자기를 알려야 한다. 그 전에는 아무것도 보내지 않는다
        bool Greeted(TcpClient game)
        {
            try
            {
                NetworkStream stream = game.GetStream();
                stream.ReadTimeout = GreetMs;
                if (!(Json.Parse(Frames.Read(stream, GreetBytes)) is Dictionary<string, object> message)) return false;
                if (!"evt".Equals(message.GetValueOrDefault("type")) || !"connect".Equals(message.GetValueOrDefault("name"))) return false;
                if (m_Token == null) return true;
                string given = (message.GetValueOrDefault("data") as Dictionary<string, object>)?.GetValueOrDefault("token") as string ?? "";
                return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(m_Token));
            }
            catch (Exception e) when (e is IOException || e is FormatException)
            {
                return false;
            }
        }

        public override void Tell(ProcessStartInfo start)
        {
            Listen(); // 띄우기 전에 열어 둔다: 게임은 뜨자마자 접속해 온다
            start.ArgumentList.Add("-qaplay-connect");
            start.ArgumentList.Add("127.0.0.1:" + Port.ToString(CultureInfo.InvariantCulture));
            if (m_Token != null) start.Environment["QAPLAY_TOKEN"] = m_Token;
        }
    }

    /// <summary>
    /// 게임이 러너에 접속할 때 내보이는 토큰. 환경 변수 QAPLAY_TOKEN(CI), 그다음 이 PC의 사용자 폴더(.qaplay/token, QAPLAY_HOME으로 바꾼다).
    /// 설정 파일(저장소)에는 넣지 않는다. Unity는 같은 곳에서 읽어 에디터의 Play에 쓰고 QA 빌드에 넣는다.
    /// </summary>
    static class GameToken
    {
        public static string DefaultFile
        {
            get
            {
                string home = Environment.GetEnvironmentVariable("QAPLAY_HOME");
                if (string.IsNullOrEmpty(home)) home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".qaplay");
                return Path.Combine(home, "token");
            }
        }

        /// <summary>토큰. 없으면 null. from은 어디서 왔는지: environment, file.</summary>
        public static string Read(out string from)
        {
            from = "environment";
            string token = Environment.GetEnvironmentVariable("QAPLAY_TOKEN");
            if (string.IsNullOrWhiteSpace(token) && File.Exists(DefaultFile))
            {
                from = "file";
                token = File.ReadAllText(DefaultFile);
            }
            if (!string.IsNullOrWhiteSpace(token)) return token.Trim();
            from = null;
            return null;
        }

        /// <summary>qaplay token [new]: 토큰이 있는지 보여 주거나 새로 만든다. 토큰 자체는 찍지 않는다. Unity의 설정 화면이 부른다.</summary>
        public static int Command(Args args)
        {
            string action = args.Paths.Count > 0 ? args.Paths[0] : "show";
            if (action != "show" && action != "new" || args.Paths.Count > 1) throw new UsageException("usage: qaplay token [new]");
            if (action == "new")
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DefaultFile));
                File.WriteAllText(DefaultFile, Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant() + "\n");
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(DefaultFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                Console.WriteLine("a new token was made: " + DefaultFile);
                Console.WriteLine("QA builds made before this carry the old token: build them again");
            }
            string token = Read(out string from);
            Console.WriteLine(token == null
                ? "token: none (the runner lets in only a game on this PC; to let other devices connect: qaplay token new)"
                : "token: set (" + (from == "environment" ? "QAPLAY_TOKEN" : DefaultFile) + ")");
            if (action == "new" && from == "environment") Console.WriteLine("note: QAPLAY_TOKEN is set and wins over the file");
            if (args.Json) Program.PrintJson(new Dictionary<string, object> { ["exists"] = token != null, ["from"] = from, ["file"] = DefaultFile });
            return 0;
        }
    }
}
