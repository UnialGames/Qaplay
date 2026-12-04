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

        /// <summary>그 이름의 모듈이 러너와 함께 온 것이 아닌지(밖에서 온 모듈). 모르면 false.</summary>
        public static bool FromOutside(string name)
        {
            if (name == null || !(Read() is { } json && json.TryGetValue("modules", out object value) && value is List<object> modules)) return false;
            foreach (object entry in modules)
                if (entry is Dictionary<string, object> module && name.Equals(module.GetValueOrDefault("name")))
                    return false.Equals(module.GetValueOrDefault("bundled"));
            return false;
        }

        /// <summary>밖에서 온 모듈일 때 보이는 경고.</summary>
        public static void WarnIfOutside(string name)
        {
            if (FromOutside(name))
                UnityEditor.EditorGUILayout.HelpBox(QaplayUi.L("This comes from a module that did not come with the runner (modules/" + name + "). A module runs with the runner's rights and can read the logins and keys on this PC. Use it only if you know where it came from.",
                    "이것은 러너와 함께 오지 않은 모듈(modules/" + name + ")에서 옵니다. 모듈은 러너의 권한으로 돌아 이 PC의 로그인과 키를 읽을 수 있습니다. 어디서 왔는지 아는 것만 쓰세요."),
                    UnityEditor.MessageType.Warning);
        }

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
