using System;
using System.Collections;
using System.Collections.Generic;
using Qaplay.Injection;
using UnityEngine;
using static Qaplay.Agent.CommandArgs;

namespace Qaplay.Agent
{
    /// <summary>
    /// 명령 하나: 인자를 검증해 실행하고 result를 채운다. 여러 프레임이 걸리면 코루틴을, 아니면 null을 돌려준다.
    /// 안쪽 코루틴은 직접 한 단계씩 돌린다: 그대로 yield하면 Unity가 대신 돌려서, 거기서 난 오류를 세션이 잡지 못한다.
    /// </summary>
    public delegate IEnumerator AgentCommand(Dictionary<string, object> args, Dictionary<string, object> result);

    /// <summary>터치를 넣는 곳. 실제로는 TouchInjector(가상 터치스크린)이고, 테스트는 받은 점을 적는 가짜를 넣는다.</summary>
    public interface ITouchInput
    {
        /// <summary>넣은 터치가 게임에 닿지 않는 까닭. 닿으면 null.</summary>
        string Problem { get; }

        /// <summary>점들을 함께 눌렀다 떼기를 count번 한다(TouchInjector.Tap).</summary>
        IEnumerator Tap(IReadOnlyList<Vector2> points, int count, int intervalMs);
    }

    sealed class InjectedTouch : ITouchInput
    {
        public string Problem => TouchInjector.Ready ? null : TouchInjector.NotReady;
        public IEnumerator Tap(IReadOnlyList<Vector2> points, int count, int intervalMs) => TouchInjector.Tap(points, count, intervalMs);
    }

    /// <summary>화면을 보고 누르는 명령. 어떤 UI 시스템인지는 UiSystem이 안다.</summary>
    sealed class UiCommands
    {
        readonly UiSystem m_Ui;
        readonly ITouchInput m_Touch;

        public UiCommands(UiSystem ui, ITouchInput touch)
        {
            m_Ui = ui;
            m_Touch = touch;
        }

        public void AddTo(IDictionary<string, AgentCommand> table)
        {
            table["dump"] = Dump;
            table["find"] = Find;
            table["tap"] = Tap;
            table["tapTogether"] = TapTogether;
            table["wait"] = Wait;
            table["layout"] = Layout;
            table["ghosting"] = Ghosting;
        }

        IEnumerator Dump(Dictionary<string, object> args, Dictionary<string, object> result)
        {
            foreach (KeyValuePair<string, object> pair in m_Ui.Dump().ToData())
                result[pair.Key] = pair.Value;
            return null;
        }

        IEnumerator Find(Dictionary<string, object> args, Dictionary<string, object> result)
        {
            List<UiMatch> matches = UiFinder.Find(m_Ui.Dump(), Selector(args));
            result["matches"] = matches.ConvertAll(m => m.ToData());
            result["resolves"] = UiFinder.Resolves(matches);
            return null;
        }

        IEnumerator Tap(Dictionary<string, object> args, Dictionary<string, object> result)
        {
            int count = Int(args, "count") ?? 1;
            int intervalMs = Int(args, "intervalMs") ?? 0;
            if (count < 1 || count > AgentSession.MaxTapCount) throw Bad("count must be 1 to " + AgentSession.MaxTapCount);
            if (intervalMs < 0 || intervalMs > AgentSession.MaxTapIntervalMs) throw Bad("intervalMs must be 0 to " + AgentSession.MaxTapIntervalMs);
            NeedInput();
            return Press(new[] { Selector(args) }, Int(args, "timeoutMs") ?? 0, count, intervalMs, points => result["point"] = PointData(points[0]));
        }

        IEnumerator TapTogether(Dictionary<string, object> args, Dictionary<string, object> result)
        {
            if (!(args.TryGetValue("selectors", out object value) && value is List<object> list)
                || list.Count < 2 || list.Count > TouchInjector.MaxPoints)
                throw Bad("selectors must be an array of 2 to " + TouchInjector.MaxPoints + " selectors");
            List<UiSelector> selectors = list.ConvertAll(s => ToSelector(s as Dictionary<string, object> ?? throw Bad("selectors must be objects")));
            NeedInput();
            return Press(selectors, Int(args, "timeoutMs") ?? 0, 1, 0, points => result["points"] = Array.ConvertAll(points, PointData));
        }

        // 넣은 터치가 게임에 전달되지 않는 프로젝트면 누르지 않고 알린다. 넣고 "눌렀다"고 답하면 눌리지 않은 규칙이 통과한다
        void NeedInput()
        {
            if (m_Touch.Problem is string problem) throw new QaplayException("no_input", problem);
        }

        IEnumerator Press(IReadOnlyList<UiSelector> selectors, int timeoutMs, int count, int intervalMs, Action<Vector2[]> done)
        {
            Vector2[] points = null;
            IEnumerator find = m_Ui.WaitForPoints(selectors, timeoutMs, p => points = p);
            while (find.MoveNext()) yield return find.Current;
            // 연타는 처음 정한 자리를 그대로 다시 누른다. 첫 클릭으로 버튼이 꺼지거나 가려져도 사람 손가락처럼 계속 누른다
            IEnumerator tap = m_Touch.Tap(points, count, intervalMs);
            while (tap.MoveNext()) yield return tap.Current;
            done(points);
        }

        IEnumerator Wait(Dictionary<string, object> args, Dictionary<string, object> result)
        {
            UiSelector selector = Selector(args);
            string state = args.TryGetValue("state", out object s) ? s as string : null;
            if (state == null) throw Bad("state is missing");
            int timeoutMs = Int(args, "timeoutMs") ?? throw Bad("timeoutMs is missing");
            return Waiting(selector, state, timeoutMs, result);
        }

        IEnumerator Waiting(UiSelector selector, string state, int timeoutMs, Dictionary<string, object> result)
        {
            float start = Time.realtimeSinceStartup;
            IEnumerator wait = m_Ui.Until(selector, state, timeoutMs);
            while (wait.MoveNext()) yield return wait.Current;
            result["elapsedMs"] = (int)((Time.realtimeSinceStartup - start) * 1000f);
        }

        IEnumerator Layout(Dictionary<string, object> args, Dictionary<string, object> result)
        {
            List<string> checks = null;
            if (args.TryGetValue("checks", out object checksValue))
            {
                if (!(checksValue is List<object> list)) throw Bad("checks must be an array");
                checks = list.ConvertAll(c => c is string check && Array.IndexOf(UiSystem.LayoutChecks, check) >= 0
                    ? check
                    : throw Bad("checks can have: " + string.Join(", ", UiSystem.LayoutChecks)));
            }
            return Judging(checks, result);
        }

        IEnumerator Judging(List<string> checks, Dictionary<string, object> result)
        {
            // 한 프레임을 기다린다. 방금 생긴 요소도 한 번 그려진 뒤라야 무엇이 무엇 위에 있는지(그리는 순서)를 알 수 있다
            yield return null;
            result["issues"] = m_Ui.Layout(checks).ConvertAll(issue => (object)issue.ToData());
        }

        IEnumerator Ghosting(Dictionary<string, object> args, Dictionary<string, object> result)
        {
            List<GhostImage> images = m_Ui.TakeGhosts();
            int frames = 0;
            foreach (GhostImage image in images) frames += image.frames;
            result["images"] = images.ConvertAll(image => (object)image.ToData());
            result["frames"] = frames;
            return null;
        }

        static object PointData(Vector2 point) => new Dictionary<string, object> { ["x"] = point.x, ["y"] = point.y };
    }

    /// <summary>게임의 상태를 읽고 바꾸는 명령: 값, 메모리, 프레임, 화면 찍기, 목, 시드, 되돌리기. Unity에 묶인 것이라 정적으로 부른다.</summary>
    static class GameCommands
    {
        public static void AddTo(IDictionary<string, AgentCommand> table)
        {
            table["get"] = Get;
            table["memory"] = (args, result) => MemoryReader.Read(result);
            table["frames"] = Frames;
            table["screenshot"] = (args, result) => Screenshot(result);
            table["mock"] = Mock;
            table["seed"] = Seed;
            table["reset"] = Reset;
        }

        static IEnumerator Get(Dictionary<string, object> args, Dictionary<string, object> result)
        {
            List<string> keys = null;
            if (args.TryGetValue("keys", out object keysValue))
            {
                if (!(keysValue is List<object> list)) throw Bad("keys must be an array");
                keys = list.ConvertAll(k => k as string ?? throw Bad("keys must be strings"));
            }
            result["values"] = GameValueReader.Get(keys);
            return null;
        }

        static IEnumerator Frames(Dictionary<string, object> args, Dictionary<string, object> result)
        {
            int hitchMs = Int(args, "hitchMs") ?? FrameMeter.DefaultHitchMs;
            if (hitchMs < 1 || hitchMs > 10000) throw Bad("hitchMs must be 1 to 10000");
            foreach (KeyValuePair<string, object> pair in FrameMeter.Take(hitchMs))
                result[pair.Key] = pair.Value;
            return null;
        }

        static IEnumerator Screenshot(Dictionary<string, object> result)
        {
            byte[] png = null;
            IEnumerator capture = BugReporter.CaptureScreen(shot => png = shot);
            while (capture.MoveNext()) yield return capture.Current;
            result["png"] = png == null ? null : Convert.ToBase64String(png);
            result["screen"] = new Dictionary<string, object> { ["width"] = Screen.width, ["height"] = Screen.height };
        }

        static IEnumerator Mock(Dictionary<string, object> args, Dictionary<string, object> result)
        {
            Dictionary<string, object> set = null;
            if (args.TryGetValue("set", out object setValue))
                set = setValue as Dictionary<string, object> ?? throw Bad("set must be an object of mock name and scenario");
            bool reset = args.TryGetValue("reset", out object resetValue) && (resetValue as bool? ?? throw Bad("reset must be true or false"));
            result["mocks"] = MockControl.Apply(set, reset);
            return null;
        }

        static IEnumerator Seed(Dictionary<string, object> args, Dictionary<string, object> result)
        {
            // 도구가 직접 맞추는 것은 Unity 기본 랜덤뿐이다. System.Random이나 서버 난수는 프로젝트 몫이다
            UnityEngine.Random.InitState(Int(args, "seed") ?? throw Bad("seed is missing"));
            return null;
        }

        static IEnumerator Reset(Dictionary<string, object> args, Dictionary<string, object> result)
        {
            List<string> names = null;
            if (args.TryGetValue("names", out object namesValue))
                names = (namesValue as List<object> ?? throw Bad("names must be an array")).ConvertAll(n => n as string ?? throw Bad("names must be strings"));
            result["reset"] = GameResetRunner.Run(names);
            return NextFrame();
        }

        // 되돌리기가 없앤 것(Destroy)은 프레임 끝에 사라진다. 그다음 명령이 새 화면을 보게 한 프레임 넘긴다
        static IEnumerator NextFrame()
        {
            yield return null;
        }
    }

    /// <summary>게임 안에 모인 버그 리포트를 다루는 명령.</summary>
    static class ReportCommands
    {
        public static void AddTo(IDictionary<string, AgentCommand> table)
        {
            table["report"] = (args, result) => BugReporter.Create(Str(args, "title"), Str(args, "description"), id => result["id"] = id);
            table["reports"] = (args, result) =>
            {
                result["reports"] = BugReporter.List();
                return null;
            };
            table["reportGet"] = (args, result) =>
            {
                foreach (KeyValuePair<string, object> pair in BugReporter.Get(Str(args, "id") ?? throw Bad("id is missing")))
                    result[pair.Key] = pair.Value;
                return null;
            };
            table["reportDelete"] = (args, result) =>
            {
                BugReporter.Delete(Str(args, "id") ?? throw Bad("id is missing"));
                return null;
            };
        }
    }

    /// <summary>명령의 인자 읽기. 없으면 null, 있는데 종류가 다르면 bad_request.</summary>
    static class CommandArgs
    {
        public static UiSelector Selector(Dictionary<string, object> args)
        {
            if (!(args.TryGetValue("selector", out object value) && value is Dictionary<string, object> map))
                throw Bad("selector is missing");
            return ToSelector(map);
        }

        public static UiSelector ToSelector(Dictionary<string, object> map)
        {
            var selector = new UiSelector
            {
                id = Str(map, "id"),
                name = Str(map, "name"),
                type = Str(map, "type"),
                text = Str(map, "text"),
                index = Int(map, "index"),
            };
            if (map.TryGetValue("within", out object within))
                selector.within = ToSelector(within as Dictionary<string, object> ?? throw Bad("within must be an object"));
            return selector;
        }

        public static string Str(Dictionary<string, object> map, string key)
        {
            if (!map.TryGetValue(key, out object value)) return null;
            return value as string ?? throw Bad(key + " must be a string");
        }

        public static int? Int(Dictionary<string, object> map, string key)
        {
            if (!map.TryGetValue(key, out object value)) return null;
            if (value is double d && d == Math.Floor(d) && Math.Abs(d) <= int.MaxValue) return (int)d;
            throw Bad(key + " must be an integer");
        }

        public static QaplayException Bad(string message) => new QaplayException("bad_request", message);
    }
}
