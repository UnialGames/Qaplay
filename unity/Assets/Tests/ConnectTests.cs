using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using Qaplay;
using Qaplay.Agent;
using UnityEngine;
using UnityEngine.TestTools;

// 연결 방향 2차: 러너가 기다리고 게임이 접속한다. 테스트가 러너 노릇(기다리는 쪽)을 한다. protocol/README.md 1절
public class ConnectTests
{
    TcpListener m_Runner;
    AgentServer m_Agent;
    ServerTests.TestClient m_Game;

    [TearDown]
    public void Stop()
    {
        m_Game?.Dispose();
        if (m_Agent != null) m_Agent.Stop();
        m_Runner?.Stop();
        m_Game = null;
        m_Agent = null;
        m_Runner = null;
    }

    static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    // 게임이 접속해 올 때까지 기다린다
    IEnumerator Accept(float seconds = 8f)
    {
        m_Game?.Dispose();
        m_Game = null;
        float start = Time.realtimeSinceStartup;
        while (!m_Runner.Pending())
        {
            if (Time.realtimeSinceStartup - start > seconds) Assert.Fail("the game did not connect within " + seconds + "s");
            yield return null;
        }
        m_Game = new ServerTests.TestClient(m_Runner.AcceptTcpClient());
    }

    Dictionary<string, object> m_Message;

    IEnumerator Read(float seconds = 8f)
    {
        m_Message = null;
        float start = Time.realtimeSinceStartup;
        while (Time.realtimeSinceStartup - start < seconds)
        {
            if (m_Game.TryRead(out string json))
            {
                m_Message = (Dictionary<string, object>)Json.Parse(json);
                // 생존 신호는 이 테스트가 보는 것이 아니다
                if (!"heartbeat".Equals(m_Message.TryGetValue("name", out object name) ? name : null)) yield break;
            }
            yield return null;
        }
        Assert.Fail("no message within " + seconds + "s");
    }

    [UnityTest]
    public IEnumerator Dial_GreetsWithTheToken_ThenTheProtocolIsTheSame()
    {
        SampleShop.Build();
        yield return null;
        m_Runner = new TcpListener(IPAddress.Loopback, 0);
        m_Runner.Start();
        int port = ((IPEndPoint)m_Runner.LocalEndpoint).Port;
        m_Agent = AgentServer.Start(new DialLink("127.0.0.1", port, "secret"));
        Assert.AreEqual(port, m_Agent.Port);

        // 접속한 게임이 먼저 자기를 알린다
        yield return Accept();
        yield return Read();
        Assert.AreEqual("evt", m_Message["type"]);
        Assert.AreEqual("connect", m_Message["name"]);
        Assert.AreEqual("secret", ((Dictionary<string, object>)m_Message["data"])["token"]);

        // 그 뒤는 게임이 기다리는 방식과 같다: 러너가 hello를 보내고 요청한다
        m_Game.Send("{\"type\":\"req\",\"id\":1,\"cmd\":\"hello\",\"args\":{\"protocol\":{\"min\":1,\"max\":1}}}");
        yield return Read();
        Assert.AreEqual("res", m_Message["type"]);
        Assert.AreEqual(true, m_Message["ok"]);
        m_Game.Send("{\"type\":\"req\",\"id\":2,\"cmd\":\"find\",\"args\":{\"selector\":{\"id\":\"shop.buy\"}}}");
        yield return Read();
        Assert.AreEqual(true, m_Message["ok"], Json.Write(m_Message));
        Assert.AreEqual(2.0, m_Message["id"]);

        // 연결이 끝나면 게임이 다시 접속해 온다(러너는 규칙을 다시 돌릴 때, 다음 실행에서 새 연결을 쓴다)
        yield return Accept();
        yield return Read();
        Assert.AreEqual("connect", m_Message["name"]);
    }

    [UnityTest]
    public IEnumerator Dial_KeepsTryingUntilTheRunnerIsThere()
    {
        int port = FreePort();
        m_Agent = AgentServer.Start(new DialLink("127.0.0.1", port, null));
        // 러너가 아직 없다. 게임은 그대로 돌면서 다시 건다
        float start = Time.realtimeSinceStartup;
        while (Time.realtimeSinceStartup - start < 1.5f) yield return null;

        m_Runner = new TcpListener(IPAddress.Loopback, port);
        m_Runner.Start();
        yield return Accept();
        yield return Read();
        Assert.AreEqual("connect", m_Message["name"]);
        Assert.IsFalse(((Dictionary<string, object>)m_Message["data"]).ContainsKey("token"), "no token to show");
    }

    [Test]
    public void Choose_PicksTheDirectionFromArgumentsEnvironmentAndSettings()
    {
        var none = new Dictionary<string, object>();
        static Dictionary<string, object> Connect(params (string key, object value)[] values)
        {
            var connect = new Dictionary<string, object>();
            foreach ((string key, object value) in values) connect[key] = value;
            return new Dictionary<string, object> { ["connect"] = connect };
        }
        Func<string, string> noEnvironment = _ => null;
        (string host, int port) Choose(string[] args, Dictionary<string, object> settings, Func<string, string> environment = null) =>
            AgentLinks.Choose(args, environment ?? noEnvironment, settings);

        // 아무것도 없으면 지금까지처럼 기다린다
        Assert.AreEqual(((string)null, 27275), Choose(new[] { "game.exe" }, none));
        // 설정: 게임이 러너에 접속
        Dictionary<string, object> toRunner = Connect(("from", "game"), ("host", "192.168.0.7"), ("port", 27300.0));
        Assert.AreEqual(("192.168.0.7", 27300), Choose(new[] { "game.exe" }, toRunner));
        Assert.AreEqual(("127.0.0.1", 27277), Choose(new[] { "game.exe" }, Connect(("from", "game"))), "the defaults: this PC, the runner's port");
        Assert.AreEqual(((string)null, 27275), Choose(new[] { "game.exe" }, Connect(("from", "runner"), ("host", "192.168.0.7"))), "host alone does not change the direction");
        // 실행 인자가 설정을 이긴다: 러너가 띄운 PC 빌드는 러너가 시킨 대로 잇는다
        Assert.AreEqual(((string)null, 5000), Choose(new[] { "game.exe", "-qaplay-port", "5000" }, toRunner));
        Assert.AreEqual(("127.0.0.1", 6000), Choose(new[] { "game.exe", "-qaplay-connect", "127.0.0.1:6000" }, none));
        Assert.AreEqual(((string)null, 27275), Choose(new[] { "game.exe", "-qaplay-connect", "nonsense" }, none), "an address that cannot be read is skipped");
        // 환경 변수는 그 사이다
        Func<string, string> environment = name => name == "QAPLAY_CONNECT" ? "10.0.2.2:7000" : name == "QAPLAY_PORT" ? "7001" : null;
        Assert.AreEqual(("10.0.2.2", 7000), Choose(new[] { "game.exe" }, toRunner, environment));
        Assert.AreEqual(((string)null, 5000), Choose(new[] { "game.exe", "-qaplay-port", "5000" }, none, environment));
        Assert.AreEqual(((string)null, 7001), Choose(new[] { "game.exe" }, toRunner, name => name == "QAPLAY_PORT" ? "7001" : null));

        // 틀린 설정은 빌드할 때 거절한다(AgentSettings.Runner가 던진다). 그래도 게임에 들어왔으면 알리고 기다린다
        foreach (Dictionary<string, object> wrong in new[]
                 {
                     Connect(("from", "both")), Connect(("from", "game"), ("port", 0.0)), Connect(("from", "game"), ("host", "")),
                     new Dictionary<string, object> { ["connect"] = "game" },
                 })
        {
            Assert.Throws<FormatException>(() => AgentSettings.Runner(wrong), Json.Write(wrong));
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("the connect setting is wrong"));
            Assert.AreEqual(((string)null, 27275), Choose(new[] { "game.exe" }, wrong));
        }
    }
}
