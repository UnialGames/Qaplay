using System;
using Qaplay.Runner;

namespace Hello
{
    /// <summary>
    /// qaplay bugs hello [--name NAME]: 모듈이 더하는 명령 하나. 받은 옵션과 프로젝트 설정 파일을 보여 준다.
    /// 러너는 modules 폴더의 모듈에서 약속(IModuleCommand 등)을 구현한 형을 찾아 매개변수 없는 생성자로 만든다.
    /// </summary>
    public sealed class HelloCommand : IModuleCommand
    {
        public string Group => "bugs";
        public string Name => "hello";
        public string Usage => "  qaplay bugs hello [--name NAME]      an example module: says hello";
        /// <summary>코어가 모르는 옵션은 모듈이 내놓아야 받아들여진다.</summary>
        public string[] Options => new[] { "name" };

        public int Run(Args args, SettingsFile settings)
        {
            Console.WriteLine("hello, " + args.Get("name", "qaplay") + " (settings: " + settings.File + ")");
            if (args.Json) JsonOut.Print(new System.Collections.Generic.Dictionary<string, object> { ["hello"] = args.Get("name", "qaplay") });
            return 0;
        }
    }
}
