using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Qaplay.UGUI
{
    /// <summary>
    /// layout 명령의 uGUI 쪽: 글자의 크기와 그려진 범위, 무엇이 위에 있는지를 답한다. 판정은 Core의 UiLayout이 한다.
    /// protocol/README.md의 layout.
    /// </summary>
    public sealed class UguiLayout : ILayoutProbe
    {
        // TextMesh Pro의 글자 범위는 글꼴에 따라 영역을 조금 넘는다(기울임, 삐침). 글자 크기의 이 비율까지는 넘침으로 보지 않는다
        const float SlackPerFontSize = 0.15f;

        static readonly List<RaycastResult> Hits = new List<RaycastResult>();
        static readonly Vector3[] Corners = new Vector3[4];

        readonly UiDump m_Dump;

        UguiLayout(UiDump dump)
        {
            m_Dump = dump;
        }

        /// <summary>문제 목록. checks가 null이면 모든 검사를 한다.</summary>
        public static List<LayoutIssue> Check(ICollection<string> checks = null)
        {
            // 방금 바뀐 글자와 배치가 반영된 뒤의 모습으로 판정한다
            Canvas.ForceUpdateCanvases();
            UiDump dump = UguiDumper.Dump();
            return UiLayout.Check(dump, new UguiLayout(dump), checks);
        }

        static Transform TransformOf(UiNode node) => ((GameObject)node.handle).transform;

        public string Overflow(UiNode node) => Overflow((GameObject)node.handle);

        public bool DrawnText(UiNode node, out Rect rect) => DrawnText((GameObject)node.handle, out rect);

        public bool Contains(UiNode outer, UiNode inner) => TransformOf(inner).IsChildOf(TransformOf(outer));

        // ---- 글자 넘침 ----

        // 글자가 자기 영역에 다 들어가지 않았으면 그 모양을 돌려준다: truncated(잘림), spilled(삐져나옴). 문제가 없으면 null
        static string Overflow(GameObject go)
        {
            var tmp = go.GetComponent<TMP_Text>();
            if (tmp != null && tmp.enabled && !string.IsNullOrEmpty(tmp.text))
            {
                // 잘림: 말줄임표나 자르기 모드에서 들어가지 않은 글자를 버렸다
                if (tmp.isTextTruncated) return "truncated";
                // 삐져나옴: 그려진 글자의 범위가 영역을 벗어났다. 글꼴의 삐침만큼은 봐준다
                Bounds drawn = tmp.textBounds;
                Rect box = tmp.rectTransform.rect;
                float slack = Mathf.Max(1f, tmp.fontSize * SlackPerFontSize);
                if (drawn.size.x > 0f && (drawn.min.x < box.xMin - slack || drawn.max.x > box.xMax + slack
                                          || drawn.min.y < box.yMin - slack || drawn.max.y > box.yMax + slack))
                    return "spilled";
                return null;
            }

            var legacy = go.GetComponent<Text>();
            if (legacy != null && legacy.enabled && !string.IsNullOrEmpty(legacy.text))
            {
                Rect box = legacy.rectTransform.rect;
                // 잘림: 그려진 글자 수가 전체보다 적다(자르는 모드, 또는 맞춤 크기의 최소로도 들어가지 않음).
                // 서식 태그는 글자로 세지 않으므로 태그가 있으면 견줄 수 없다.
                // 삐져나옴보다 먼저 본다: 가로로는 넘치게 두었어도 세로로 잘려 한 글자도 그려지지 않은 글자는 삐져나온 것이 아니다
                bool tagged = legacy.supportRichText && legacy.text.IndexOf('<') >= 0;
                if (!tagged && legacy.cachedTextGenerator.characterCountVisible < legacy.text.Length) return "truncated";
                // 삐져나옴: 넘치게 두는 모드에서 필요한 크기가 영역보다 크다
                if (legacy.horizontalOverflow == HorizontalWrapMode.Overflow && legacy.preferredWidth > box.width + 1f) return "spilled";
                if (legacy.verticalOverflow == VerticalWrapMode.Overflow && legacy.preferredHeight > box.height + 1f) return "spilled";
            }
            return null;
        }

        // ---- 요소 겹침 ----

        // 이 요소의 가운데 위에, 겹침을 보는 요소가 아닌 무언가(팝업의 바탕, 덮개)가 입력을 막고 있는지.
        // ponytail: 가운데 한 점만 본다. 절반만 덮인 요소는 가운데가 어디냐에 따라 갈린다.
        // 입력을 막지 않는(raycastTarget이 꺼진) 바탕은 덮개로 보지 못한다. Canvas가 여럿이면 sortingOrder로만 위아래를 가린다
        public bool Covered(UiNode node, Rect rect, HashSet<object> owners)
        {
            Transform transform = TransformOf(node);
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null) return false;
            var pointer = new PointerEventData(eventSystem)
            {
                position = new Vector2(rect.center.x * m_Dump.screenWidth, (1f - rect.center.y) * m_Dump.screenHeight)
            };
            eventSystem.RaycastAll(pointer, Hits);

            int order = 0, depth = -1;
            foreach (Graphic graphic in transform.GetComponentsInChildren<Graphic>())
            {
                depth = Mathf.Max(depth, graphic.depth);
                if (graphic.canvas != null) order = graphic.canvas.rootCanvas.sortingOrder;
            }
            foreach (RaycastResult hit in Hits)
            {
                if (!(hit.module is GraphicRaycaster)) continue;
                Transform top = hit.gameObject.transform;
                // 자신과 자손, 그리고 조상(조상은 늘 뒤에 그려진다)은 덮개가 아니다
                if (top.IsChildOf(transform) || transform.IsChildOf(top)) continue;
                // 겹침을 보는 다른 요소가 위에 있는 것은 덮인 것이 아니라 겹친 것이다
                if (OwnedBy(top, owners)) continue;
                if (hit.sortingOrder > order || (hit.sortingOrder == order && hit.depth > depth)) return true;
            }
            return false;
        }

        static bool OwnedBy(Transform transform, HashSet<object> owners)
        {
            for (; transform != null; transform = transform.parent)
                if (owners.Contains(transform.gameObject)) return true;
            return false;
        }

        // 글자가 실제로 그려진 범위(정규화 좌표, 왼쪽 위 원점). 칸이 넉넉해도 글자가 닿지 않으면 겹친 것이 아니고,
        // 칸 밖으로 삐져나온 글자는 그 자리에서 겹친다. 그려진 글자가 없으면 false
        static bool DrawnText(GameObject go, out Rect rect)
        {
            rect = default;
            Vector2 min, max;
            var graphic = go.GetComponent<Graphic>();
            if (graphic is TMP_Text tmp)
            {
                Bounds drawn = tmp.textBounds;
                if (drawn.size.x <= 0f || drawn.size.y <= 0f) return false;
                min = drawn.min; max = drawn.max;
            }
            else if (graphic is Text legacy)
            {
                IList<UIVertex> verts = legacy.cachedTextGenerator.verts;
                if (verts.Count == 0) return false;
                min = max = verts[0].position;
                foreach (UIVertex vert in verts)
                {
                    min = Vector2.Min(min, vert.position);
                    max = Vector2.Max(max, vert.position);
                }
                // 생성기의 좌표는 픽셀 단위다. 그릴 때처럼 요소의 단위로 바꾼다
                float unitsPerPixel = 1f / legacy.pixelsPerUnit;
                min *= unitsPerPixel; max *= unitsPerPixel;
                if (max.x <= min.x || max.y <= min.y) return false;
            }
            else return false;

            if (graphic.canvas == null) return false;
            Camera cam = UguiDumper.CameraOf(graphic.canvas.rootCanvas);
            Transform t = go.transform;
            Corners[0] = new Vector3(min.x, min.y); Corners[1] = new Vector3(min.x, max.y);
            Corners[2] = new Vector3(max.x, max.y); Corners[3] = new Vector3(max.x, min.y);
            float left = float.MaxValue, bottom = float.MaxValue, right = float.MinValue, top = float.MinValue;
            foreach (Vector3 corner in Corners)
            {
                Vector2 p = RectTransformUtility.WorldToScreenPoint(cam, t.TransformPoint(corner));
                left = Mathf.Min(left, p.x); right = Mathf.Max(right, p.x);
                bottom = Mathf.Min(bottom, p.y); top = Mathf.Max(top, p.y);
            }
            // Unity 화면 좌표는 왼쪽 아래 원점, 프로토콜은 왼쪽 위 원점
            rect = Rect.MinMaxRect(left / Screen.width, 1f - top / Screen.height, right / Screen.width, 1f - bottom / Screen.height);
            return true;
        }
    }
}
