using System.Globalization;
using Qaplay;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UIElements;

/// <summary>
/// 샘플 상점의 UI Toolkit 판. SampleShop(uGUI)과 같은 이름, 같은 자리, 같은 동작으로 만들어서, 같은 규칙 파일이 두 화면에서 똑같이 돈다.
/// 테스트가 Build를 부르거나, 빌드를 -sample-uitk 인자로 띄우면 uGUI 판 대신 이것이 뜬다.
/// 위치는 프로토콜과 같은 정규화 좌표(왼쪽 위 원점)로 적는다.
/// </summary>
public static class SampleShopToolkit
{
    static GameObject s_Root;
    static PanelSettings s_Panel;

    /// <summary>화면을 없앤다(uGUI 판을 만들 때 부른다).</summary>
    public static void Clear()
    {
        if (s_Root == null) return;
        s_Root.SetActive(false);
        Object.Destroy(s_Root);
        s_Root = null;
    }

    /// <summary>화면을 처음 상태로 만든다. 다시 부르면 이전 화면을 버리고 새로 만든다.</summary>
    public static void Build()
    {
        Clear();
        SampleShop.Clear();
        // 규칙의 reset 명령: 화면을 새로 만든다
        GameReset.Register("shop", Build);

        if (s_Panel == null)
        {
            s_Panel = ScriptableObject.CreateInstance<PanelSettings>();
            s_Panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("QaplaySampleTheme");
            s_Panel.scaleMode = PanelScaleMode.ConstantPixelSize;
        }
        s_Root = new GameObject("SampleShopToolkit");
        // EventSystem을 둔다(입력이 uGUI와 같은 Input System UI Input Module로 들어온다). 잰 것: Windows 빌드에서는 EventSystem이 없어도
        // 가상 터치가 UI Toolkit의 버튼에 닿았다(창이 있을 때와 -batchmode 모두). 에디터의 배치 테스트에서는 없으면 닿지 않았다
        // -sample-no-eventsystem: EventSystem 없이 띄운다(UI Toolkit만 쓰는 프로젝트처럼)
        if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-sample-no-eventsystem") < 0)
        {
            var eventSystem = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            eventSystem.transform.SetParent(s_Root.transform, false);
        }
        var document = s_Root.AddComponent<UIDocument>();
        document.panelSettings = s_Panel;
        VisualElement canvas = document.rootVisualElement;
        canvas.style.flexGrow = 1f;
        // 기본 글꼴에는 한글이 없다. OS의 글꼴을 빌려 쓰는 내장 글꼴로 바꾼다
        canvas.style.unityFontDefinition = FontDefinition.FromFont(Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));

        // 구매를 누르면 골드가 100 줄어든다
        int gold = 1200;
        GameValues.Register("gold", () => gold);
        Label goldLabel = Text("GoldLabel", canvas, "1,200", 0.7f, 0.02f, 0.25f, 0.03f);
        void AddGold(int amount)
        {
            gold += amount;
            goldLabel.text = gold.ToString("N0", CultureInfo.InvariantCulture);
        }
        Button buy = Button("BuyButton", canvas, "구매", 0.35f, 0.82f, 0.3f, 0.05f);
        QaplayElement.Id(buy, "shop.buy");
        buy.clicked += () =>
        {
            AddGold(-100);
            // 알림이 0.5초 동안 떴다 사라진다
            Label toast = Text("Toast", canvas, "구매 완료", 0.3f, 0.76f, 0.4f, 0.04f);
            toast.schedule.Execute(toast.RemoveFromHierarchy).StartingIn(500);
        };

        // 일부러 심은 버그(uGUI 판과 같다): 선물은 한 번만 받아야 하는데, 응답(0.5초)이 올 때까지 버튼을 막지 않아 누른 만큼 요청이 나간다
        int giftRequests = 0;
        GameValues.Register("gift.requests", () => giftRequests);
        Button gift = Button("GiftButton", canvas, "선물", 0.05f, 0.82f, 0.25f, 0.05f);
        QaplayElement.Id(gift, "shop.gift");
        gift.clicked += () =>
        {
            giftRequests++;
            gift.schedule.Execute(() =>
            {
                AddGold(500);
                gift.SetEnabled(false);
            }).StartingIn(500);
        };

        // 비활성화된 버튼: interactable=false
        Button("SoldOutButton", canvas, "품절", 0.35f, 0.9f, 0.3f, 0.05f).SetEnabled(false);

        // 투명도 0인 패널: 자신과 자식 모두 visible=false
        VisualElement faded = Panel("FadedPanel", canvas, 0.1f, 0.3f, 0.8f, 0.2f);
        faded.style.opacity = 0f;
        Text("FadedText", faded, "안 보임", 0f, 0f, 1f, 1f);

        // 화면 오른쪽 밖: visible=false
        Text("OffscreenBadge", canvas, "화면 밖", 1.2f, 0.5f, 0.2f, 0.05f);

        // 뒤에 만든 패널이 위에 그려져 버튼을 가린다: 누르려 하면 occluded
        Button("CoveredButton", canvas, "가려짐", 0.05f, 0.6f, 0.2f, 0.05f);
        Panel("Cover", canvas, 0.03f, 0.58f, 0.24f, 0.09f);

        // 버튼이 아닌데 클릭을 받는 요소: 콜백은 밖에서 알 수 없어 QaplayElement.Tappable로 알린다
        Label selected = Text("SelectedLabel", canvas, "-", 0.05f, 0.52f, 0.25f, 0.04f);
        VisualElement card = Panel("Card", canvas, 0.05f, 0.4f, 0.25f, 0.08f);
        card.RegisterCallback<ClickEvent>(_ => selected.text = "카드");
        QaplayElement.Tappable(card);

        // 스크롤 목록: 아이템 6개 중 3개만 영역 안에 있다. 잘린 아이템은 visible=false
        var list = new ScrollView(ScrollViewMode.Vertical) { name = "ItemList" };
        Place(list, canvas, 0.35f, 0.52f, 0.55f, 0.22f);
        list.verticalScrollerVisibility = ScrollerVisibility.Hidden;
        float itemHeight = Screen.height * 0.22f / 3f;
        foreach (string item in new[] { "검", "방패", "활", "지팡이", "갑옷", "투구" })
        {
            // 프리팹으로 찍어 낸 목록처럼 이름이 모두 같다. 글자나 index로 구분한다
            var entry = new Button { name = "Item", text = item };
            entry.style.height = itemHeight;
            entry.style.marginTop = entry.style.marginBottom = 0f;
            entry.clicked += () => selected.text = item;
            list.Add(entry);
        }

        // 안내 버튼을 누르면 화면 전체를 덮는 팝업이 열린다. 처음에는 꺼져 있어(display: none) dump에 나오지 않는다
        Button info = Button("InfoButton", canvas, "안내", 0.05f, 0.9f, 0.25f, 0.05f);
        VisualElement popup = Panel("InfoPopup", canvas, 0f, 0f, 1f, 1f);
        VisualElement window = Panel("Window", popup, 0.1f, 0.35f, 0.8f, 0.3f);
        Text("Message", window, "구매하면 골드가 100 줄어듭니다", 0.05f, 0.1f, 0.9f, 0.4f);
        Button("CloseButton", window, "닫기", 0.35f, 0.6f, 0.3f, 0.25f).clicked += () => popup.style.display = DisplayStyle.None;
        popup.style.display = DisplayStyle.None;
        info.clicked += () => popup.style.display = DisplayStyle.Flex;
    }

    // 부모 영역 안에서의 정규화 좌표(왼쪽 위 원점)로 놓는다
    static void Place(VisualElement element, VisualElement parent, float x, float y, float w, float h)
    {
        element.style.position = Position.Absolute;
        element.style.left = Length.Percent(x * 100f);
        element.style.top = Length.Percent(y * 100f);
        element.style.width = Length.Percent(w * 100f);
        element.style.height = Length.Percent(h * 100f);
        element.style.marginLeft = element.style.marginRight = element.style.marginTop = element.style.marginBottom = 0f;
        parent.Add(element);
    }

    static VisualElement Panel(string name, VisualElement parent, float x, float y, float w, float h)
    {
        var panel = new VisualElement { name = name };
        panel.style.backgroundColor = new Color(1f, 1f, 1f, 0.3f);
        Place(panel, parent, x, y, w, h);
        return panel;
    }

    static Label Text(string name, VisualElement parent, string text, float x, float y, float w, float h)
    {
        var label = new Label(text) { name = name };
        label.style.unityTextAlign = TextAnchor.MiddleCenter;
        label.style.color = Color.white;
        // 글자는 입력을 받지 않는다(uGUI 판의 글자와 달리 UI Toolkit의 Label은 기본이 입력을 받는다. 뒤의 버튼을 가리지 않게 한다)
        label.pickingMode = PickingMode.Ignore;
        Place(label, parent, x, y, w, h);
        return label;
    }

    static Button Button(string name, VisualElement parent, string text, float x, float y, float w, float h)
    {
        var button = new Button { name = name, text = text };
        Place(button, parent, x, y, w, h);
        return button;
    }
}
