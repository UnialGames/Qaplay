using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;

namespace Qaplay.Editor
{
    /// <summary>설정 파일(qaplay.json) 읽고 쓰기. 화면이 없어 테스트에서 아무 경로로 부른다.</summary>
    public static class SettingsFileIO
    {
        /// <summary>설정 파일의 내용. 없으면 빈 것. 읽을 수 없으면 null이고 error에 까닭이 담긴다.</summary>
        public static Dictionary<string, object> Read(string file, out string error)
        {
            error = null;
            if (!File.Exists(file)) return new Dictionary<string, object>();
            try
            {
                if (Json.Parse(File.ReadAllText(file)) is Dictionary<string, object> json) return json;
                error = "it is not a JSON object";
            }
            catch (Exception e) when (e is FormatException || e is IOException)
            {
                error = e.Message;
            }
            return null;
        }

        /// <summary>
        /// 설정 파일의 일부를 바꾼다. 바꾸기 직전에 파일을 다시 읽으므로, 러너가 그 사이에 적은 것(시트 등)을 덮어쓰지 않는다.
        /// 파일을 읽을 수 없으면 아무것도 쓰지 않고 false.
        /// </summary>
        public static bool Change(string file, Action<Dictionary<string, object>> change)
        {
            Dictionary<string, object> json = Read(file, out _);
            if (json == null) return false;
            change(json);
            File.WriteAllText(file, Json.Write(json, true), new System.Text.UTF8Encoding(false));
            return true;
        }

        /// <summary>그 이름의 부분(객체). 없으면 만들어 넣는다.</summary>
        public static Dictionary<string, object> Section(Dictionary<string, object> json, string name)
        {
            if (json.TryGetValue(name, out object value) && value is Dictionary<string, object> section) return section;
            var made = new Dictionary<string, object>();
            json[name] = made;
            return made;
        }

        /// <summary>그 이름의 부분. 없으면 null(만들지 않는다).</summary>
        public static Dictionary<string, object> Part(Dictionary<string, object> json, string name) =>
            json != null && json.TryGetValue(name, out object value) ? value as Dictionary<string, object> : null;

        public static string Text(Dictionary<string, object> part, string key) =>
            part != null && part.TryGetValue(key, out object value) && value is string text ? text : "";

        public static int Number(Dictionary<string, object> part, string key, int fallback) =>
            part != null && part.TryGetValue(key, out object value) && value is double number ? (int)number : fallback;

        /// <summary>규칙 폴더들(설정의 rules).</summary>
        public static List<string> Rules(Dictionary<string, object> settings)
        {
            var rules = new List<string>();
            if (settings != null && settings.TryGetValue("rules", out object value) && value is List<object> list)
                foreach (object folder in list) rules.Add(folder as string ?? "");
            return rules;
        }
    }

    /// <summary>QA 빌드 켜기: 플랫폼의 스크립트 심벌 QAPLAY. 이것이 있으면 빌드에 에이전트가 들어간다.</summary>
    public static class QaBuildSymbol
    {
        public const string Symbol = "QAPLAY";

        /// <summary>그 플랫폼의 빌드에 에이전트가 들어가는지.</summary>
        public static bool On(NamedBuildTarget target) => Has(PlayerSettings.GetScriptingDefineSymbols(target));

        public static void Set(NamedBuildTarget target, bool on) =>
            PlayerSettings.SetScriptingDefineSymbols(target, With(PlayerSettings.GetScriptingDefineSymbols(target), on));

        public static bool Has(string defines) => Array.IndexOf(defines.Split(';'), Symbol) >= 0;

        /// <summary>심벌 목록에서 QAPLAY만 켜거나 끈다. 다른 심벌과 순서는 그대로 둔다.</summary>
        public static string With(string defines, bool on)
        {
            var symbols = new List<string>(defines.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            symbols.Remove(Symbol);
            if (on) symbols.Add(Symbol);
            return string.Join(";", symbols);
        }
    }

    /// <summary>러너의 JSON 응답을 화면이 쓸 형으로 읽는다. 명령 하나에 함수 하나. 읽지 못하면 null이고 그때의 까닭은 Result.error에 있다.</summary>
    public static class RunnerAnswers
    {
        public struct Device
        {
            public string serial, state;
            public bool Ready => state == "device";
        }

        /// <summary>배치 검사의 문제 하나, 또는 등록된 예외 하나.</summary>
        public sealed class LayoutIssue
        {
            public string kind, path, otherPath, reason, description;

            public string Key => kind + "\n" + path + "\n" + otherPath;
        }

        static List<Dictionary<string, object>> Entries(QaplayRunner.Result result, string key) =>
            result.json != null && result.json.TryGetValue(key, out object value) && value is List<object> list
                ? list.ConvertAll(entry => entry as Dictionary<string, object> ?? new Dictionary<string, object>())
                : null;

        static string Get(Dictionary<string, object> entry, string key) => entry.TryGetValue(key, out object value) ? value as string : null;

        /// <summary>qaplay settings --json: 설정의 문제들. 러너가 답하지 못했으면 그 까닭 하나.</summary>
        public static List<string> Problems(QaplayRunner.Result result)
        {
            if (result.json != null && result.json.TryGetValue("problems", out object value) && value is List<object> list)
                return list.ConvertAll(problem => Convert.ToString(problem));
            return new List<string> { result.error };
        }

        /// <summary>qaplay devices --json.</summary>
        public static List<Device> Devices(QaplayRunner.Result result) =>
            Entries(result, "devices")?.ConvertAll(entry => new Device { serial = Get(entry, "serial"), state = Get(entry, "state") });

        /// <summary>qaplay tc list --json: TC 번호와 그 규칙.</summary>
        public static List<(string tc, string rule)> Cases(QaplayRunner.Result result) =>
            Entries(result, "cases")?.ConvertAll(entry => (Get(entry, "tc"), Get(entry, "rule")));

        static LayoutIssue Issue(Dictionary<string, object> entry) => new LayoutIssue
        {
            kind = Get(entry, "kind"), path = Get(entry, "path"), otherPath = Get(entry, "otherPath"), reason = Get(entry, "reason"), description = Get(entry, "description"),
        };

        /// <summary>qaplay exceptions list --json: 목록 파일과 등록된 예외.</summary>
        public static List<LayoutIssue> Exceptions(QaplayRunner.Result result, out string file)
        {
            file = result.json != null ? Get(result.json, "file") : null;
            return Entries(result, "exceptions")?.ConvertAll(Issue);
        }

        /// <summary>qaplay layout --json: 지금 화면의 문제와, 이미 예외라서 뺀 수.</summary>
        public static List<LayoutIssue> Layout(QaplayRunner.Result result, out int ignored)
        {
            ignored = result.json != null && result.json.TryGetValue("ignored", out object value) && value is double number ? (int)number : 0;
            return Entries(result, "issues")?.ConvertAll(Issue);
        }
    }
}
