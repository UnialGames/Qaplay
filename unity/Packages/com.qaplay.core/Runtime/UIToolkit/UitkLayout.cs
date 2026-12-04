using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Qaplay.UIToolkit
{
    /// <summary>
    /// layout 명령의 UI Toolkit 쪽: 글자의 크기와 그려지는 범위, 무엇이 위에 있는지를 답한다. 판정은 Core의 UiLayout이 한다(uGUI와 같은 판정).
    /// protocol/README.md의 layout.
    /// </summary>
    public sealed class UitkLayout : ILayoutProbe
    {
        // 글자를 잰 크기는 글꼴에 따라 칸을 조금 넘는다. 글자 크기의 이 비율까지는 넘침으로 보지 않는다
        const float SlackPerFontSize = 0.15f;

        // 문서 순서: 뒤에 오는 요소가 위에 그려진다. 덮였는지를 가릴 때 쓴다
        readonly Dictionary<VisualElement, int> m_Order = new Dictionary<VisualElement, int>();

        UitkLayout(UiDump dump)
        {
            foreach (UiNode root in dump.roots) Number(root);
        }

        void Number(UiNode node)
        {
            m_Order[(VisualElement)node.handle] = m_Order.Count;
            foreach (UiNode child in node.children) Number(child);
        }

        public static List<LayoutIssue> Check(ICollection<string> checks = null)
        {
            var dump = new UiDump { screenWidth = Screen.width, screenHeight = Screen.height };
            UitkDumper.Dump(dump);
            return UiLayout.Check(dump, new UitkLayout(dump), checks);
        }

        public string Overflow(UiNode node) => node.handle is TextElement text ? OverflowOf(text) : null;

        public bool DrawnText(UiNode node, out Rect rect)
        {
            if (node.handle is TextElement text) return DrawnText(text, out rect);
            rect = default;
            return false;
        }

        public bool Contains(UiNode outer, UiNode inner) => ((VisualElement)outer.handle).Contains((VisualElement)inner.handle);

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
            element.style.overflow.keyword == StyleKeyword.Undefined && element.style.overflow.value == UnityEngine.UIElements.Overflow.Hidden;

        // ---- 요소 겹침 ----

        // 이 요소의 가운데 위에, 겹침을 보는 요소가 아닌 무언가(팝업의 바탕, 덮개)가 입력을 막고 있는지.
        // ponytail: 가운데 한 점의 맨 위 요소만 본다(uGUI와 같은 한계). 입력을 받지 않는 바탕(pickingMode: Ignore)은 덮개로 보지 못한다
        public bool Covered(UiNode node, Rect rect, HashSet<object> owners)
        {
            var element = (VisualElement)node.handle;
            IPanel panel = element.panel;
            if (panel == null) return false;
            Rect whole = panel.visualTree.worldBound;
            VisualElement top = panel.Pick(new Vector2(whole.x + rect.center.x * whole.width, whole.y + rect.center.y * whole.height));
            if (top == null) return false;
            // 자신과 자손, 그리고 조상(조상은 늘 뒤에 그려진다)은 덮개가 아니다
            if (top == element || element.Contains(top) || top.Contains(element)) return false;
            // 겹침을 보는 다른 요소가 위에 있는 것은 덮인 것이 아니라 겹친 것이다
            for (VisualElement e = top; e != null; e = e.hierarchy.parent)
                if (owners.Contains(e)) return false;
            // 문서에서 뒤에 오는 요소만 위에 그려진다
            return m_Order.TryGetValue(top, out int above) && above > m_Order[element];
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
