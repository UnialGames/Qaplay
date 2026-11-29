using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Qaplay.UIToolkit
{
    /// <summary>
    /// UI Toolkit 화면의 배치 문제: 글자 넘침, 요소 겹침. 무엇을 문제로 보는지와 결과의 형식은 uGUI(UguiLayout)와 같다.
    /// protocol/README.md의 layout.
    /// </summary>
    public static class UitkLayout
    {
        // 겹친 넓이가 작은 쪽 넓이의 이 비율이 안 되면 넘어간다. uGUI와 같은 값이다
        const float MinOverlapShare = 0.01f;
        // 글자를 잰 크기는 글꼴에 따라 칸을 조금 넘는다. 글자 크기의 이 비율까지는 넘침으로 보지 않는다
        const float SlackPerFontSize = 0.15f;

        // 겹침을 볼 요소 하나: 누를 수 있는 요소, 또는 누를 수 있는 요소에 들어 있지 않은 글자
        sealed class Candidate
        {
            public UiNode node;
            public string path;
            public VisualElement element;
            /// <summary>화면에서 차지하는 영역(정규화 좌표). 누를 수 있는 요소는 자기 칸, 글자는 그려지는 범위이고 자르는 조상만큼 줄어 있다.</summary>
            public Rect rect;
        }

        public static List<object> Check(ICollection<string> checks = null)
        {
            var issues = new List<object>();
            var candidates = new List<Candidate>();
            // 문서 순서: 뒤에 오는 요소가 위에 그려진다. 덮였는지를 가릴 때 쓴다
            var order = new Dictionary<VisualElement, int>();
            bool overflow = checks == null || checks.Contains("overflow"), overlap = checks == null || checks.Contains("overlap");

            var dump = new UiDump { screenWidth = Screen.width, screenHeight = Screen.height };
            UitkDumper.Dump(dump);
            foreach (UiNode root in dump.roots) Walk(root, root.name, false, overflow, overlap ? candidates : null, order, issues);
            if (overlap) Overlaps(candidates, order, issues);
            return issues;
        }

        static void Walk(UiNode node, string path, bool insideInteractable, bool overflow, List<Candidate> candidates,
            Dictionary<VisualElement, int> order, List<object> issues)
        {
            var element = (VisualElement)node.handle;
            order[element] = order.Count;
            if (node.visible)
            {
                if (overflow && element is TextElement text)
                {
                    string reason = OverflowOf(text);
                    if (reason != null)
                        issues.Add(new Dictionary<string, object>
                        {
                            ["kind"] = "overflow", ["reason"] = reason, ["path"] = path, ["element"] = node.ToData(false),
                        });
                }
                if (candidates != null)
                {
                    // 버튼 안의 글자는 버튼의 일부다. 따로 세면 버튼 둘의 겹침 하나가 여러 건으로 나온다
                    Rect rect = default;
                    bool take = node.interactable
                        ? Clip(new Rect(node.x, node.y, node.w, node.h), node, out rect)
                        : !insideInteractable && node.type == "Text" && DrawnText((TextElement)element, out rect) && Clip(rect, node, out rect);
                    if (take) candidates.Add(new Candidate { node = node, path = path, element = element, rect = rect });
                }
            }
            insideInteractable |= node.interactable;
            foreach (UiNode child in node.children)
                Walk(child, path + "/" + child.name, insideInteractable, overflow, candidates, order, issues);
        }

        // ---- 글자 넘침 ----

        static bool Wraps(TextElement text) =>
            text.resolvedStyle.whiteSpace != WhiteSpace.NoWrap && text.resolvedStyle.whiteSpace != WhiteSpace.Pre;

        // 글자를 다 그리는 데 필요한 크기. 줄을 바꾸는 글자는 칸의 폭에 맞춰 잰 높이다
        static Vector2 Needed(TextElement text, Rect box) => Wraps(text)
            ? text.MeasureTextSize(text.text, box.width, VisualElement.MeasureMode.Exactly, 0f, VisualElement.MeasureMode.Undefined)
            : text.MeasureTextSize(text.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined);

        // 글자가 자기 칸에 다 들어가지 않았으면 그 모양을 돌려준다: truncated(잘림), spilled(삐져나옴). 문제가 없으면 null
        static string OverflowOf(TextElement text)
        {
            if (string.IsNullOrEmpty(text.text)) return null;
            // 잘림: 말줄임표로 줄였다
            if (text.isElided) return "truncated";
            Rect box = text.contentRect;
            if (float.IsNaN(box.width) || box.width <= 0f || box.height <= 0f) return null;
            float slack = Mathf.Max(1f, text.resolvedStyle.fontSize * SlackPerFontSize);
            Vector2 needed = Needed(text, box);
            bool over = Wraps(text) ? needed.y > box.height + slack : needed.x > box.width + slack || needed.y > box.height + slack;
            if (!over) return null;
            // 칸 밖을 자르는 글자(overflow: hidden)는 잘린 것이고, 그대로 그리는 글자는 삐져나온 것이다
            return ClipsItself(text) ? "truncated" : "spilled";
        }

        // ponytail: 요소에 직접 준 overflow만 본다(UitkDumper의 자르는 영역과 같은 한계). USS로 자르게 한 글자는 "삐져나옴"으로 나온다
        static bool ClipsItself(VisualElement element) =>
            element.style.overflow.keyword == StyleKeyword.Undefined && element.style.overflow.value == Overflow.Hidden;

        // ---- 요소 겹침 ----

        static void Overlaps(List<Candidate> candidates, Dictionary<VisualElement, int> order, List<object> issues)
        {
            // 팝업이나 패널 뒤에 깔린 요소는 뺀다. 가려져 있는 것과 그 위의 것이 겹치는 것은 의도된 모습이다
            var owners = new HashSet<VisualElement>();
            foreach (Candidate candidate in candidates) owners.Add(candidate.element);
            List<Candidate> shown = candidates.FindAll(c => !BehindSomething(c, owners, order));

            for (int i = 0; i < shown.Count; i++)
            for (int j = i + 1; j < shown.Count; j++)
            {
                Candidate a = shown[i], b = shown[j];
                // 부모와 자손은 겹치는 것이 당연하다
                if (a.element.Contains(b.element) || b.element.Contains(a.element)) continue;
                float width = Mathf.Min(a.rect.xMax, b.rect.xMax) - Mathf.Max(a.rect.xMin, b.rect.xMin);
                float height = Mathf.Min(a.rect.yMax, b.rect.yMax) - Mathf.Max(a.rect.yMin, b.rect.yMin);
                if (width <= 0f || height <= 0f) continue;
                float share = width * height / Mathf.Min(a.rect.width * a.rect.height, b.rect.width * b.rect.height);
                if (share < MinOverlapShare) continue;
                issues.Add(new Dictionary<string, object>
                {
                    ["kind"] = "overlap", ["share"] = Math.Round(Mathf.Min(share, 1f), 2),
                    ["path"] = a.path, ["element"] = a.node.ToData(false),
                    ["otherPath"] = b.path, ["otherElement"] = b.node.ToData(false),
                });
            }
        }

        // 이 요소의 가운데 위에, 겹침을 보는 요소가 아닌 무언가(팝업의 바탕, 덮개)가 입력을 막고 있는지.
        // ponytail: 가운데 한 점의 맨 위 요소만 본다(uGUI와 같은 한계). 입력을 받지 않는 바탕(pickingMode: Ignore)은 덮개로 보지 못한다
        static bool BehindSomething(Candidate candidate, HashSet<VisualElement> owners, Dictionary<VisualElement, int> order)
        {
            IPanel panel = candidate.element.panel;
            if (panel == null) return false;
            Rect whole = panel.visualTree.worldBound;
            VisualElement top = panel.Pick(new Vector2(whole.x + candidate.rect.center.x * whole.width, whole.y + candidate.rect.center.y * whole.height));
            if (top == null) return false;
            // 자신과 자손, 그리고 조상(조상은 늘 뒤에 그려진다)은 덮개가 아니다
            if (top == candidate.element || candidate.element.Contains(top) || top.Contains(candidate.element)) return false;
            // 겹침을 보는 다른 요소가 위에 있는 것은 덮인 것이 아니라 겹친 것이다
            for (VisualElement e = top; e != null; e = e.hierarchy.parent)
                if (owners.Contains(e)) return false;
            // 문서에서 뒤에 오는 요소만 위에 그려진다
            return order.TryGetValue(top, out int above) && above > order[candidate.element];
        }

        // 자르는 조상(스크롤 영역 등)에 잘린 뒤의 영역. 남는 것이 없으면 false
        static bool Clip(Rect rect, UiNode node, out Rect clipped)
        {
            clipped = Rect.MinMaxRect(
                Mathf.Max(rect.xMin, node.clipMinX), Mathf.Max(rect.yMin, node.clipMinY),
                Mathf.Min(rect.xMax, node.clipMaxX), Mathf.Min(rect.yMax, node.clipMaxY));
            return clipped.width > 0f && clipped.height > 0f;
        }

        // 글자가 그려지는 범위(정규화 좌표, 왼쪽 위 원점): 잰 크기를 칸 안에서 정렬에 맞춰 놓은 것. 칸이 넉넉해도 글자가 닿지 않으면
        // 겹친 것이 아니고, 칸 밖으로 삐져나온 글자는 그 자리에서 겹친다. 그릴 글자가 없으면 false
        // ponytail: 줄마다의 폭은 보지 않고 가장 긴 줄의 폭으로 된 사각형 하나로 본다
        static bool DrawnText(TextElement text, out Rect rect)
        {
            rect = default;
            if (string.IsNullOrEmpty(text.text) || text.panel == null) return false;
            Rect box = text.contentRect;
            if (float.IsNaN(box.width) || box.width <= 0f || box.height <= 0f) return false;
            Vector2 size = Needed(text, box);
            if (size.x <= 0f || size.y <= 0f) return false;
            if (Wraps(text)) size.x = Mathf.Min(size.x, box.width);

            TextAnchor align = text.resolvedStyle.unityTextAlign;
            int column = (int)align % 3, row = (int)align / 3; // 0: 왼쪽/위, 1: 가운데, 2: 오른쪽/아래
            float x = column == 0 ? box.xMin : column == 1 ? box.center.x - size.x / 2f : box.xMax - size.x;
            float y = row == 0 ? box.yMin : row == 1 ? box.center.y - size.y / 2f : box.yMax - size.y;
            var drawn = new Rect(x, y, size.x, size.y);
            if (ClipsItself(text))
                drawn = Rect.MinMaxRect(Mathf.Max(drawn.xMin, box.xMin), Mathf.Max(drawn.yMin, box.yMin), Mathf.Min(drawn.xMax, box.xMax), Mathf.Min(drawn.yMax, box.yMax));

            Rect world = text.LocalToWorld(drawn), whole = text.panel.visualTree.worldBound;
            rect = new Rect((world.x - whole.x) / whole.width, (world.y - whole.y) / whole.height, world.width / whole.width, world.height / whole.height);
            return rect.width > 0f && rect.height > 0f;
        }
    }
}
