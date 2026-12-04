using System;
using System.Collections.Generic;
using System.Text;

namespace Qaplay.Editor
{
    /// <summary>
    /// 시작하기의 "진단 복사": 문제를 물을 때 붙여 넣을 한 덩어리. 버전, 러너, 모듈, 설정의 모양만 적는다.
    /// 주소, 아이디, 토큰, 시트와 프로젝트의 이름은 적지 않는다(공개된 곳에 붙여 넣을 수 있다). 사용자 폴더는 ~로 줄인다.
    /// </summary>
    public static class Diagnostics
    {
        public sealed class Facts
        {
            public string package, unity, os, platform, runner, runnerVersion, home;
            public bool inputCompiled, inputTurnedOn;
            /// <summary>러너의 qaplay modules --json. 러너가 없거나 답하지 않았으면 null.</summary>
            public Dictionary<string, object> modules;
            /// <summary>설정 파일의 내용. 읽지 못했으면 null(settingsError).</summary>
            public Dictionary<string, object> settings;
            public string settingsError;
            public List<StartChecklist.Item> checklist;
        }

        public static string Text(Facts facts)
        {
            var text = new StringBuilder();
            void Line(string key, string value) => text.Append(key).Append(": ").Append(value).Append('\n');
            string Home(string path) => path == null || string.IsNullOrEmpty(facts.home) ? path : path.Replace(facts.home, "~", StringComparison.OrdinalIgnoreCase);

            text.Append("qaplay diagnostics\n");
            Line("package", facts.package);
            Line("unity", facts.unity);
            Line("os", facts.os + " (" + facts.platform + ")");
            Line("runner", facts.runner == null ? "not found" : Home(facts.runner) + " (version " + (facts.runnerVersion ?? "unknown") + ")");
            if (facts.runnerVersion != null && facts.runnerVersion != facts.package) Line("runner mismatch", "the runner is not the version of the package");
            Line("input", facts.inputCompiled ? "new Input System on" : facts.inputTurnedOn ? "turned on, restart pending" : "new Input System off");

            if (facts.modules?.GetValueOrDefault("modules") is List<object> modules)
                foreach (object entry in modules)
                    if (entry is Dictionary<string, object> module)
                        Line("module " + module.GetValueOrDefault("name"),
                            (module.GetValueOrDefault("problem") is string problem ? "problem: " + Home(problem)
                                : module.GetValueOrDefault("provides") is List<object> provides ? string.Join(", ", provides) : "")
                            + (false.Equals(module.GetValueOrDefault("bundled")) ? " (not bundled)" : ""));
            else Line("modules", facts.runner == null ? "no runner" : "the runner did not answer");

            if (facts.settings == null) Line("settings", "cannot be read: " + facts.settingsError);
            else
            {
                // 모양만: 어떤 종류를 골랐는지와 몇 개인지. 값(주소, 아이디, 경로, 이름)은 적지 않는다
                string Kind(string part, string key, string fallback)
                {
                    Dictionary<string, object> section = SettingsFileIO.Part(facts.settings, part);
                    return section == null ? "none" : SettingsFileIO.Text(section, key) is { Length: > 0 } value ? value : fallback;
                }
                Line("target", Kind("target", "kind", "editor"));
                Line("rules folders", SettingsFileIO.Rules(facts.settings).Count.ToString());
                Line("sheet", Kind("sheet", "type", "csv"));
                Line("issues", Kind("issues", "type", "?"));
                Line("reports", SettingsFileIO.Text(facts.settings, "reports").Trim() == "off" ? "off" : "on");
                var keys = new List<string>(facts.settings.Keys);
                keys.Sort(StringComparer.Ordinal);
                Line("settings keys", string.Join(", ", keys));
            }
            foreach (StartChecklist.Item item in facts.checklist ?? new List<StartChecklist.Item>())
                Line("checklist " + item.page, item.mark + " " + item.what);
            return text.ToString();
        }
    }
}
