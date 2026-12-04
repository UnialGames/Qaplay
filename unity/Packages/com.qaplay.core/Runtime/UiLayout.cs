using System;
using System.Collections.Generic;
using UnityEngine;

namespace Qaplay
{
    /// <summary>배치 문제 하나: 글자 넘침(overflow) 또는 요소 겹침(overlap). 프로토콜의 모양으로는 ToData가 바꾼다(protocol/README.md의 layout).</summary>
    public sealed class LayoutIssue
    {
        public string kind;
        /// <summary>넘침의 모양: truncated(잘림), spilled(삐져나옴).</summary>
        public string reason;
        /// <summary>겹친 넓이가 작은 쪽 넓이에서 차지하는 비율(소수 둘째 자리까지).</summary>
        public double share;
        public string path, otherPath;
        public UiNode element, otherElement;

        public Dictionary<string, object> ToData()
        {
            if (kind == "overflow")
                return new Dictionary<string, object> { ["kind"] = kind, ["reason"] = reason, ["path"] = path, ["element"] = element.ToData(false) };
            return new Dictionary<string, object>
            {
                ["kind"] = kind, ["share"] = share, ["path"] = path, ["element"] = element.ToData(false),
                ["otherPath"] = otherPath, ["otherElement"] = otherElement.ToData(false),
            };
        }
    }

    /// <summary>
    /// 배치 판정에 어댑터가 내는 것: 그 UI 시스템만 아는 글자의 크기, 그려진 범위, 위아래. 무엇을 넘침과 겹침으로 보는지는 UiLayout이 정한다.
    /// node는 어댑터가 낸 dump의 것이고 handle이 그 UI 시스템의 요소다.
    /// </summary>
    public interface ILayoutProbe
    {
        /// <summary>글자가 자기 칸에 다 들어가지 않았으면 그 모양(truncated, spilled). 글자가 아니거나 문제가 없으면 null.</summary>
        string Overflow(UiNode node);

        /// <summary>글자가 실제로 그려진 범위(정규화 좌표, 왼쪽 위 원점). 그려진 글자가 없으면 false.</summary>
        bool DrawnText(UiNode node, out Rect rect);

        /// <summary>inner가 outer 안에 있는지(outer의 자손).</summary>
        bool Contains(UiNode outer, UiNode inner);

        /// <summary>그 영역의 가운데 위에, 겹침을 보는 요소들(owners: 그 handle들)이 아닌 무언가(팝업의 바탕, 덮개)가 입력을 막고 있는지.</summary>
        bool Covered(UiNode node, Rect rect, HashSet<object> owners);
    }

    /// <summary>화면 배치의 판정: 글자 넘침, 요소 겹침. 어댑터는 자기 화면을 dump로 내고 ILayoutProbe로 물음에 답한다.</summary>
    public static class UiLayout
    {
        // 겹친 넓이가 작은 쪽 넓이의 이 비율이 안 되면 넘어간다. 맞닿은 테두리나 계산 오차를 겹침으로 보지 않는다
        const float MinOverlapShare = 0.01f;

        // 겹침을 볼 요소 하나: 누를 수 있는 요소, 또는 누를 수 있는 요소에 들어 있지 않은 글자
        sealed class Candidate
        {
            public UiNode node;
            public string path;
            /// <summary>화면에서 차지하는 영역(정규화 좌표). 누를 수 있는 요소는 자기 칸, 글자는 그려진 범위이고 자르는 조상만큼 줄어 있다.</summary>
            public Rect rect;
        }

        /// <summary>checks는 UiSystem.LayoutChecks 가운데 몇 개, null이면 전부.</summary>
        public static List<LayoutIssue> Check(UiDump dump, ILayoutProbe probe, ICollection<string> checks)
        {
            var issues = new List<LayoutIssue>();
            var candidates = new List<Candidate>();
            bool overflow = checks == null || checks.Contains("overflow"), overlap = checks == null || checks.Contains("overlap");
            foreach (UiNode root in dump.roots) Walk(root, root.name, false, overflow, overlap ? candidates : null, probe, issues);
            if (overlap) Overlaps(candidates, probe, issues);
            return issues;
        }

        static void Walk(UiNode node, string path, bool insideInteractable, bool overflow, List<Candidate> candidates, ILayoutProbe probe, List<LayoutIssue> issues)
        {
            if (node.visible)
            {
                if (overflow && probe.Overflow(node) is string reason)
                    issues.Add(new LayoutIssue { kind = "overflow", reason = reason, path = path, element = node });
                if (candidates != null)
                {
                    // 버튼 안의 글자는 버튼의 일부다. 따로 세면 버튼 둘의 겹침 하나가 여러 건으로 나온다
                    Rect rect = default;
                    bool take = node.interactable
                        ? Clip(new Rect(node.x, node.y, node.w, node.h), node, out rect)
                        : !insideInteractable && node.type == "Text" && probe.DrawnText(node, out rect) && Clip(rect, node, out rect);
                    if (take) candidates.Add(new Candidate { node = node, path = path, rect = rect });
                }
            }
            insideInteractable |= node.interactable;
            foreach (UiNode child in node.children)
                Walk(child, path + "/" + child.name, insideInteractable, overflow, candidates, probe, issues);
        }

        static void Overlaps(List<Candidate> candidates, ILayoutProbe probe, List<LayoutIssue> issues)
        {
            // 팝업이나 패널 뒤에 깔린 요소는 뺀다. 가려져 있는 것과 그 위의 것이 겹치는 것은 의도된 모습이다
            var owners = new HashSet<object>();
            foreach (Candidate candidate in candidates) owners.Add(candidate.node.handle);
            List<Candidate> shown = candidates.FindAll(c => !probe.Covered(c.node, c.rect, owners));

            for (int i = 0; i < shown.Count; i++)
            for (int j = i + 1; j < shown.Count; j++)
            {
                Candidate a = shown[i], b = shown[j];
                // 부모와 자손은 겹치는 것이 당연하다
                if (probe.Contains(a.node, b.node) || probe.Contains(b.node, a.node)) continue;
                float width = Mathf.Min(a.rect.xMax, b.rect.xMax) - Mathf.Max(a.rect.xMin, b.rect.xMin);
                float height = Mathf.Min(a.rect.yMax, b.rect.yMax) - Mathf.Max(a.rect.yMin, b.rect.yMin);
                if (width <= 0f || height <= 0f) continue;
                float share = width * height / Mathf.Min(a.rect.width * a.rect.height, b.rect.width * b.rect.height);
                if (share < MinOverlapShare) continue;
                issues.Add(new LayoutIssue
                {
                    kind = "overlap", share = Math.Round(Mathf.Min(share, 1f), 2),
                    path = a.path, element = a.node, otherPath = b.path, otherElement = b.node,
                });
            }
        }

        // 자르는 조상(마스크, 스크롤 영역)에 잘린 뒤의 영역. 남는 것이 없으면 false
        static bool Clip(Rect rect, UiNode node, out Rect clipped)
        {
            clipped = Rect.MinMaxRect(
                Mathf.Max(rect.xMin, node.clipMinX), Mathf.Max(rect.yMin, node.clipMinY),
                Mathf.Min(rect.xMax, node.clipMaxX), Mathf.Min(rect.yMax, node.clipMaxY));
            return clipped.width > 0f && clipped.height > 0f;
        }
    }
}
