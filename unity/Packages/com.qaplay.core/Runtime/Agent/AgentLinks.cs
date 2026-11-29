using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace Qaplay.Agent
{
    /// <summary>
    /// 러너와의 연결을 얻는 방법(전략). 게임이 기다리고 러너가 접속하거나(ListenLink), 러너가 기다리고 게임이 접속한다(DialLink).
    /// 연결 뒤의 일(프레임, 세션, 생존 신호)은 어느 쪽이든 같다: AgentServer가 맡는다. protocol/README.md 1절.
    /// </summary>
    public interface IAgentLink
    {
        /// <summary>기다리는 포트, 또는 접속할 러너의 포트.</summary>
        int Port { get; }

        /// <summary>로그에 적을 말.</summary>
        string Describe { get; }

        /// <summary>다음 연결이 생길 때까지 기다린다(별도 스레드에서 부른다). 닫았으면 예외.</summary>
        TcpClient Next();

        void Close();
    }

    /// <summary>게임이 기다리고 러너가 접속한다: 에디터, PC 빌드, USB로 이은 기기. 이 기기 안(127.0.0.1)에서 오는 접속만 받는다.</summary>
    public sealed class ListenLink : IAgentLink
    {
        readonly TcpListener m_Listener;

        /// <summary>포트를 열 수 없으면 SocketException. 0을 주면 운영체제가 고른다.</summary>
        public ListenLink(int port)
        {
            m_Listener = new TcpListener(IPAddress.Loopback, port);
            m_Listener.Start();
            Port = ((IPEndPoint)m_Listener.LocalEndpoint).Port;
        }

        public int Port { get; }
        public string Describe => "listening on 127.0.0.1:" + Port;
        public TcpClient Next() => m_Listener.AcceptTcpClient();
        public void Close() => m_Listener.Stop();
    }

    /// <summary>
    /// 러너가 기다리고 게임이 접속한다: USB로 잇지 못하는 원격 기기와 클라우드 기기. 러너가 아직 없거나 연결이 끝나면 다시 접속을 건다.
    /// 접속하면 게임이 먼저 자기를 알린다(connect 이벤트, 토큰이 있으면 함께): 러너는 아무나 접속할 수 있는 포트를 열고 있기 때문이다.
    /// </summary>
    // ponytail: 암호화하지 않는다. 같은 네트워크에서 엿보는 사람은 토큰을 읽을 수 있다. 믿을 수 없는 네트워크를 지나야 하면 그때 TLS를 넣는다
    public sealed class DialLink : IAgentLink
    {
        public const int RetryMs = 500, ConnectMs = 3000;

        readonly string m_Host, m_Token;
        volatile bool m_Closed;
        bool m_Tried;

        public DialLink(string host, int port, string token)
        {
            m_Host = host;
            Port = port;
            m_Token = token;
        }

        public int Port { get; }
        public string Describe => "connecting to the runner at " + m_Host + ":" + Port + (m_Token == null ? "" : " (with a token)");

        public TcpClient Next()
        {
            while (!m_Closed)
            {
                if (m_Tried) Thread.Sleep(RetryMs);
                m_Tried = true;
                var client = new TcpClient();
                try
                {
                    // 닿지 않는 주소에 오래 매달리지 않는다
                    IAsyncResult connecting = client.BeginConnect(m_Host, Port, null, null);
                    if (!connecting.AsyncWaitHandle.WaitOne(ConnectMs)) throw new TimeoutException();
                    client.EndConnect(connecting);
                    var data = new Dictionary<string, object>();
                    if (m_Token != null) data["token"] = m_Token;
                    byte[] frame = AgentServer.Frame(Json.Write(new Dictionary<string, object> { ["type"] = "evt", ["name"] = "connect", ["data"] = data }));
                    client.GetStream().Write(frame, 0, frame.Length);
                    return client;
                }
                catch (Exception)
                {
                    client.Close(); // 러너가 아직 없다
                }
            }
            throw new ObjectDisposedException(nameof(DialLink));
        }

        public void Close() => m_Closed = true;
    }

    /// <summary>이 게임이 러너와 어떻게 이을지를 실행 인자, 환경 변수, 설정에서 고른다.</summary>
    public static class AgentLinks
    {
        /// <summary>
        /// 고른 방법. 앞의 것이 이긴다: 실행 인자 -qaplay-connect HOST:PORT(게임이 접속), -qaplay-port N(게임이 기다림),
        /// 환경 변수 QAPLAY_CONNECT, QAPLAY_PORT, 설정의 connect, 그리고 기본(27275에서 기다림).
        /// host가 null이면 그 포트에서 기다린다.
        /// </summary>
        public static (string host, int port) Choose(string[] args, Func<string, string> environment, Dictionary<string, object> settings)
        {
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "-qaplay-connect" && Address(args[i + 1], out (string, int) runner)) return runner;
                if (args[i] == "-qaplay-port" && int.TryParse(args[i + 1], out int port)) return (null, port);
            }
            if (Address(environment("QAPLAY_CONNECT"), out (string, int) fromEnv)) return fromEnv;
            if (int.TryParse(environment("QAPLAY_PORT"), out int envPort)) return (null, envPort);
            try
            {
                (string host, int port)? runner = AgentSettings.Runner(settings);
                if (runner != null) return runner.Value;
            }
            catch (FormatException e)
            {
                // 러너에 접속하지 못하는 것보다, 기다리는 쪽이 낫다: USB로는 붙을 수 있다
                UnityEngine.Debug.LogWarning("[qaplay] the connect setting is wrong, the agent listens instead: " + e.Message);
            }
            return (null, AgentServer.DefaultPort);
        }

        static bool Address(string text, out (string, int) address)
        {
            address = default;
            int colon = text == null ? -1 : text.LastIndexOf(':');
            if (colon <= 0 || !int.TryParse(text.Substring(colon + 1), out int port) || port <= 0 || port > 65535) return false;
            address = (text.Substring(0, colon), port);
            return true;
        }

        /// <summary>이 게임의 방법을 여는 함수. 기다릴 포트를 다른 게임이 쓰는 중이면 부를 때 SocketException.</summary>
        public static Func<IAgentLink> Configured()
        {
            (string host, int port) = Choose(Environment.GetCommandLineArgs(), Environment.GetEnvironmentVariable, AgentSettings.Json);
            if (host == null) return () => new ListenLink(port);
            string token = AgentSettings.Token;
            return () => new DialLink(host, port, token);
        }
    }
}
