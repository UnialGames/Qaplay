using System;
using System.Collections.Generic;

namespace Qaplay
{
    /// <summary>
    /// 사람의 조작 기록이 쌓이는 곳. 입력을 듣는 것은 UI 어댑터들(uGUI의 UguiRecorder, UI Toolkit의 UitkRecorder)이고,
    /// 들은 조작을 Record로 여기에 넣는다. UI 시스템이 여럿이어도 조작은 일어난 순서로 한 줄에 쌓인다.
    /// 듣는 동안의 조작은 History(버그 제보에 붙는 재현 스텝)로 남고, Start와 Stop 사이의 것은 Lines(Rules 창의 기록)에도 쌓인다.
    /// </summary>
    public static class UiRecording
    {
        /// <summary>기록된 줄. 명령이거나, 기록하지 못한 터치를 알리는 주석이다.</summary>
        public static readonly List<string> Lines = new List<string>();
        /// <summary>줄이 늘거나 기록 상태가 바뀌면 불린다.</summary>
        public static event Action Changed;
        public static bool IsRecording { get; private set; }

        // 최근 조작 이력: 5분 이내, 최대 200개
        const float HistorySeconds = 300f;
        const int HistoryMax = 200;
        static readonly List<KeyValuePair<float, string>> s_History = new List<KeyValuePair<float, string>>();
        static bool s_Hooked;

        /// <summary>앞서 기록한 줄을 지우고 새로 기록을 시작한다. 등록된 UI 어댑터들이 입력을 듣기 시작한다.</summary>
        public static void Start()
        {
            UiSystem.Registered.ListenHistory();
            if (IsRecording) return;
            Lines.Clear();
            IsRecording = true;
            Changed?.Invoke();
        }

        public static void Stop()
        {
            if (!IsRecording) return;
            IsRecording = false;
            Changed?.Invoke();
        }

        /// <summary>어댑터가 들은 조작 하나(규칙 파일의 한 줄).</summary>
        public static void Record(string line)
        {
            if (!s_Hooked)
            {
                s_Hooked = true;
                UnityEngine.Application.quitting += () =>
                {
                    IsRecording = false;
                    s_History.Clear();
                };
            }
            s_History.Add(new KeyValuePair<float, string>(UnityEngine.Time.realtimeSinceStartup, line));
            if (s_History.Count > HistoryMax) s_History.RemoveAt(0);
            if (!IsRecording) return;
            Lines.Add(line);
            Changed?.Invoke();
        }

        /// <summary>최근 조작(5분 이내, 최대 200개)을 오래된 것부터 돌려준다.</summary>
        public static List<string> History()
        {
            s_History.RemoveAll(entry => UnityEngine.Time.realtimeSinceStartup - entry.Key > HistorySeconds);
            return s_History.ConvertAll(entry => entry.Value);
        }

        /// <summary>지금까지의 조작 이력을 버린다. 이 뒤의 조작부터 다시 쌓인다.</summary>
        public static void ForgetHistory() => s_History.Clear();

        /// <summary>기록한 줄을 규칙 파일의 내용으로 돌려준다.</summary>
        public static string ToYaml() => string.Join("\n", Lines) + "\n";

        /// <summary>
        /// 어댑터가 건다(이름은 어댑터의 이름): 그 자리(화면에 대한 비율, 왼쪽 위 원점)를 누르면 자기 UI의 요소가 받아 자기가 기록하는지.
        /// 한 번의 누름을 두 UI 시스템이 함께 듣는 화면에서, 남의 요소를 누른 것을 "받는 요소가 없다"고 적지 않게 한다.
        /// </summary>
        public static readonly Dictionary<string, Func<float, float, bool>> Takes = new Dictionary<string, Func<float, float, bool>>();

        public static bool TakenByAnother(string adapter, float x, float y)
        {
            foreach (KeyValuePair<string, Func<float, float, bool>> pair in Takes)
                if (pair.Key != adapter && pair.Value(x, y)) return true;
            return false;
        }

        /// <summary>그 자리(화면에 대한 비율, 왼쪽 위 원점)를 눌렀는데 입력을 받는 요소가 없었다는 주석 줄.</summary>
        public static string NothingAt(float x, float y) =>
            string.Format(System.Globalization.CultureInfo.InvariantCulture, "# not recorded: no element takes a tap at ({0:0.###}, {1:0.###})", x, y);
    }
}
