using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Qaplay;
using Qaplay.Agent;
using UnityEngine;
using UnityEngine.TestTools;

// UI Toolkit 어댑터: 샘플 상점의 UI Toolkit 판(SampleShopToolkit)을 uGUI 판과 같은 형식으로 읽고, 같은 규칙 파일로 누른다.
// 10단계의 끝났다는 기준: 같은 규칙 파일이 UI Toolkit 화면에서 통과
public class UitkTests
{
    [TearDown]
    public void BackToTheUguiScreen() => SampleShop.Build();

    static IEnumerator Screen()
    {
        SampleShopToolkit.Build();
        // 배치는 패널이 한 번 갱신된 뒤에 계산된다
        yield return null;
        yield return null;
    }

    static UiNode One(UiDump dump, UiSelector selector)
    {
        List<UiMatch> found = UiFinder.Find(dump, selector);
        Assert.AreEqual(1, found.Count, Json.Write(selector.name ?? selector.id ?? selector.text) + " in " + dump.ToJson());
        return found[0].node;
    }

    [UnityTest]
    public IEnumerator Dump_ReadsTheToolkitScreenInTheSameShapeAsUgui()
    {
        yield return Screen();
        UiDump dump = UiSystem.Registered.Dump();

        Assert.AreEqual(1, dump.roots.Count, "the uGUI screen is gone, only the UI Toolkit document is there");
        Assert.AreEqual("SampleShopToolkit", dump.roots[0].name);

        // 버튼: 종류, 고유 ID, 글자(버튼 자신의 글자), 자리(uGUI 판과 같은 정규화 좌표)
        UiNode buy = One(dump, new UiSelector { id = "shop.buy" });
        Assert.AreEqual("BuyButton", buy.name);
        Assert.AreEqual("Button", buy.type);
        Assert.AreEqual("구매", buy.text);
        Assert.AreEqual(0.35f, buy.x, 0.005f);
        Assert.AreEqual(0.82f, buy.y, 0.005f);
        Assert.AreEqual(0.3f, buy.w, 0.005f);
        Assert.AreEqual(0.05f, buy.h, 0.005f);
        Assert.IsTrue(buy.visible && buy.interactable);

        UiNode gold = One(dump, new UiSelector { name = "GoldLabel" });
        Assert.AreEqual("Text", gold.type);
        Assert.AreEqual("1,200", gold.text);
        Assert.IsFalse(gold.interactable, "a label takes no input");

        // 비활성화, 투명, 화면 밖, 꺼진 팝업
        Assert.IsFalse(One(dump, new UiSelector { name = "SoldOutButton" }).interactable);
        Assert.IsFalse(One(dump, new UiSelector { name = "FadedPanel" }).visible);
        Assert.IsFalse(One(dump, new UiSelector { name = "FadedText" }).visible, "a child of a transparent panel");
        Assert.IsFalse(One(dump, new UiSelector { name = "OffscreenBadge" }).visible);
        Assert.AreEqual(0, UiFinder.Find(dump, new UiSelector { name = "InfoPopup" }).Count, "display: none is like an inactive object");

        // 스크롤 목록: 여섯 가운데 영역 안의 셋만 보인다
        Assert.AreEqual("ScrollView", One(dump, new UiSelector { name = "ItemList" }).type);
        List<UiMatch> items = UiFinder.Find(dump, new UiSelector { name = "Item" });
        Assert.AreEqual(6, items.Count);
        Assert.AreEqual(3, items.FindAll(item => item.node.visible).Count, dump.ToJson());

        // 버튼이 아니어도 QaplayElement.Tappable로 알린 요소는 입력을 받는다
        Assert.IsTrue(One(dump, new UiSelector { name = "Card" }).interactable);
        Assert.IsFalse(One(dump, new UiSelector { name = "Cover" }).interactable);
    }

    [UnityTest]
    public IEnumerator Tap_CoveredOrDisabledElements_AreRefusedWithTheSameReasons()
    {
        yield return Screen();
        UiSystem ui = UiSystem.Registered;
        UiDump dump = ui.Dump();

        var covered = Assert.Throws<QaplayException>(() => ui.PointOf(dump, new UiSelector { name = "CoveredButton" }));
        Assert.AreEqual("not_tappable", covered.code);
        Assert.AreEqual("occluded", covered.reason);
        StringAssert.Contains("Cover", covered.Message);
        Assert.AreEqual("not_interactable", Assert.Throws<QaplayException>(() => ui.PointOf(dump, new UiSelector { name = "SoldOutButton" })).reason);
        Assert.AreEqual("off_screen", Assert.Throws<QaplayException>(() => ui.PointOf(dump, new UiSelector { name = "OffscreenBadge" })).reason);
        Assert.AreEqual("not_visible", Assert.Throws<QaplayException>(() => ui.PointOf(dump, new UiSelector { text = "투구" })).reason);

        Vector2 point = ui.PointOf(dump, new UiSelector { id = "shop.buy" });
        Assert.AreEqual(0.5f, point.x, 0.005f);
        Assert.AreEqual(0.845f, point.y, 0.005f);
    }

    // 다른 UI 시스템이 덮은 요소: uGUI 화면이 UI Toolkit 버튼 위에 있으면 누를 수 없다(누르면 uGUI가 받는다). 아래에 깔린 uGUI는 가리지 않는다
    [UnityTest]
    public IEnumerator Tap_UnderAUguiScreen_IsOccluded_AboveItIsNot()
    {
        yield return Screen();
        var sheet = new GameObject("UguiSheet", typeof(Canvas), typeof(UnityEngine.UI.GraphicRaycaster));
        try
        {
            var canvas = sheet.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var image = new GameObject("SheetImage", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            image.transform.SetParent(sheet.transform, false);
            var rect = (RectTransform)image.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            UiSystem ui = UiSystem.Registered;

            canvas.sortingOrder = 100; // UI Toolkit 패널(sortingOrder 0)보다 위
            yield return null;
            var covered = Assert.Throws<QaplayException>(() => ui.PointOf(ui.Dump(), new UiSelector { id = "shop.buy" }));
            Assert.AreEqual("occluded", covered.reason);
            StringAssert.Contains("SheetImage", covered.Message);

            canvas.sortingOrder = -100; // 아래
            yield return null;
            Assert.DoesNotThrow(() => ui.PointOf(ui.Dump(), new UiSelector { id = "shop.buy" }));
        }
        finally
        {
            Object.Destroy(sheet);
        }
    }

    static IEnumerator Run(string yaml, System.Action<RuleResult> done)
    {
        RuleResult result = null;
        yield return RuleRunner.Run(RuleReader.Read(yaml), AgentSession.Local().Call, r => result = r);
        done(result);
    }

    static string Sample(string path) => File.ReadAllText(Application.dataPath + "/Sample/" + path);

    static object Value(string key) => GameValueReader.Get(new[] { key })[key];

    // uGUI 화면에서 통과하는 바로 그 규칙 파일들. 가상 터치가 UI Toolkit의 버튼에 실제로 닿는다
    [UnityTest]
    public IEnumerator SameRuleFiles_PassOnTheToolkitScreen()
    {
        yield return Screen();

        RuleResult result = null;
        yield return Run(Sample("Rules/shop.yaml"), r => result = r);
        Assert.IsTrue(result.passed, "shop.yaml: " + result);
        Assert.AreEqual(1100, Value("gold"), "the buy button was really pressed");
        Assert.AreEqual(1, UiSystem.Registered.Dump().roots.Count, "reset rebuilt the UI Toolkit screen, not the uGUI one");
        Assert.AreEqual("SampleShopToolkit", UiSystem.Registered.Dump().roots[0].name);

        yield return Run(Sample("Rules/rapid-buy.yaml"), r => result = r);
        Assert.IsTrue(result.passed, "rapid-buy.yaml: " + result);
        Assert.AreEqual(700, Value("gold"));

        // 심어 둔 버그도 같게 잡는다: 선물을 연타하면 요청이 누른 만큼 나간다
        yield return Run(Sample("BuggyRules/rapid-gift.yaml"), r => result = r);
        Assert.IsFalse(result.passed);
        Assert.AreEqual("value_mismatch", result.code);
        Assert.AreEqual("gift.requests: expected 1, got 5", result.message);
    }

    [UnityTest]
    public IEnumerator Tap_ReachesListItemsAndElementsMarkedTappable()
    {
        yield return Screen();
        RuleResult result = null;
        yield return Run(
            "- tapOn: { text: 방패, within: { name: ItemList } }\n" +
            "- assertVisible: { name: SelectedLabel, text: 방패 }\n" +
            "- tapOn: { name: Card }\n" +
            "- assertVisible: { name: SelectedLabel, text: 카드 }\n" +
            "- tapOn: { name: Item, index: 0 }\n" +
            "- assertVisible: { name: SelectedLabel, text: 검 }\n", r => result = r);
        Assert.IsTrue(result.passed, result.ToString());
    }

    // ---- 배치 검사, 이미지 잔상, 조작 기록: uGUI 판과 같은 규칙 파일, 같은 판정 ----

    // 멀쩡한 화면(첫 화면과 안내 팝업)에서는 문제를 내지 않는다
    [UnityTest]
    public IEnumerator Layout_FindsNothingOnTheHealthyScreens()
    {
        yield return Screen();
        RuleResult result = null;
        yield return Run(Sample("Rules/layout.yaml"), r => result = r);
        Assert.IsTrue(result.passed, result.ToString());
    }

    // 심은 겹침: 새로고침을 누르면 뜨는 NEW 배지가 구매 버튼에 걸친다
    [UnityTest]
    public IEnumerator AssertLayout_CatchesTheBadgeOverTheBuyButton()
    {
        yield return Screen();
        RuleResult result = null;
        yield return Run(Sample("BuggyRules/overlap-badge.yaml"), r => result = r);
        Assert.IsFalse(result.passed);
        Assert.AreEqual("layout", result.code);
        StringAssert.IsMatch(@"^1 issue\(s\): SampleShopToolkit/BuyButton overlaps SampleShopToolkit/NewBadge \(\d+% of the smaller one\)$", result.message);
    }

    // 심은 넘침: 이벤트 패널의 배너는 말줄임표로 잘리고 공지는 칸 밖으로 삐져나온다. 제목은 멀쩡하다
    [UnityTest]
    public IEnumerator AssertLayout_CatchesTheOverflowsInTheEventPanel()
    {
        yield return Screen();
        RuleResult result = null;
        yield return Run(Sample("BuggyRules/overflow-event.yaml"), r => result = r);
        Assert.IsFalse(result.passed);
        Assert.AreEqual("layout", result.code);
        Assert.AreEqual(
            "2 issue(s): text is cut off in SampleShopToolkit/EventPanel/Banner \"LIMITED TIME SUPER SALE - EVERYTHING MUST GO TODAY\"; " +
            "text spills out of SampleShopToolkit/EventPanel/Notice \"오늘 하루만 전설의 검과 방패와 투구를 모두 90% 할인합니다\"",
            result.message);
    }

    // 심은 잔상: 아이템을 바꿔 누르면 새 그림이 오기 전까지 앞 아이템의 그림이 보인다
    [UnityTest]
    public IEnumerator AssertGhosting_CatchesTheStaleIcon()
    {
        yield return Screen();
        RuleResult result = null;
        yield return Run(Sample("BuggyRules/ghost-icon.yaml"), r => result = r);
        Assert.IsFalse(result.passed);
        Assert.AreEqual("ghosting", result.code);
        StringAssert.IsMatch("^SampleShopToolkit/ItemIcon kept showing \"icon-검\" for \\d+ frame\\(s\\) \\(\\d+ ms\\) while loading$", result.message);

        // 처음 고른 아이템은 이전 그림이 없으니 잔상도 없다
        yield return Run("- reset: all\n- tapOn: { text: 검, within: { name: ItemList } }\n- assertVisible: { name: IconLabel, text: 검 }\n- assertGhosting: { frames: 0 }\n", r => result = r);
        Assert.IsTrue(result.passed, result.ToString());
    }

    static IEnumerator TapLikeAPerson(UiSelector selector)
    {
        UiSystem ui = UiSystem.Registered;
        Vector2 point = ui.PointOf(ui.Dump(), selector);
        yield return Qaplay.Injection.TouchInjector.Tap(point.x, point.y);
    }

    // 사람이 누른 것이 규칙 파일의 줄로 기록되고(제보의 재현 스텝, Rules 창), 그 기록을 다시 돌리면 같은 일이 일어난다
    [UnityTest]
    public IEnumerator Recorder_WritesTapsOnToolkitElementsAsRuleLines()
    {
        yield return Screen();
        UiRecording.ForgetHistory();
        UiRecording.Start();
        try
        {
            yield return TapLikeAPerson(new UiSelector { id = "shop.buy" });
            yield return TapLikeAPerson(new UiSelector { name = "Card" });
            yield return TapLikeAPerson(new UiSelector { text = "방패" });
            yield return TapLikeAPerson(new UiSelector { name = "InfoButton" });
            yield return null;
            yield return TapLikeAPerson(new UiSelector { name = "CloseButton" });
        }
        finally
        {
            UiRecording.Stop();
        }

        // 고유 ID가 있으면 ID로, 없으면 이름으로, 이름이 같은 목록의 아이템은 글자로. uGUI 쪽이 "받는 요소가 없다"는 줄을 덧붙이지 않는다
        CollectionAssert.AreEqual(new[]
        {
            "- tapOn: { id: shop.buy }", "- tapOn: { name: Card }", "- tapOn: { text: 방패 }", "- tapOn: { name: InfoButton }", "- tapOn: { name: CloseButton }",
        }, UiRecording.Lines);
        CollectionAssert.AreEqual(UiRecording.Lines, UiSystem.Registered.History(), "the same taps are the history a bug report carries");

        string recorded = UiRecording.ToYaml();
        yield return Screen();
        RuleResult result = null;
        yield return Run(recorded, r => result = r);
        Assert.IsTrue(result.passed, result.ToString());
        Assert.AreEqual(1100, Value("gold"), "replaying pressed the buy button once");
    }
}
