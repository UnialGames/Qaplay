using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Qaplay.UIToolkit
{
    /// <summary>
    /// UI Toolkit 화면의 입력 기록. 패널마다 누름과 뗌을 듣고, 사람이 누른 요소를 셀렉터로 바꿔 UiRecording에 쌓는다(uGUI의 UguiRecorder에 해당한다).
    /// </summary>
    // ponytail: 탭만 기록하고 한 번에 포인터 하나만 따라간다(uGUI와 같다). 받는 요소가 없는 자리를 누른 것은 여기서 적지 않는다:
    // 그 주석 줄은 uGUI 쪽(EventSystem이 있을 때)이 적는다
    public static class UitkRecorder
    {
        static readonly HashSet<VisualElement> s_Hooked = new HashSet<VisualElement>();
        static bool s_Listening;
        static string s_Pending;     // 누른 순간에 정해 둔 줄. 클릭으로 확인되면 기록한다

        /// <summary>입력을 듣기 시작한다. 한 번 켜면 Play가 끝날 때까지 듣는다.</summary>
        public static void Listen()
        {
            if (s_Listening) return;
            s_Listening = true;
            UiRecording.Takes["uitk"] = Takes;
            Application.quitting += () =>
            {
                s_Listening = false;
                s_Hooked.Clear();
                UiRecording.Takes.Remove("uitk");
            };
            Hook();
        }

        /// <summary>프레임마다 부른다: 새로 생긴 패널에도 듣는 것을 건다.</summary>
        public static void Hook()
        {
            if (!s_Listening) return;
            foreach (UIDocument document in Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
            {
                VisualElement tree = document.rootVisualElement?.panel?.visualTree;
                if (tree == null || !s_Hooked.Add(tree)) continue;
                // 요소들이 누름을 처리하기 전에 듣는다(TrickleDown): 화면은 아직 누르기 전의 모습이다
                // 탭인지는 클릭 이벤트로 안다(누른 요소에서 뗐을 때만 온다. 끌고 가서 떼면 오지 않는다).
                // 뗌 이벤트로는 알 수 없다: 버튼이 누름을 잡으면(포인터 캡처) 뗌은 그 버튼에만 가고 여기까지 오지 않는다
                tree.RegisterCallback<PointerDownEvent>(OnDown, TrickleDown.TrickleDown);
                tree.RegisterCallback<ClickEvent>(OnClick, TrickleDown.TrickleDown);
            }
        }

        static void OnDown(PointerDownEvent press)
        {
            if (press.button != 0) return;
            s_Pending = LineFor(press.target as VisualElement);
        }

        static void OnClick(ClickEvent click)
        {
            if (s_Pending != null) UiRecording.Record(s_Pending);
            s_Pending = null;
        }

        // 누른 요소에서 위로 올라가며 입력을 받는 요소를 찾아 tapOn 한 줄로 적는다(버튼 안의 부품을 눌렀으면 버튼이 나온다). 없으면 null
        static string LineFor(VisualElement pressed)
        {
            if (pressed == null) return null;
            // 셀렉터는 화면 전체에서 하나로 정해져야 한다. uGUI 화면도 함께 있으면 그 요소들과도 견준다
            UiDump dump = UiSystem.Registered.Dump();
            var nodes = new Dictionary<object, UiNode>();
            foreach (UiNode root in dump.roots) Index(root, nodes);
            for (VisualElement element = pressed; element != null; element = element.hierarchy.parent)
                if (nodes.TryGetValue(element, out UiNode node) && node.interactable)
                    return RuleRecorder.TapLine(RuleRecorder.SelectorFor(dump, node));
            return null;
        }

        static void Index(UiNode node, Dictionary<object, UiNode> into)
        {
            if (node.handle != null) into[node.handle] = node;
            foreach (UiNode child in node.children) Index(child, into);
        }

        // 그 자리(화면에 대한 비율)를 누르면 UI Toolkit의 입력을 받는 요소가 받는지(그러면 여기서 기록한다)
        static bool Takes(float x, float y)
        {
            foreach (VisualElement tree in s_Hooked)
            {
                if (tree.panel == null) continue;
                Rect whole = tree.worldBound;
                for (VisualElement element = tree.panel.Pick(new Vector2(whole.x + x * whole.width, whole.y + y * whole.height));
                     element != null; element = element.hierarchy.parent)
                    if (UitkDumper.TakesInput(element)) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// UI Toolkit의 이미지 잔상: 게임이 ImageLoads로 알린 불러오기마다, 새 그림이 오기 전에 이전 그림이 보인 프레임을 센다(uGUI의 UguiGhosts에 해당한다).
    /// 그림은 Image 요소의 것이거나, 요소에 직접 준 배경 그림이다.
    /// </summary>
    public static class UitkGhosts
    {
        sealed class Load
        {
            public VisualElement element;
            /// <summary>불러오기를 시작할 때 보여 주던 그림.</summary>
            public Object previous;
            public string path, picture;
            public int frames;
            public double ms;
            public bool finished;
        }

        static readonly List<Load> s_Loads = new List<Load>();
        static double s_LastTick;

        /// <summary>게임의 알림을 받기 시작한다. 여러 번 불러도 된다.</summary>
        public static void Hook()
        {
            ImageLoads.OnElementStarted = Started;
            ImageLoads.OnElementFinished = Finished;
            s_LastTick = Time.realtimeSinceStartupAsDouble;
        }

        static void Started(VisualElement element)
        {
            if (element == null) return;
            // 같은 이미지의 앞 불러오기가 끝나기 전에 다시 시작했으면, 앞의 것은 거기서 끝난 것으로 친다
            Finished(element);
            Object previous = PictureOf(element);
            // 보여 주던 그림이 없으면 잔상이 될 것도 없다
            if (previous == null) return;
            s_Loads.Add(new Load { element = element, previous = previous, path = PathOf(element), picture = previous.name });
        }

        static void Finished(VisualElement element)
        {
            foreach (Load load in s_Loads)
                if (load.element == element) load.finished = true;
            // 잔상이 없었던 불러오기는 남길 것이 없다
            s_Loads.RemoveAll(load => load.finished && load.frames == 0);
        }

        /// <summary>프레임마다 한 번 부른다. 불러오는 중인 이미지가 아직 이전 그림을 보여 주고 있으면 그 프레임을 센다.</summary>
        public static void Tick()
        {
            double now = Time.realtimeSinceStartupAsDouble, ms = (now - s_LastTick) * 1000.0;
            s_LastTick = now;
            foreach (Load load in s_Loads)
            {
                if (load.finished) continue;
                // 불러오는 중에 화면에서 빠진 이미지(닫힌 팝업 등)
                if (load.element.panel == null) load.finished = true;
                else if (Showing(load.element) && PictureOf(load.element) == load.previous)
                {
                    load.frames++;
                    load.ms += ms;
                }
            }
            s_Loads.RemoveAll(load => load.finished && load.frames == 0);
        }

        /// <summary>앞의 호출부터 지금까지 잔상이 보인 이미지들(프로토콜의 images 형식)을 돌려주고 새로 세기 시작한다.</summary>
        public static List<object> Take()
        {
            var images = new List<object>();
            foreach (Load load in s_Loads)
            {
                if (load.frames == 0) continue;
                images.Add(new Dictionary<string, object>
                {
                    ["path"] = load.path, ["picture"] = load.picture, ["frames"] = load.frames, ["ms"] = System.Math.Round(load.ms),
                });
                load.frames = 0;
                load.ms = 0;
            }
            s_Loads.RemoveAll(load => load.finished);
            return images;
        }

        // 화면에 그려지고 있는지: 자신과 조상 가운데 꺼졌거나(display: none), 숨겼거나, 투명한 것이 없다
        // ponytail: 화면 밖으로 나간 이미지, 잘린 이미지, 다른 요소에 가려진 이미지는 가리지 않는다(uGUI와 같은 한계)
        static bool Showing(VisualElement element)
        {
            if (element.resolvedStyle.visibility != Visibility.Visible) return false;
            for (VisualElement e = element; e != null; e = e.hierarchy.parent)
                if (e.resolvedStyle.display == DisplayStyle.None || e.resolvedStyle.opacity <= 0f) return false;
            return true;
        }

        // 이 요소가 지금 보여 주는 그림. 없으면 null
        static Object PictureOf(VisualElement element)
        {
            if (element is Image image)
                return image.image != null ? image.image : image.sprite != null ? image.sprite : (Object)image.vectorImage;
            Background background = element.resolvedStyle.backgroundImage;
            return background.texture != null ? background.texture
                : background.sprite != null ? background.sprite
                : background.renderTexture != null ? background.renderTexture : (Object)background.vectorImage;
        }

        // layout과 같은 경로: 문서(GameObject의 이름)부터의 이름을 /로 이은 것
        static string PathOf(VisualElement element)
        {
            var names = new List<string>();
            VisualElement root = null;
            foreach (UIDocument document in Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
                if (document.rootVisualElement != null && (document.rootVisualElement == element || document.rootVisualElement.Contains(element)))
                {
                    root = document.rootVisualElement;
                    names.Add(document.gameObject.name);
                }
            var below = new List<string>();
            for (VisualElement e = element; e != null && e != root; e = e.hierarchy.parent) below.Add(UitkDumper.NameOf(e));
            below.Reverse();
            names.AddRange(below);
            return string.Join("/", names);
        }
    }
}
