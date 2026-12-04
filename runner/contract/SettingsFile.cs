using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Qaplay.Runner
{
    /// <summary>
    /// 프로젝트 설정 파일(qaplay.json)을 모듈이 보는 모습: 한 부분을 읽고 바꿔 저장한다. 경로는 이 파일이 있는 폴더 기준이다.
    /// 코어의 ProjectSettings가 이것을 넓힌다(모든 값을 확인하고 명령의 값으로 넣는다).
    /// </summary>
    public class SettingsFile
    {
        /// <summary>이 설정의 파일. 아직 없을 수 있다(그때 Save가 만든다).</summary>
        public readonly string File;
        public readonly string Folder;
        protected readonly Dictionary<string, object> m_Json;

        protected SettingsFile(string file, Dictionary<string, object> json)
        {
            File = Path.GetFullPath(file);
            Folder = Path.GetDirectoryName(File);
            m_Json = json;
        }

        public bool Exists => System.IO.File.Exists(File);

        /// <summary>맨 위의 한 부분(issues, sheet 등). 없으면 null.</summary>
        public Dictionary<string, object> Part(string key) => m_Json.TryGetValue(key, out object value) ? value as Dictionary<string, object> : null;

        /// <summary>버그를 올리는 이슈 관리 도구. 잇지 않았으면 null.</summary>
        public Dictionary<string, object> Issues => Part("issues");

        public string PathOf(string relative) => Path.GetFullPath(Path.Combine(Folder, relative));

        /// <summary>한 부분을 바꿔 둔다. Save를 불러야 파일에 들어간다. 다른 부분은 그대로다.</summary>
        public virtual void Set(string key, object value) => m_Json[key] = value;

        public void Save()
        {
            Directory.CreateDirectory(Folder);
            System.IO.File.WriteAllText(File, Qaplay.Json.Write(m_Json, true), new UTF8Encoding(false));
        }
    }

    /// <summary>--json의 결과를 내는 곳. 코어가 시작할 때 진짜 표준 출력을 넣어 둔다(사람이 읽는 줄은 표준 오류로 간다).</summary>
    public static class JsonOut
    {
        public static System.IO.TextWriter Stdout = System.Console.Out;

        public static void Print(object data) => Stdout.WriteLine(Qaplay.Json.Write(data));
    }
}
