using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace Qaplay
{
    /// <summary>
    /// UI Toolkit의 요소에 qaplay가 볼 표시를 붙인다(uGUI의 QaplayId 컴포넌트에 해당한다).
    /// <code>
    /// QaplayElement.Id(buyButton, "shop.buy");   // dump의 id에 나오고 셀렉터의 id 조건으로 찾는다
    /// QaplayElement.Tappable(card);              // 버튼이 아닌 요소가 클릭을 받는다고 알린다
    /// </code>
    /// GameValues처럼 QA 빌드(QAPLAY 심벌)와 에디터에서만 컴파일되고, 출시 빌드에서는 호출 자체가 사라진다.
    /// </summary>
    public static class QaplayElement
    {
        internal sealed class Mark
        {
            public string id;
            public bool tappable;
        }

        // 요소가 사라지면 표시도 함께 사라진다
        static readonly ConditionalWeakTable<VisualElement, Mark> Marks = new ConditionalWeakTable<VisualElement, Mark>();

        [Conditional("QAPLAY"), Conditional("UNITY_EDITOR")]
        public static void Id(VisualElement element, string id)
        {
            if (element == null) throw new ArgumentNullException(nameof(element));
            Marks.GetOrCreateValue(element).id = string.IsNullOrEmpty(id) ? null : id;
        }

        /// <summary>
        /// 버튼, 토글 같은 조작 요소가 아닌데 클릭을 받는 요소(콜백을 직접 건 카드 등). UI Toolkit은 요소에 걸린 콜백을 밖에서 알 수 없어,
        /// 알려 주지 않으면 그런 요소는 "입력을 받지 않는다"로 나온다.
        /// </summary>
        [Conditional("QAPLAY"), Conditional("UNITY_EDITOR")]
        public static void Tappable(VisualElement element)
        {
            if (element == null) throw new ArgumentNullException(nameof(element));
            Marks.GetOrCreateValue(element).tappable = true;
        }

        internal static Mark Of(VisualElement element) => Marks.TryGetValue(element, out Mark mark) ? mark : null;
    }
}
