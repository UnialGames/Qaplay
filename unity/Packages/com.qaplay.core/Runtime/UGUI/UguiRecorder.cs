using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.UI;

namespace Qaplay.UGUI
{
    /// <summary>
    /// 입력 기록. 사람이 누른 요소를 셀렉터로 바꿔 규칙 파일의 줄로 쌓는다. docs/rules.md 7절.
    /// UI 입력 모듈이 쓰는 누르기 액션을 함께 들으므로 마우스, 터치, 펜을 모두 같은 길로 받는다.
    /// </summary>
    // ponytail: 탭만 기록한다(끌기, 길게 누르기, 글자 입력은 규칙 명령이 생길 때 추가).
    // 한 번에 포인터 하나만 따라간다. 두 손가락을 동시에 누르면 먼저 누른 쪽만 기록된다.
    public static class UguiRecorder
    {
        static readonly List<RaycastResult> Hits = new List<RaycastResult>();
        static InputAction s_Click;
        static InputControl s_Down;   // 지금 눌려 있는 포인터
        static Vector2 s_DownAt;
        static string s_Pending;      // 누른 순간에 정해 둔 줄. 떼었을 때 탭으로 확인되면 기록한다

        static bool s_Listening;

        /// <summary>
        /// 입력을 듣기 시작한다. 한 번 켜면 Play가 끝날 때까지 듣는다.
        /// 들은 조작은 UiRecording에 쌓인다.
        /// </summary>
        public static void Listen()
        {
            if (s_Listening) return;
            s_Listening = true;
            InputSystem.onAfterUpdate += Follow;
            Application.quitting += Unlisten;
            Follow();
        }

        static void Unlisten()
        {
            s_Listening = false;
            InputSystem.onAfterUpdate -= Follow;
            Application.quitting -= Unlisten;
            Bind(null);
        }

        // 씬이 바뀌면 EventSystem과 입력 모듈이 새로 생긴다. 지금 쓰이는 모듈의 누르기 액션을 따라간다
        static void Follow()
        {
            EventSystem eventSystem = EventSystem.current;
            var module = eventSystem != null ? eventSystem.GetComponent<InputSystemUIInputModule>() : null;
            Bind(module != null && module.leftClick != null ? module.leftClick.action : null);
        }

        static void Bind(InputAction click)
        {
            if (click == s_Click) return;
            if (s_Click != null)
            {
                s_Click.performed -= OnClick;
                s_Click.canceled -= OnClick;
            }
            s_Click = click;
            s_Down = null;
            if (s_Click != null)
            {
                s_Click.performed += OnClick;
                s_Click.canceled += OnClick;
            }
        }

        // 누름과 뗌이 모두 이리로 온다(액션 종류에 따라 뗌이 performed로도 canceled로도 온다). 버튼의 상태로 구분한다.
        // 이 시점은 UI 입력 모듈이 이번 입력을 처리하기 전이라, 화면은 아직 누르기 전 상태다
        static void OnClick(InputAction.CallbackContext context)
        {
            InputControl control = context.control;
            if (!(control is ButtonControl button)) return;
            // 장치가 뽑히면 액션이 취소되면서 이리로 온다. 사라진 장치의 값은 읽을 수 없다
            if (!control.device.added)
            {
                if (control == s_Down) s_Down = null;
                return;
            }

            if (button.isPressed)
            {
                if (s_Down != null) return; // 눌린 채 값만 바뀜(필압 등)
                s_Down = control;
                s_DownAt = PositionOf(control);
                s_Pending = LineFor(s_DownAt);
            }
            else if (control == s_Down)
            {
                s_Down = null;
                EventSystem eventSystem = EventSystem.current;
                float threshold = eventSystem != null ? eventSystem.pixelDragThreshold : 10f;
                // 누른 자리에서 뗀 것만 탭이다. 멀리 끌고 가서 떼면 스크롤 같은 다른 조작이다
                if (s_Pending == null || Vector2.Distance(PositionOf(control), s_DownAt) > threshold) return;
                UiRecording.Record(s_Pending);
            }
        }

        // 화면 픽셀 좌표(왼쪽 아래 원점). 터치는 그 손가락의 위치, 마우스와 펜은 장치의 위치
        static Vector2 PositionOf(InputControl press)
        {
            if (press.parent is TouchControl touch) return touch.position.ReadValue();
            return press.device is Pointer pointer ? pointer.position.ReadValue() : Vector2.zero;
        }

        // 그 자리를 누르면 입력을 받을 요소를 찾아 tapOn 한 줄로 적는다. 화면 밖이면 null(기록하지 않음)
        static string LineFor(Vector2 position)
        {
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null || position.x < 0f || position.y < 0f
                || position.x > Screen.width || position.y > Screen.height)
                return null;

            // UI 입력 모듈과 같은 방법: 맨 위에 걸린 요소에서 위로 올라가며 클릭을 받는 요소를 찾는다.
            // 버튼 안의 글자를 눌렀으면 버튼이 나온다
            eventSystem.RaycastAll(new PointerEventData(eventSystem) { position = position }, Hits);
            GameObject target = Hits.Count == 0 ? null : ExecuteEvents.GetEventHandler<IPointerClickHandler>(Hits[0].gameObject);
            // 셀렉터는 재생이 찾는 화면(켜진 UI 시스템을 합친 것)에서 하나만 가리키게 고른다. uGUI 화면만 보면 섞인 화면에서 ambiguous가 된다
            UiDump dump = UiSystem.Registered.Dump();
            UiNode node = target == null ? null : NodeOf(dump.roots, target);
            // 그 자리가 UI Toolkit의 요소면 그쪽 어댑터가 기록한다. 여기서 "받는 요소가 없다"고 적지 않는다
            if (node == null && UiRecording.TakenByAnother("ugui", position.x / Screen.width, 1f - position.y / Screen.height)) return null;
            if (node == null) return UiRecording.NothingAt(position.x / Screen.width, 1f - position.y / Screen.height);
            return RuleRecorder.TapLine(RuleRecorder.SelectorFor(dump, node));
        }

        /// <summary>듣고 있는 동안, 그 자리(화면에 대한 비율, 왼쪽 위 원점)를 누르면 클릭을 받는 uGUI 요소가 있는지(IUiAdapter.TakesTap).</summary>
        public static bool Takes(float x, float y)
        {
            EventSystem eventSystem = EventSystem.current;
            if (!s_Listening || eventSystem == null) return false;
            eventSystem.RaycastAll(new PointerEventData(eventSystem) { position = new Vector2(x * Screen.width, (1f - y) * Screen.height) }, Hits);
            return Hits.Count > 0 && ExecuteEvents.GetEventHandler<IPointerClickHandler>(Hits[0].gameObject) != null;
        }

        static UiNode NodeOf(List<UiNode> nodes, GameObject target)
        {
            foreach (UiNode node in nodes)
            {
                if (ReferenceEquals(node.handle, target)) return node;
                UiNode found = NodeOf(node.children, target);
                if (found != null) return found;
            }
            return null;
        }
    }
}
