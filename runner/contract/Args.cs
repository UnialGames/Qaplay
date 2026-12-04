using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;

namespace Qaplay.Runner
{
    /// <summary>실행 인자: 명령, 위치 인자, --이름 값, 그리고 -- 뒤의 나머지.</summary>
    public sealed class Args
    {
        static readonly string[] Known =
        {
            "host", "port", "device", "adb", "retries", "junit", "listen", "app", "app-args", "package", "artifacts", "freeze-seconds", "seconds",
            "bugs", "title", "description", "status", "severity", "priority", "to", "exceptions", "reason", "screenshot", "sheet", "reports",
            "tab", "lang", "rules", "tc-column", "content-column", "expected-column", "type", "file",
            "settings", "launch-seconds", "connect-from", "connect-port", "platform", "iproxy", "steps", "seed", "depth", "strategy", "out", "replays", "issue-kind", "issue-path", "issue-other-path",
        };

        public readonly string Command;
        /// <summary>--json: 결과를 JSON으로 표준 출력에 낸다. 값이 없는 옵션이다.</summary>
        public readonly bool Json;
        /// <summary>--replace: 이미 있는 것을 바꾼다(tc init: 이어진 시트를 다른 시트로). 값이 없는 옵션이다.</summary>
        public readonly bool Replace;
        /// <summary>--stop-on-input: 표준 입력의 "stop" 한 줄로 멈춘다(에디터의 멈추기). 값이 없는 옵션이다.</summary>
        public readonly bool StopOnInput;
        public readonly List<string> Paths = new List<string>();
        public readonly List<string> Rest = new List<string>();
        readonly Dictionary<string, string> m_Options = new Dictionary<string, string>();
        // 명령줄에 주지 않았을 때 쓰는 값(프로젝트 설정 파일에서 온다). 함수는 처음 쓸 때 한 번만 부른다
        readonly Dictionary<string, Func<string>> m_Fallbacks = new Dictionary<string, Func<string>>();
        readonly Dictionary<string, string> m_Resolved = new Dictionary<string, string>();

        /// <summary>명령줄에 그 옵션을 줬는지.</summary>
        public bool Given(string name) => m_Options.ContainsKey(name);

        /// <summary>명령줄에 주지 않았을 때 쓸 값을 정한다(프로젝트 설정).</summary>
        public void Fallback(string name, string value) => m_Fallbacks[name] = () => value;

        /// <summary>명령줄에 주지 않았을 때, 처음 쓰일 때 구해서 쓸 값(연결된 기기 찾기처럼 느린 것).</summary>
        public void Fallback(string name, Func<string> value) => m_Fallbacks[name] = value;

        string Lookup(string name)
        {
            if (m_Options.TryGetValue(name, out string value)) return value;
            if (m_Resolved.TryGetValue(name, out value)) return value;
            if (!m_Fallbacks.TryGetValue(name, out Func<string> find)) return null;
            return m_Resolved[name] = find();
        }

        public Args(string[] argv)
        {
            Command = argv.Length > 0 ? argv[0] : "";
            for (int i = 1; i < argv.Length; i++)
            {
                if (argv[i] == "--")
                {
                    for (i++; i < argv.Length; i++) Rest.Add(argv[i]);
                }
                else if (argv[i] == "--json") Json = true;
                else if (argv[i] == "--replace") Replace = true;
                else if (argv[i] == "--stop-on-input") StopOnInput = true;
                else if (argv[i].StartsWith("--", StringComparison.Ordinal))
                {
                    string name = argv[i].Substring(2);
                    if (i + 1 >= argv.Length) throw new UsageException(argv[i] + " needs a value");
                    m_Options[name] = argv[++i];
                }
                else Paths.Add(argv[i]);
            }
        }

        /// <summary>모르는 옵션을 거절한다. more는 설치된 모듈이 받는 옵션들이다(모듈을 읽은 뒤에야 알아서 따로 부른다).</summary>
        public void Check(IEnumerable<string> more)
        {
            var known = new HashSet<string>(Known);
            known.UnionWith(more);
            foreach (string name in m_Options.Keys)
                if (!known.Contains(name)) throw new UsageException("unknown option --" + name);
        }

        public string Get(string name, string fallback) => Lookup(name) ?? fallback;

        public int Int(string name, int fallback)
        {
            string value = Lookup(name);
            if (value == null) return fallback;
            if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number)) return number;
            throw new UsageException("--" + name + " must be a whole number, 0 or greater");
        }
    }
}
