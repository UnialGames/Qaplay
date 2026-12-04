using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Qaplay;
using Qaplay.Agent;
using UnityEngine;
using UnityEngine.TestTools;

// 에이전트는 UI 시스템을 모르고 UI 어댑터만 본다. 가짜 어댑터 하나를 uGUI 옆에 끼워, 두 UI 시스템이 함께 있는 프로젝트처럼 돌려 본다
public class UiAdapterTests
{
    /// <summary>화면 오른쪽 아래에 버튼 하나가 있는 가짜 UI 시스템. 누를 수 있는지 물으면 적어 둔다.</summary>
    sealed class FakeAdapter : IUiAdapter
    {
        public readonly List<string> asked = new List<string>();
        public bool covered;

        public string Name => "fake";

        public void Dump(UiDump dump)
        {
            var root = new UiNode { name = "FakePanel", type = "Panel", x = 0.8f, y = 0.8f, w = 0.2f, h = 0.2f, visible = true };
            root.children.Add(new UiNode { name = "FakeButton", type = "Button", id = "fake.ok", x = 0.85f, y = 0.85f, w = 0.1f, h = 0.1f, visible = true, interactable = true });
            dump.roots.Add(root);
        }

        public void CheckTappable(UiDump dump, UiNode node, Vector2 point)
        {
            asked.Add(node.name);
            if (covered) throw UiTap.NotTappable("occluded", node.name + " is covered by FakeCover");
        }

        public List<LayoutIssue> Layout(ICollection<string> checks) =>
            new List<LayoutIssue> { new LayoutIssue { kind = "overflow", reason = "spilled", path = "FakePanel/FakeButton", element = new UiNode { name = "FakeButton" } } };

        public void Start() { }
        public void Tick() { }
        public List<GhostImage> TakeGhosts() => new List<GhostImage>();
        public void ListenHistory() => UiRecording.Record("- tapOn: { id: fake.ok }");
        public bool TakesTap(float x, float y) => false;
    }

    [UnityTest]
    public IEnumerator TwoUiSystems_AreMergedAndEachAnswersForItsOwnElements()
    {
        SampleShop.Build();
        yield return null;
        var fake = new FakeAdapter();
        var adapters = new List<IUiAdapter>(UiAdapters.All) { fake };
        var ui = new UiSystem(adapters);

        // uGUI와 UI Toolkit 어댑터가 스스로 등록되어 있다(에이전트는 그 어셈블리들을 참조하지 않는다)
        CollectionAssert.AreEqual(new[] { "ugui", "uitk" }, UiSystem.Registered.Names);
        CollectionAssert.AreEqual(new[] { "ugui", "uitk", "fake" }, ui.Names);

        // 요소 트리는 둘을 합친다. 셀렉터는 어느 UI 시스템의 요소든 같게 찾는다
        UiDump dump = ui.Dump();
        Assert.AreEqual(1, UiFinder.Find(dump, new UiSelector { id = "shop.buy" }).Count);
        Assert.AreEqual(1, UiFinder.Find(dump, new UiSelector { id = "fake.ok" }).Count);

        // 누를 수 있는지는 그 요소를 낸 어댑터가 답한다
        Vector2 point = ui.PointOf(dump, new UiSelector { id = "fake.ok" });
        Assert.AreEqual(0.9f, point.x, 0.0001f);
        CollectionAssert.AreEqual(new[] { "FakeButton" }, fake.asked);
        ui.PointOf(dump, new UiSelector { id = "shop.buy" });
        Assert.AreEqual(1, fake.asked.Count, "a uGUI element is not asked to the fake adapter");
        fake.covered = true;
        var e = Assert.Throws<QaplayException>(() => ui.PointOf(dump, new UiSelector { id = "fake.ok" }));
        Assert.AreEqual("not_tappable", e.code);
        Assert.AreEqual("occluded", e.reason);

        // 배치 문제와 조작 이력도 어댑터마다 모은다
        Assert.IsTrue(ui.Layout(null).Exists(issue => issue.path == "FakePanel/FakeButton"));
        ui.ListenHistory();
        CollectionAssert.Contains(ui.History(), "- tapOn: { id: fake.ok }");

        // 그 UI로 만든 세션: hello가 두 UI 시스템을 알리고, 명령이 그 UI를 쓴다
        AgentSession session = AgentSession.Local(ui);
        Dictionary<string, object> response = null;
        yield return session.Call("hello", new Dictionary<string, object> { ["protocol"] = new Dictionary<string, object> { ["min"] = 1.0, ["max"] = 1.0 } }, r => response = r);
        CollectionAssert.AreEqual(new object[] { "ugui", "uitk", "fake" }, (IEnumerable)((Dictionary<string, object>)response["result"])["ui"]);
        yield return session.Call("find", new Dictionary<string, object> { ["selector"] = new Dictionary<string, object> { ["name"] = "FakeButton" } }, r => response = r);
        Assert.AreEqual(1, ((List<object>)((Dictionary<string, object>)response["result"])["matches"]).Count, Json.Write(response));
    }

    /// <summary>불린 횟수만 세는 어댑터. 화면은 없다.</summary>
    sealed class CountingAdapter : IUiAdapter
    {
        public int starts, ticks, listens;

        public string Name => "counting";
        public void Dump(UiDump dump) { }
        public void CheckTappable(UiDump dump, UiNode node, Vector2 point) { }
        public List<LayoutIssue> Layout(ICollection<string> checks) => new List<LayoutIssue>();
        public void Start() => starts++;
        public void Tick() => ticks++;
        public List<GhostImage> TakeGhosts() => new List<GhostImage>();
        public void ListenHistory() => listens++;
        public bool TakesTap(float x, float y) => false;
    }

    // 서버에 넘긴 UI의 어댑터도 등록된 것처럼 시작되고, 프레임마다 돌고(잔상 세기), 조작을 듣는다(제보의 재현 스텝).
    // 같은 UI를 두 번 넘겨도 한 번만 시작하고 한 프레임에 한 번만 돈다
    [UnityTest]
    public IEnumerator UiGivenToTheServer_IsStartedTickedAndListened()
    {
        var counting = new CountingAdapter();
        var ui = new UiSystem(new IUiAdapter[] { counting });
        AgentServer first = AgentServer.Start(0, ui), second = AgentServer.Start(0, ui);
        try
        {
            Assert.AreEqual(1, counting.starts, "started once");
            Assert.GreaterOrEqual(counting.listens, 1, "listening for the taps a report carries");
            yield return null;
            int before = counting.ticks;
            for (int i = 0; i < 10; i++) yield return null;
            Assert.That(counting.ticks - before, Is.InRange(9, 11), "ticked once a frame");
        }
        finally
        {
            first.Stop();
            second.Stop();
        }
    }

    // 쓸 UI 시스템은 설정(qaplay.json의 ui, Project Settings > qaplay)에서 고른다. 적지 않으면 등록된 것 모두다
    [UnityTest]
    public IEnumerator UiSetting_ChoosesWhichUiSystemsAreUsed()
    {
        SampleShop.Build();
        yield return null;
        static Dictionary<string, object> Ui(params object[] names) => new Dictionary<string, object> { ["ui"] = new List<object>(names) };
        try
        {
            // UI Toolkit만: uGUI 화면은 읽지 않는다. hello도 그렇게 알린다
            AgentSettings.Use(Ui("uitk"));
            CollectionAssert.AreEqual(new[] { "uitk" }, UiSystem.Registered.Names);
            Assert.AreEqual(0, UiSystem.Registered.Dump().roots.Count, "the uGUI screen is not read");
            Dictionary<string, object> response = null;
            yield return AgentSession.Local().Call("hello", new Dictionary<string, object> { ["protocol"] = new Dictionary<string, object> { ["min"] = 1.0, ["max"] = 1.0 } }, r => response = r);
            CollectionAssert.AreEqual(new object[] { "uitk" }, (IEnumerable)((Dictionary<string, object>)response["result"])["ui"]);

            // uGUI만
            AgentSettings.Use(Ui("ugui"));
            CollectionAssert.AreEqual(new[] { "ugui" }, UiSystem.Registered.Names);
            Assert.AreEqual(1, UiFinder.Find(UiSystem.Registered.Dump(), new UiSelector { id = "shop.buy" }).Count);

            // 틀린 설정(없는 이름, 빈 목록, 목록이 아닌 값)은 알리고 모두 쓴다: 요소를 하나도 못 읽는 것보다 낫다
            foreach (Dictionary<string, object> wrong in new[] { Ui("imgui"), Ui(), new Dictionary<string, object> { ["ui"] = "uitk" } })
            {
                AgentSettings.Use(wrong);
                CollectionAssert.AreEqual(new[] { "ugui", "uitk" }, UiSystem.Registered.Names, Json.Write(wrong));
            }
            // 있는 것과 없는 것이 섞였으면 있는 것만
            AgentSettings.Use(Ui("uitk", "imgui"));
            CollectionAssert.AreEqual(new[] { "uitk" }, UiSystem.Registered.Names);

            // 적지 않으면 모두
            AgentSettings.Use(new Dictionary<string, object>());
            CollectionAssert.AreEqual(new[] { "ugui", "uitk" }, UiSystem.Registered.Names);
        }
        finally
        {
            AgentSettings.Use(null);
        }
    }
}
