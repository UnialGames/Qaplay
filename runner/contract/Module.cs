using System;
using System.Collections.Generic;
using System.IO;

namespace Qaplay.Runner
{
    /// <summary>
    /// 모듈이 더하는 명령 하나: qaplay {Group} {Name} ... (예: Google 모듈의 qaplay tc key).
    /// 코어는 그 묶음(tc)의 하위 명령 가운데 자기가 모르는 것을 모듈에게 넘긴다.
    /// </summary>
    public interface IModuleCommand
    {
        string Group { get; }
        string Name { get; }
        /// <summary>그 묶음의 사용법에 덧붙일 줄.</summary>
        string Usage { get; }
        /// <summary>이 명령이 받는 옵션 가운데 코어가 모르는 것의 이름(--site면 site). 코어는 설치된 모듈이 내놓은 것만 받아들인다.</summary>
        string[] Options => Array.Empty<string>();
        /// <summary>settings는 코어가 읽은 프로젝트 설정이다(--settings, 없으면 qaplay.json).</summary>
        int Run(Args args, SettingsFile settings);
    }

    /// <summary>
    /// 이 PC의 사용자 폴더(.qaplay): 로그인, 키, 토큰처럼 저장소에 넣지 않는 것을 둔다. 환경 변수 QAPLAY_HOME으로 바꾼다.
    /// 코어와 모듈이 모두 여기서 찾는다.
    /// </summary>
    public static class QaplayHome
    {
        public static string Folder
        {
            get
            {
                string home = Environment.GetEnvironmentVariable("QAPLAY_HOME");
                return string.IsNullOrEmpty(home) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".qaplay") : home;
            }
        }

        public static string File(string name) => Path.Combine(Folder, name);
    }

    /// <summary>모듈의 자체 검사. qaplay selftest가 설치된 모듈마다 부른다. 실패하면 InvalidOperationException.</summary>
    public interface IModuleSelfTest
    {
        void Run();
    }

    public sealed class UsageException : Exception
    {
        public UsageException(string message) : base(message) { }
    }
}
