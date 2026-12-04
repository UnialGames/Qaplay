using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

// 이 어셈블리는 게임 코드가 참조하지 않고 RuntimeInitializeOnLoadMethod로만 시작된다. 이 표시가 없으면
// 코드 스트리핑(IL2CPP 빌드)이 "아무도 쓰지 않는 패키지 어셈블리"로 보고 에이전트를 통째로 뺀다
[assembly: UnityEngine.Scripting.AlwaysLinkAssembly]

namespace Qaplay.Agent
{
    /// <summary>
    /// 러너와 이야기하는 쪽. 프레임(4바이트 길이 + JSON)을 받아 AgentSession에 넘기고 응답을 돌려보낸다.
    /// protocol/README.md 1절, 2절, 7절. Play를 시작하면(에디터와 QA 빌드) 자동으로 시작한다.
    /// 연결을 어떻게 얻는지(기다리거나, 러너에 접속하거나)는 IAgentLink가 맡고, 연결 뒤의 일은 여기서 똑같이 한다.
    /// </summary>
    // 연결은 한 번에 하나만 쓴다. 다음 연결은 지금 연결이 끊긴 뒤에 얻는다.
    public sealed class AgentServer : MonoBehaviour
    {
        public const int DefaultPort = SettingsSchema.AgentPort;
        const int MaxFrameBytes = 16 * 1024 * 1024;

        /// <summary>기다리는 포트(Start에 0을 넘기면 운영체제가 고른 번호), 또는 접속하는 러너의 포트.</summary>
        public int Port => m_Link.Port;

        IAgentLink m_Link;
        Thread m_AcceptThread;
        volatile bool m_Stopping;
        volatile Connection m_Connection;
        readonly ConcurrentQueue<(Connection connection, string json)> m_Requests =
            new ConcurrentQueue<(Connection, string)>();
        bool m_Busy;
        int m_Frame;
        // 연결마다의 세션이 다룰 UI. 서버를 여는 쪽이 정한다
        UiSystem m_Ui;

        /// <summary>그 포트에서 러너의 접속을 기다린다. 포트를 열 수 없으면 SocketException.</summary>
        /// <param name="ui">세션들이 다룰 UI. 없으면 설정에서 켠 UI 어댑터 전부.</param>
        public static AgentServer Start(int port, UiSystem ui = null) => Start(new ListenLink(port), ui);

        /// <summary>그 방법(기다리기, 러너에 접속하기)으로 얻는 연결들을 다룬다.</summary>
        public static AgentServer Start(IAgentLink link, UiSystem ui = null)
        {
            // Play가 끝나면 함께 사라지도록 숨기기만 한다
            var go = new GameObject("qaplay server") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            var server = go.AddComponent<AgentServer>();
            server.m_Ui = ui ?? UiSystem.Registered;
            // 넘긴 UI도 등록된 UI처럼: 잔상을 세고(ghosting), 제보에 붙일 조작을 듣는다(report). 이미 그러는 어댑터는 그대로다
            GhostWatch.Watch(server.m_Ui);
            server.m_Ui.ListenHistory();
            server.m_Link = link;
            server.m_AcceptThread = new Thread(server.AcceptLoop) { IsBackground = true, Name = "qaplay accept" };
            server.m_AcceptThread.Start();
            Application.logMessageReceivedThreaded += server.OnLog;
            return server;
        }

        public void Stop()
        {
            if (m_Stopping) return;
            m_Stopping = true;
            Application.logMessageReceivedThreaded -= OnLog;
            m_Link.Close();
            m_Connection?.Close();
            if (this != null) Destroy(gameObject);
        }

        void OnDestroy() => Stop();

        /// <summary>
        /// 게임의 로그 하나를 받는다. 예외이면 연결된 러너에 exception 이벤트로 알린다(명세 7절).
        /// Unity의 로그 콜백(Application.logMessageReceivedThreaded)에 걸려 있어 저절로 불린다.
        /// 로그를 Unity에 남기지 않고 같은 길을 태워야 하는 테스트는 직접 부른다.
        /// </summary>
        public void OnLog(string message, string stackTrace, LogType type)
        {
            if (type != LogType.Exception) return;
            Connection connection = m_Connection;
            if (connection == null || !connection.Ready) return;
            connection.Send(Json.Write(new Dictionary<string, object>
            {
                ["type"] = "evt", ["name"] = "exception",
                ["data"] = new Dictionary<string, object> { ["message"] = message, ["stack"] = stackTrace },
            }));
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AutoStart()
        {
            KeepRunningWithoutFocus();
            // 기다릴지 러너에 접속할지는 실행 인자, 환경 변수, 설정이 정한다
            Func<IAgentLink> open = AgentLinks.Configured();
            if (TryStart(open, out string problem)) return;
            // 같은 포트를 다른 에디터나 게임이 쓰는 중이다. 게임은 그대로 돌게 두고, 포트가 빌 때까지 가끔 다시 시도한다.
            // 방금 끈 게임이 포트를 아직 놓지 않은 순간에 새 게임이 뜨는 경우가 여기에 걸린다
            Debug.LogWarning("[qaplay] agent could not listen yet (will keep trying): " + problem);
            AgentHost.Run(KeepTrying(open));
        }

        static bool TryStart(Func<IAgentLink> open, out string problem)
        {
            problem = null;
            try
            {
                IAgentLink link = open();
                Start(link);
                Debug.Log("[qaplay] agent " + link.Describe);
                return true;
            }
            catch (SocketException e)
            {
                problem = e.Message;
                return false;
            }
        }

        static IEnumerator KeepTrying(Func<IAgentLink> open)
        {
            do yield return new WaitForSecondsRealtime(2f);
            while (!TryStart(open, out _));
        }

        // 러너는 다른 창(터미널)에서 돈다. 게임 창에 포커스가 없으면 게임이 멈춰 요청을 처리하지 못하므로,
        // 러너가 붙을 수 있는 동안에는 포커스가 없어도 계속 돌게 한다. 에디터에서는 Play가 끝나면 원래 값으로 되돌린다
        static void KeepRunningWithoutFocus()
        {
            bool before = Application.runInBackground;
            Application.runInBackground = true;
#if UNITY_EDITOR
            void Restore(UnityEditor.PlayModeStateChange change)
            {
                if (change != UnityEditor.PlayModeStateChange.EnteredEditMode) return;
                UnityEditor.EditorApplication.playModeStateChanged -= Restore;
                Application.runInBackground = before;
            }
            UnityEditor.EditorApplication.playModeStateChanged += Restore;
#endif
        }

        // ---- 받는 쪽: 별도 스레드 ----

        void AcceptLoop()
        {
            while (!m_Stopping)
            {
                TcpClient client;
                try
                {
                    client = m_Link.Next();
                }
                catch (Exception)
                {
                    return; // 닫았다
                }
                if (m_Stopping)
                {
                    client.Close(); // 닫는 사이에 생긴 연결: 받아 줄 쪽이 없다
                    return;
                }

                var connection = new Connection(client, m_Ui);
                m_Connection = connection;
                try
                {
                    ReadFrames(connection);
                }
                catch (Exception)
                {
                    // 상대가 끊었거나 우리가 닫았다
                }
                connection.Close();
                m_Connection = null;
            }
        }

        void ReadFrames(Connection connection)
        {
            var header = new byte[4];
            while (true)
            {
                connection.ReadExactly(header, 4);
                long length = ((long)header[0] << 24) | ((long)header[1] << 16) | ((long)header[2] << 8) | header[3];
                if (length > MaxFrameBytes) return; // 본문을 읽지 않고 끊는다
                var body = new byte[length];
                connection.ReadExactly(body, (int)length);
                m_Requests.Enqueue((connection, Encoding.UTF8.GetString(body)));
            }
        }

        // ---- 처리하는 쪽: 메인 스레드 ----

        void Update()
        {
            Volatile.Write(ref m_Frame, Time.frameCount);
            // 요청은 받은 순서대로 하나씩 처리한다
            if (m_Busy || !m_Requests.TryDequeue(out (Connection connection, string json) request)) return;
            if (!request.connection.Closed) StartCoroutine(Process(request.connection, request.json));
        }

        IEnumerator Process(Connection connection, string json)
        {
            IEnumerator work;
            try
            {
                work = connection.session.Handle(json, connection.Send);
            }
            catch (FormatException)
            {
                connection.Close(); // 응답할 수 없는 프레임
                yield break;
            }

            m_Busy = true;
            try
            {
                while (work.MoveNext()) yield return work.Current;
            }
            finally
            {
                m_Busy = false;
            }
            // 생존 신호는 hello 응답을 보낸 뒤부터 보낸다
            if (connection.session.HelloDone) connection.StartHeartbeat(() => Volatile.Read(ref m_Frame));
        }

        /// <summary>메시지 하나를 프레임(4바이트 길이 + UTF-8 JSON)으로.</summary>
        internal static byte[] Frame(string json)
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            var frame = new byte[4 + body.Length];
            frame[0] = (byte)(body.Length >> 24);
            frame[1] = (byte)(body.Length >> 16);
            frame[2] = (byte)(body.Length >> 8);
            frame[3] = (byte)body.Length;
            Buffer.BlockCopy(body, 0, frame, 4, body.Length);
            return frame;
        }

        sealed class Connection
        {
            public readonly AgentSession session;
            readonly TcpClient m_Client;
            readonly NetworkStream m_Stream;
            readonly object m_WriteLock = new object();
            Timer m_Heartbeat;
            volatile bool m_Closed;

            public bool Closed => m_Closed;
            public bool Ready => m_Heartbeat != null && !m_Closed;

            public Connection(TcpClient client, UiSystem ui)
            {
                session = new AgentSession(ui);
                m_Client = client;
                m_Client.NoDelay = true;
                m_Stream = client.GetStream();
            }

            public void ReadExactly(byte[] buffer, int count)
            {
                for (int read = 0; read < count;)
                {
                    int n = m_Stream.Read(buffer, read, count - read);
                    if (n <= 0) throw new EndOfStreamException();
                    read += n;
                }
            }

            // 응답은 메인 스레드에서, 생존 신호는 타이머 스레드에서 보낸다. 프레임이 섞이지 않게 한 번에 하나만 쓴다
            public void Send(string json)
            {
                byte[] frame = Frame(json);
                lock (m_WriteLock)
                {
                    if (m_Closed) return;
                    try
                    {
                        m_Stream.Write(frame, 0, frame.Length);
                    }
                    catch (Exception)
                    {
                        Close(); // 상대가 끊었다
                    }
                }
            }

            // 메인 스레드가 멈춰도 계속 보내도록 타이머 스레드에서 보낸다. 그때는 frame 값만 멈춘다 (명세 7절)
            public void StartHeartbeat(Func<int> frame)
            {
                if (m_Heartbeat != null || m_Closed) return;
                m_Heartbeat = new Timer(
                    _ => Send("{\"type\":\"evt\",\"name\":\"heartbeat\",\"data\":{\"frame\":" + frame() + "}}"),
                    null, AgentSession.HeartbeatMs, AgentSession.HeartbeatMs);
            }

            public void Close()
            {
                m_Closed = true;
                m_Heartbeat?.Dispose();
                m_Client.Close();
            }
        }

        sealed class EndOfStreamException : Exception { }
    }
}
