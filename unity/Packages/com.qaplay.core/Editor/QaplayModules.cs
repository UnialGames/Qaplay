using System.Collections.Generic;

namespace Qaplay.Editor
{
    /// <summary>
    /// 러너의 모듈(qaplay modules --json). 연동 화면을 열 때마다 기다리지 않게 에디터 세션 동안 기억해 둔다.
    /// 러너가 바뀌거나 "다시 확인"을 누르면 다시 묻는다.
    /// </summary>
    static class QaplayModules
    {
        static string s_Runner;
        static Dictionary<string, object> s_Json;

        /// <summary>러너의 답. 러너가 없거나 모듈을 모르는 러너면 null.</summary>
        public static Dictionary<string, object> Read(bool again = false)
        {
            string runner = QaplayRunner.Find();
            if (runner == null) return null;
            if (again || s_Json == null || s_Runner != runner)
            {
                s_Json = QaplayRunner.Run(QaplayUi.ProjectFolder, "modules", "--json").json;
                s_Runner = runner;
            }
            return s_Json;
        }

        /// <summary>러너가 쓸 수 있는 종류의 이름들(field: sheets, issues). 모르면 null.</summary>
        public static List<string> Names(string field) =>
            Read() is { } json && json.TryGetValue(field, out object value) && value is List<object> names ? names.ConvertAll(name => name as string) : null;

        /// <summary>그 이름의 모듈이 러너에 있는데 읽지 못했으면 그 까닭. 아니면 null.</summary>
        public static string Problem(string name)
        {
            if (!(Read() is { } json && json.TryGetValue("modules", out object value) && value is List<object> modules)) return null;
            foreach (object entry in modules)
                if (entry is Dictionary<string, object> module && name.Equals(module.GetValueOrDefault("name")))
                    return module.GetValueOrDefault("problem") as string;
            return null;
        }
    }
}
