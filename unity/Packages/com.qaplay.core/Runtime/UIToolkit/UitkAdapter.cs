using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Scripting;
using UnityEngine.UIElements;

// 에이전트가 이 어셈블리를 참조하지 않으므로, 이 표시가 없으면 IL2CPP 빌드에서 통째로 빠진다(UguiAdapter.cs의 설명과 같다)
[assembly: AlwaysLinkAssembly]

namespace Qaplay.UIToolkit
{
    /// <summary>
    /// UI Toolkit 어댑터. 씬의 UIDocument들이 그리는 화면을 uGUI와 같은 형식(UiNode)으로 내고, 그 자리를 누르면 닿는지 본다.
    /// 이 어셈블리가 읽히면 스스로 등록한다. UIDocument가 없는 프로젝트에서는 아무 요소도 내지 않는다.
    /// </summary>
    // ponytail: 화면에 그리는 패널만 본다(RenderTexture에 그리는 패널은 좌표가 맞지 않는다)
    [Preserve]
    public sealed class UitkAdapter : IUiAdapter
    {
        [Preserve]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Register() => UiAdapters.Register(new UitkAdapter());

        public string Name => "uitk";

        public void Dump(UiDump dump) => UitkDumper.Dump(dump);

        public void CheckTappable(UiDump dump, UiNode node, Vector2 point) => UitkDumper.CheckHit(dump, node, point);

        public List<LayoutIssue> Layout(ICollection<string> checks) => UitkLayout.Check(checks);

        public void Start() => UitkGhosts.Shared.Hook();

        public void Tick()
        {
            UitkGhosts.Shared.Tick();
            UitkRecorder.Hook();
        }

        public List<GhostImage> TakeGhosts() => UitkGhosts.Shared.Take();

        public void ListenHistory() => UitkRecorder.Listen();

        public bool TakesTap(float x, float y) => UitkRecorder.Takes(x, y);
    }

    /// <summary>UI Toolkit 화면을 UiNode 트리로 뽑는다. display: none인 요소는 비활성 요소처럼 나오지 않는다.</summary>
    public static class UitkDumper
    {
        // 요소가 보이려면 이만큼은 영역 안에 들어와야 한다(정규화 좌표). uGUI와 같은 값이다
        const float Epsilon = 0.0001f;

        public static void Dump(UiDump dump)
        {
            var documents = new List<UIDocument>();
            foreach (UIDocument document in Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
                if (document.isActiveAndEnabled && document.rootVisualElement?.panel != null && document.panelSettings != null)
                    documents.Add(document);
            // 뒤에 그려지는 것이 뒤에 오게: 패널의 순서, 그다음 문서의 순서
            documents.Sort((a, b) =>
            {
                int byPanel = a.panelSettings.sortingOrder.CompareTo(b.panelSettings.sortingOrder);
                return byPanel != 0 ? byPanel : a.sortingOrder.CompareTo(b.sortingOrder);
            });

            foreach (UIDocument document in documents)
            {
                VisualElement root = document.rootVisualElement;
                Rect panel = root.panel.visualTree.worldBound;
                // 배치가 아직 계산되지 않은 패널(만든 프레임)
                if (float.IsNaN(panel.width) || panel.width <= 0f || panel.height <= 0f) continue;
                UiNode node = Build(root, panel, 1f, new Rect(0f, 0f, 1f, 1f));
                node.name = document.gameObject.name; // 문서의 맨 위 요소는 이름이 "이름-container"다. GameObject의 이름으로 낸다
                dump.roots.Add(node);
            }
        }

        // clip: 이 요소가 그려질 수 있는 영역(정규화 좌표). 화면에서 시작해 자식을 자르는 조상을 지날 때마다 좁아진다
        static UiNode Build(VisualElement element, Rect panel, float opacity, Rect clip)
        {
            string type = TypeOf(element);
            QaplayElement.Mark mark = QaplayElement.Of(element);
            var node = new UiNode { name = NameOf(element), type = type, handle = element, id = mark?.id, text = TextOf(element, type) };

            Rect bound = element.worldBound;
            bool laidOut = !float.IsNaN(bound.width) && !float.IsNaN(bound.x);
            if (laidOut)
            {
                // 패널 좌표도 왼쪽 위가 원점이다
                node.x = (bound.x - panel.x) / panel.width;
                node.y = (bound.y - panel.y) / panel.height;
                node.w = bound.width / panel.width;
                node.h = bound.height / panel.height;
            }

            opacity *= element.resolvedStyle.opacity;
            node.visible = laidOut && opacity > 0f && element.resolvedStyle.visibility == Visibility.Visible
                           && node.x < clip.xMax - Epsilon && node.x + node.w > clip.xMin + Epsilon
                           && node.y < clip.yMax - Epsilon && node.y + node.h > clip.yMin + Epsilon;
            node.clipMinX = clip.xMin; node.clipMinY = clip.yMin; node.clipMaxX = clip.xMax; node.clipMaxY = clip.yMax;

            node.interactable = TakesInput(element, type, mark);

            // ponytail: 자식을 자르는지는 요소에 직접 준 overflow와 스크롤 영역만 본다. USS로 준 overflow: hidden은 공개된 API로 읽을 수 없다.
            // 그런 요소 밖으로 나간 자식은 보이는 것으로 나온다
            bool clips = element.ClassListContains(ScrollView.viewportUssClassName)
                         || element.style.overflow.keyword == StyleKeyword.Undefined && element.style.overflow.value == Overflow.Hidden;
            if (clips && laidOut)
                clip = Rect.MinMaxRect(Mathf.Max(clip.xMin, node.x), Mathf.Max(clip.yMin, node.y),
                    Mathf.Min(clip.xMax, node.x + node.w), Mathf.Min(clip.yMax, node.y + node.h));

            // 조작 요소 안의 부품(스크롤 영역의 뷰포트, 토글의 체크 표시)까지 실제 계층 그대로 낸다: 자르는 영역이 그 안에 있다
            foreach (VisualElement child in element.hierarchy.Children())
                if (child.resolvedStyle.display != DisplayStyle.None)
                    node.children.Add(Build(child, panel, opacity, clip));
            return node;
        }

        /// <summary>입력을 받는 요소인지: 조작 요소(버튼, 토글 등)이거나 QaplayElement.Tappable로 알린 요소이고, 비활성화되지 않았다.</summary>
        public static bool TakesInput(VisualElement element) => TakesInput(element, TypeOf(element), QaplayElement.Of(element));

        static bool TakesInput(VisualElement element, string type, QaplayElement.Mark mark)
        {
            bool control = type == "Button" || type == "Toggle" || type == "Slider" || type == "InputField" || type == "Dropdown";
            return (control || mark != null && mark.tappable) && element.enabledInHierarchy && element.pickingMode == PickingMode.Position;
        }

        // 이름을 주지 않은 요소는 그 종류의 이름으로 낸다(Label, VisualElement)
        public static string NameOf(VisualElement element) => string.IsNullOrEmpty(element.name) ? element.GetType().Name : element.name;

        static string TypeOf(VisualElement element)
        {
            switch (element)
            {
                case Button _:
                case RepeatButton _: return "Button";
                case BaseBoolField _: return "Toggle"; // Toggle, RadioButton
                case Slider _:
                case SliderInt _:
                case MinMaxSlider _: return "Slider";
                case TextField _:
                case IntegerField _:
                case LongField _:
                case FloatField _:
                case DoubleField _: return "InputField";
                case DropdownField _:
                case EnumField _: return "Dropdown";
                case ScrollView _: return "ScrollView";
                case TextElement _: return "Text"; // Label
                case Image _: return "Image";
            }
            Background background = element.resolvedStyle.backgroundImage;
            return background.texture != null || background.sprite != null || background.renderTexture != null || background.vectorImage != null ? "Image" : "Node";
        }

        static string TextOf(VisualElement element, string type)
        {
            if (element is TextField field) return field.value;
            if (element is TextElement own && (type == "Text" || !string.IsNullOrEmpty(own.text))) return own.text;
            if (element is BaseBoolField toggle && !string.IsNullOrEmpty(toggle.text)) return toggle.text;
            if (type != "Button" && type != "Toggle" && type != "Dropdown" && type != "InputField") return null;

            // 자신의 글자가 없는 조작 요소는 자손의 글자를 문서 순서로 이어 붙인다(명세 4절). 숫자 입력 칸과 드롭다운의 값도 자손의 글자다
            var texts = new List<string>();
            Collect(element, texts);
            return texts.Count == 0 ? null : string.Join(" ", texts);
        }

        static void Collect(VisualElement element, List<string> texts)
        {
            foreach (VisualElement child in element.hierarchy.Children())
            {
                if (child.resolvedStyle.display == DisplayStyle.None) continue;
                if (child is TextElement text && !string.IsNullOrEmpty(text.text)) texts.Add(text.text);
                Collect(child, texts);
            }
        }

        static readonly List<RaycastResult> Hits = new List<RaycastResult>();

        /// <summary>
        /// 그 요소를 그 자리(화면에 대한 비율)에서 누르면 터치가 그 요소에 닿는지.
        /// 먼저 EventSystem이 있으면 입력 모듈과 같은 방법(모든 레이캐스터)으로 맨 위를 쏴서, 다른 패널이나 uGUI 화면이 덮지 않았는지 본다.
        /// 그다음 그 패널에 그 자리의 맨 위 요소를 물어, 대상이나 대상의 안팎인지 본다.
        /// </summary>
        // ponytail: EventSystem이 없으면(UI Toolkit만 쓰는 프로젝트) 요소가 든 패널만 본다. 그때는 패널끼리 덮은 경우를 보지 못한다.
        // 중심점 한 곳만 검사하는 것은 uGUI와 같다
        public static void CheckHit(UiDump dump, UiNode node, Vector2 point)
        {
            var element = node.handle as VisualElement;
            if (element?.panel == null) throw new QaplayException("not_found", node.name + " no longer exists");
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem != null)
            {
                eventSystem.RaycastAll(new PointerEventData(eventSystem) { position = new Vector2(point.x * dump.screenWidth, (1f - point.y) * dump.screenHeight) }, Hits);
                // 맨 위가 이 패널이 아니면(uGUI, 다른 패널) 터치는 그쪽이 받는다. 아무것도 맞지 않으면 아래의 패널 검사가 알린다
                if (Hits.Count > 0 && !(Hits[0].module is PanelRaycaster raycaster && raycaster.panel == element.panel))
                    throw UiTap.NotTappable("occluded", node.name + " is covered by " + Hits[0].gameObject.name);
            }
            Rect panel = element.panel.visualTree.worldBound;
            VisualElement top = element.panel.Pick(new Vector2(panel.x + point.x * panel.width, panel.y + point.y * panel.height));
            if (top == null)
                throw UiTap.NotTappable("occluded", node.name + " receives no input at its center");
            if (top != element && !element.Contains(top) && !top.Contains(element))
                throw UiTap.NotTappable("occluded", node.name + " is covered by " + NameOf(top));
        }
    }
}
