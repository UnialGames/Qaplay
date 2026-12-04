using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Qaplay;
using Qaplay.Agent;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

// 러너가 보낼 요청 JSON을 그대로 넣고, 돌아온 응답 JSON을 확인한다. 소켓만 빠진 전체 경로다.
public class AgentTests
{
    AgentSession m_Session;
    Dictionary<string, object> m_Response;

    [SetUp]
    public void NewSession() => m_Session = new AgentSession();

    IEnumerator Send(string json)
    {
        m_Response = null;
        int responses = 0;
        yield return m_Session.Handle(json, text =>
        {
            responses++;
            m_Response = (Dictionary<string, object>)Json.Parse(text);
        });
        Assert.AreEqual(1, responses, "요청 하나에 응답은 한 번");
        Assert.AreEqual("res", m_Response["type"]);
    }

    IEnumerator Hello() =>
        Send("{\"type\":\"req\",\"id\":1,\"cmd\":\"hello\",\"args\":{\"protocol\":{\"min\":1,\"max\":1}}}");

    Dictionary<string, object> Result
    {
        get
        {
            Assert.AreEqual(true, m_Response["ok"], Json.Write(m_Response));
            return (Dictionary<string, object>)m_Response["result"];
        }
    }

    Dictionary<string, object> Error
    {
        get
        {
            Assert.AreEqual(false, m_Response["ok"], Json.Write(m_Response));
            return (Dictionary<string, object>)m_Response["error"];
        }
    }

    Dictionary<string, object> ErrorData => (Dictionary<string, object>)Error["data"];


    // 터치를 넣는 곳은 세션이 받는다. 가짜를 넣으면 실제 입력 없이 무엇을 눌렀는지 본다
    sealed class FakeTouch : ITouchInput
    {
        public string Problem { get; set; }
        public readonly List<Vector2> pressed = new List<Vector2>();
        public int count;

        public IEnumerator Tap(IReadOnlyList<Vector2> points, int count, int intervalMs)
        {
            pressed.AddRange(points);
            this.count = count;
            yield return null;
        }
    }

    [UnityTest]
    public IEnumerator Tap_GoesToTheTouchInputTheSessionWasGiven()
    {
        SampleShop.Build();
        yield return null;
        var touch = new FakeTouch();
        m_Session = AgentSession.Local(UiSystem.Registered, touch);
        const string tap = "{\"type\":\"req\",\"id\":2,\"cmd\":\"tap\",\"args\":{\"selector\":{\"id\":\"shop.buy\"},\"count\":3}}";

        yield return Send(tap);
        Dictionary<string, object> point = Map(Result["point"]);
        Assert.AreEqual(1, touch.pressed.Count);
        Assert.AreEqual(3, touch.count);
        Assert.AreEqual((double)touch.pressed[0].x, (double)point["x"], 1e-4, "the point pressed is the one answered");

        touch.Problem = "no touch in this test";
        yield return Send(tap);
        Assert.AreEqual("no_input", Error["code"]);
        Assert.AreEqual("no touch in this test", Error["message"]);
        Assert.AreEqual(1, touch.pressed.Count, "nothing more was pressed");
    }

    static Dictionary<string, object> Map(object value) => (Dictionary<string, object>)value;
    static List<object> List(object value) => (List<object>)value;

    // 누르고 → 기다리고 → 확인하는 테스트 한 편을 요청 JSON만으로 진행한다
    [UnityTest]
    public IEnumerator Requests_DriveTheSampleShopEndToEnd()
    {
        SampleShop.Build();
        yield return null;

        yield return Hello();
        Assert.AreEqual(1.0, m_Response["id"]);
        Assert.AreEqual(1.0, Result["protocol"]);
        Assert.AreEqual(QaplayInfo.AgentVersion, Map(Result["agent"])["version"]);
        CollectionAssert.AreEqual(new[] { "ugui", "uitk" }, List(Result["ui"]));
        // 어떤 기기와 OS인지: 러너가 실행 리포트에 적는다
        Assert.AreEqual(SystemInfo.deviceModel, Map(Result["device"])["model"]);
        Assert.AreEqual(SystemInfo.operatingSystem, Map(Result["device"])["os"]);
        // 명령의 표에 있는 이름들이다. 순서는 약속하지 않는다
        CollectionAssert.AreEquivalent(new[] { "hello", "dump", "find", "tap", "tapTogether", "wait", "get", "memory", "frames", "layout", "screenshot", "ghosting", "mock", "seed", "reset", "report", "reports", "reportGet", "reportDelete" }, List(Result["commands"]));
        Assert.Greater((double)Map(Result["screen"])["width"], 0);

        yield return Send("{\"type\":\"req\",\"id\":2,\"cmd\":\"dump\"}");
        Assert.AreEqual(2.0, m_Response["id"]);
        Assert.Greater((double)Map(Result["screen"])["height"], 0);
        Dictionary<string, object> canvas = Map(List(Result["roots"])[0]);
        Assert.AreEqual("Canvas", canvas["name"]);
        Assert.AreEqual(24, List(canvas["children"]).Count);

        yield return Send("{\"type\":\"req\",\"id\":3,\"cmd\":\"find\",\"args\":{\"selector\":{\"type\":\"Button\",\"text\":\"구매\"}}}");
        Dictionary<string, object> buy = Map(List(Result["matches"])[0]);
        Assert.AreEqual(1, List(Result["matches"]).Count);
        Assert.AreEqual("Canvas/BuyButton", buy["path"]);
        Assert.AreEqual("shop.buy", buy["id"]);
        Assert.AreEqual(true, buy["interactable"]);
        Assert.AreEqual(0.35, (double)Map(buy["rect"])["x"], 0.0005);
        Assert.IsFalse(buy.ContainsKey("children"));

        // 명세의 tap 예시 그대로: 고유 ID로 누른다
        yield return Send("{\"type\":\"req\",\"id\":4,\"cmd\":\"tap\",\"args\":{\"selector\":{\"id\":\"shop.buy\"}}}");
        Assert.AreEqual(0.5, (double)Map(Result["point"])["x"], 0.0005);
        Assert.AreEqual(0.845, (double)Map(Result["point"])["y"], 0.0005);

        yield return Send("{\"type\":\"req\",\"id\":5,\"cmd\":\"wait\",\"args\":{" +
                          "\"selector\":{\"name\":\"GoldLabel\",\"text\":\"1,100\"},\"state\":\"visible\",\"timeoutMs\":5000}}");
        Assert.GreaterOrEqual((double)Result["elapsedMs"], 0);

        yield return Send("{\"type\":\"req\",\"id\":6,\"cmd\":\"get\",\"args\":{\"keys\":[\"gold\"]}}");
        Assert.AreEqual(1100.0, Map(Result["values"])["gold"]);

        // keys를 생략하면 등록된 값 전체
        yield return Send("{\"type\":\"req\",\"id\":7,\"cmd\":\"get\"}");
        Assert.IsTrue(Map(Result["values"]).ContainsKey("gold"));

        // within과 index도 요청에서 그대로 전달된다
        yield return Send("{\"type\":\"req\",\"id\":8,\"cmd\":\"find\",\"args\":{\"selector\":" +
                          "{\"type\":\"Text\",\"within\":{\"name\":\"BuyButton\"},\"index\":0}}}");
        Assert.AreEqual("Canvas/BuyButton/Text", Map(List(Result["matches"])[0])["path"]);
    }

    [UnityTest]
    public IEnumerator Errors_ComeBackWithCodeAndData()
    {
        SampleShop.Build();
        yield return null;
        yield return Hello();

        yield return Send("{\"type\":\"req\",\"id\":2,\"cmd\":\"fly\"}");
        Assert.AreEqual("unknown_command", Error["code"]);
        Assert.AreEqual(2.0, m_Response["id"]);
        Assert.IsInstanceOf<string>(Error["message"]);
        Assert.IsFalse(Error.ContainsKey("data"));

        yield return Send("{\"type\":\"req\",\"id\":3,\"cmd\":\"tap\",\"args\":{\"selector\":{\"name\":\"Nobody\"}}}");
        Assert.AreEqual("not_found", Error["code"]);

        yield return Send("{\"type\":\"req\",\"id\":4,\"cmd\":\"tap\",\"args\":{\"selector\":{\"type\":\"Button\"}}}");
        Assert.AreEqual("ambiguous", Error["code"]);
        // 버튼은 16개가 걸리지만 요소는 10개까지만 싣는다
        Assert.AreEqual(20.0, ErrorData["count"]);
        Assert.AreEqual(10, List(ErrorData["matches"]).Count);
        Assert.AreEqual("Canvas/BuyButton", Map(List(ErrorData["matches"])[0])["path"]);

        yield return Send("{\"type\":\"req\",\"id\":5,\"cmd\":\"tap\",\"args\":{\"selector\":{\"name\":\"CoveredButton\"}}}");
        Assert.AreEqual("not_tappable", Error["code"]);
        Assert.AreEqual("occluded", ErrorData["reason"]);

        yield return Send("{\"type\":\"req\",\"id\":6,\"cmd\":\"wait\",\"args\":{" +
                          "\"selector\":{\"name\":\"Nobody\"},\"state\":\"visible\",\"timeoutMs\":100}}");
        Assert.AreEqual("timeout", Error["code"]);
        Assert.AreEqual(0.0, ErrorData["count"]);

        yield return Send("{\"type\":\"req\",\"id\":7,\"cmd\":\"get\",\"args\":{\"keys\":[\"gold\",\"rubies\"]}}");
        Assert.AreEqual("unknown_key", Error["code"]);
        CollectionAssert.AreEqual(new[] { "rubies" }, List(ErrorData["keys"]));

        // 오류가 난 뒤에도 다음 요청은 정상 처리된다
        yield return Send("{\"type\":\"req\",\"id\":8,\"cmd\":\"get\",\"args\":{\"keys\":[\"gold\"]}}");
        Assert.AreEqual(1200.0, Map(Result["values"])["gold"]);
    }

    static readonly string[] BadRequests =
    {
        "{\"type\":\"req\",\"id\":9}",                                                              // cmd 없음
        "{\"type\":\"res\",\"id\":9,\"cmd\":\"dump\"}",                                             // 요청이 아님
        "{\"type\":\"req\",\"id\":9,\"cmd\":\"find\",\"args\":[]}",                                 // args가 객체가 아님
        "{\"type\":\"req\",\"id\":9,\"cmd\":\"find\"}",                                             // selector 없음
        "{\"type\":\"req\",\"id\":9,\"cmd\":\"find\",\"args\":{\"selector\":{}}}",                  // 조건 없는 셀렉터
        "{\"type\":\"req\",\"id\":9,\"cmd\":\"find\",\"args\":{\"selector\":{\"name\":3}}}",        // 종류가 틀림
        "{\"type\":\"req\",\"id\":9,\"cmd\":\"find\",\"args\":{\"selector\":{\"name\":\"a\",\"index\":1.5}}}",
        "{\"type\":\"req\",\"id\":9,\"cmd\":\"find\",\"args\":{\"selector\":{\"name\":\"a\",\"within\":\"b\"}}}",
        "{\"type\":\"req\",\"id\":9,\"cmd\":\"find\",\"args\":{\"selector\":{\"id\":7}}}",
        "{\"type\":\"req\",\"id\":9,\"cmd\":\"wait\",\"args\":{\"selector\":{\"name\":\"a\"},\"timeoutMs\":100}}",          // state 없음
        "{\"type\":\"req\",\"id\":9,\"cmd\":\"wait\",\"args\":{\"selector\":{\"name\":\"a\"},\"state\":\"visible\"}}",      // timeoutMs 없음
        "{\"type\":\"req\",\"id\":9,\"cmd\":\"wait\",\"args\":{\"selector\":{\"name\":\"a\"},\"state\":\"shiny\",\"timeoutMs\":100}}",
        "{\"type\":\"req\",\"id\":9,\"cmd\":\"get\",\"args\":{\"keys\":\"gold\"}}",
        "{\"type\":\"req\",\"id\":9,\"cmd\":\"get\",\"args\":{\"keys\":[1]}}",
    };

    [UnityTest]
    public IEnumerator BadRequests_AreAnsweredNotDropped()
    {
        SampleShop.Build();
        yield return null;
        yield return Hello();

        foreach (string request in BadRequests)
        {
            yield return Send(request);
            Assert.AreEqual("bad_request", Error["code"], request);
            Assert.AreEqual(9.0, m_Response["id"], request);
        }
    }

    [UnityTest]
    public IEnumerator Hello_MustComeFirstAndAgreeOnVersion()
    {
        yield return Send("{\"type\":\"req\",\"id\":1,\"cmd\":\"dump\"}");
        Assert.AreEqual("hello_required", Error["code"]);

        yield return Send("{\"type\":\"req\",\"id\":2,\"cmd\":\"hello\",\"args\":{\"protocol\":{\"min\":2,\"max\":3}}}");
        Assert.AreEqual("unsupported_protocol", Error["code"]);
        Assert.AreEqual(1.0, ErrorData["min"]);
        Assert.AreEqual(1.0, ErrorData["max"]);

        // 버전이 맞지 않았으면 hello가 끝난 것이 아니다
        yield return Send("{\"type\":\"req\",\"id\":3,\"cmd\":\"dump\"}");
        Assert.AreEqual("hello_required", Error["code"]);

        yield return Send("{\"type\":\"req\",\"id\":4,\"cmd\":\"hello\",\"args\":{}}");
        Assert.AreEqual("bad_request", Error["code"]);

        // 러너가 더 넓은 범위를 지원해도 겹치는 버전이 있으면 된다
        yield return Send("{\"type\":\"req\",\"id\":5,\"cmd\":\"hello\",\"args\":{\"protocol\":{\"min\":1,\"max\":4}}}");
        Assert.AreEqual(1.0, Result["protocol"]);

        yield return Send("{\"type\":\"req\",\"id\":6,\"cmd\":\"dump\"}");
        Assert.IsTrue(Result.ContainsKey("roots"));
    }

    // 같은 시드를 보내면 Unity 기본 랜덤이 같은 순서로 나온다
    [UnityTest]
    public IEnumerator Seed_MakesUnityRandomRepeatable()
    {
        yield return Hello();

        yield return Send("{\"type\":\"req\",\"id\":2,\"cmd\":\"seed\",\"args\":{\"seed\":12345}}");
        Assert.AreEqual(0, Result.Count);
        float[] first = { UnityEngine.Random.value, UnityEngine.Random.value, UnityEngine.Random.value };

        yield return Send("{\"type\":\"req\",\"id\":3,\"cmd\":\"seed\",\"args\":{\"seed\":12345}}");
        float[] again = { UnityEngine.Random.value, UnityEngine.Random.value, UnityEngine.Random.value };
        CollectionAssert.AreEqual(first, again);

        yield return Send("{\"type\":\"req\",\"id\":4,\"cmd\":\"seed\",\"args\":{\"seed\":-7}}");
        float[] other = { UnityEngine.Random.value, UnityEngine.Random.value, UnityEngine.Random.value };
        CollectionAssert.AreNotEqual(first, other);

        yield return Send("{\"type\":\"req\",\"id\":5,\"cmd\":\"seed\"}");
        Assert.AreEqual("bad_request", Error["code"]);
        yield return Send("{\"type\":\"req\",\"id\":6,\"cmd\":\"seed\",\"args\":{\"seed\":1.5}}");
        Assert.AreEqual("bad_request", Error["code"]);
        yield return Send("{\"type\":\"req\",\"id\":7,\"cmd\":\"seed\",\"args\":{\"seed\":99999999999}}");
        Assert.AreEqual("bad_request", Error["code"]);
    }

    static string Tap(string selector, int timeoutMs) =>
        "{\"type\":\"req\",\"id\":20,\"cmd\":\"tap\",\"args\":{\"selector\":" + selector + ",\"timeoutMs\":" + timeoutMs + "}}";

    // 누르기 전 자동 대기: 아직 없는 버튼도 제한 시간 안에 나타나면 눌린다
    [UnityTest]
    public IEnumerator Tap_WaitsForTheElementToAppear()
    {
        SampleShop.Build();
        yield return null;
        yield return Hello();

        // 0.3초 뒤에 팝업이 열린다. 그 안의 닫기 버튼은 지금은 없다
        GameObject popup = GameObject.Find("Canvas").transform.Find("InfoPopup").gameObject;
        Delayed.Run(0.3f, () => popup.SetActive(true));

        float start = Time.realtimeSinceStartup;
        yield return Send(Tap("{\"name\":\"CloseButton\"}", 5000));
        Assert.IsTrue(Result.ContainsKey("point"));
        Assert.Greater(Time.realtimeSinceStartup - start, 0.2f, "나타날 때까지 기다렸어야 한다");
        // 닫기가 실제로 눌려서 팝업이 다시 닫혔다
        Assert.IsFalse(popup.activeSelf);
    }

    // 가려졌거나 꺼져 있는 버튼도 제한 시간 안에 누를 수 있게 되면 눌린다
    [UnityTest]
    public IEnumerator Tap_WaitsUntilTheElementCanBeTapped()
    {
        SampleShop.Build();
        yield return null;
        yield return Hello();

        // 팝업이 구매 버튼을 가리고 있다가 0.3초 뒤에 닫힌다
        GameObject popup = GameObject.Find("Canvas").transform.Find("InfoPopup").gameObject;
        popup.SetActive(true);
        yield return null;
        Delayed.Run(0.3f, () => popup.SetActive(false));
        yield return Send(Tap("{\"id\":\"shop.buy\"}", 5000));
        Assert.IsTrue(Result.ContainsKey("point"));
        yield return Send("{\"type\":\"req\",\"id\":21,\"cmd\":\"get\",\"args\":{\"keys\":[\"gold\"]}}");
        Assert.AreEqual(1100.0, Map(Result["values"])["gold"]);

        // 꺼져 있던 품절 버튼이 0.3초 뒤에 켜진다
        Button soldOut = GameObject.Find("SoldOutButton").GetComponent<Button>();
        int clicks = 0;
        soldOut.onClick.AddListener(() => clicks++);
        Delayed.Run(0.3f, () => soldOut.interactable = true);
        yield return Send(Tap("{\"name\":\"SoldOutButton\"}", 5000));
        Assert.IsTrue(Result.ContainsKey("point"));
        Assert.AreEqual(1, clicks);
    }

    // 제한 시간이 지나면 timeout이 아니라 마지막 검사의 오류가 온다. 왜 못 눌렀는지가 남는다
    [UnityTest]
    public IEnumerator Tap_AfterTheTimeLimit_ReportsWhyItCouldNot()
    {
        SampleShop.Build();
        yield return null;
        yield return Hello();

        float start = Time.realtimeSinceStartup;
        yield return Send(Tap("{\"name\":\"Nobody\"}", 200));
        Assert.AreEqual("not_found", Error["code"]);
        Assert.GreaterOrEqual(Time.realtimeSinceStartup - start, 0.2f);

        start = Time.realtimeSinceStartup;
        yield return Send(Tap("{\"name\":\"CoveredButton\"}", 200));
        Assert.AreEqual("not_tappable", Error["code"]);
        Assert.AreEqual("occluded", ErrorData["reason"]);
        Assert.GreaterOrEqual(Time.realtimeSinceStartup - start, 0.2f);

        // 여러 요소가 걸리는 것은 기다려도 달라지지 않으므로 바로 응답한다
        start = Time.realtimeSinceStartup;
        yield return Send(Tap("{\"type\":\"Button\"}", 5000));
        Assert.AreEqual("ambiguous", Error["code"]);
        Assert.Less(Time.realtimeSinceStartup - start, 1f);

        yield return Send(Tap("{\"name\":\"BuyButton\"}", -1));
        Assert.AreEqual("bad_request", Error["code"]);
    }

    // 응답할 수 없는 프레임은 예외로 알린다. 부르는 쪽(소켓)은 연결을 끊는다
    [TestCase("not json")]
    [TestCase("[1,2]")]
    [TestCase("{\"id\":1,\"cmd\":\"dump\"}")]
    [TestCase("{\"type\":\"req\",\"cmd\":\"dump\"}")]
    [TestCase("{\"type\":\"req\",\"id\":\"1\",\"cmd\":\"dump\"}")]
    [TestCase("{\"type\":\"req\",\"id\":0,\"cmd\":\"dump\"}")]
    [TestCase("{\"type\":\"req\",\"id\":1.5,\"cmd\":\"dump\"}")]
    public void UnanswerableFrames_Throw(string frame)
    {
        Assert.Throws<FormatException>(() => new AgentSession().Handle(frame, _ => Assert.Fail("응답하면 안 됨")));
    }
}

// 조금 뒤에 한 번 실행한다. 로딩이 끝나거나 연출이 끝나서 화면이 바뀌는 상황을 흉내 낸다.
public class Delayed : MonoBehaviour
{
    public static void Run(float seconds, Action action)
    {
        var runner = new GameObject("Delayed").AddComponent<Delayed>();
        runner.StartCoroutine(runner.Wait(seconds, action));
    }

    IEnumerator Wait(float seconds, Action action)
    {
        yield return new WaitForSeconds(seconds);
        action();
        Destroy(gameObject);
    }
}
