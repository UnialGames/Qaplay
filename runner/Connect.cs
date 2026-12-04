using System;
using System.Collections.Generic;

namespace Qaplay.Runner
{

    /// <summary>
    /// qaplay connect: 설치된 모듈의 연동 화면들. qaplay connect TYPE --json은 표준 입력의 한 줄({"action": ..., "answers": {...}})을 받아
    /// 그다음 화면을 JSON으로 낸다. 비밀은 명령줄이 아닌 표준 입력으로만 온다.
    /// </summary>
    static class ConnectCommand
    {
        public static int Run(Args args, ProjectSettings settings, Modules modules)
        {
            List<IConnectFlow> flows = modules.Create<IConnectFlow>();
            string type = args.Paths.Count > 0 ? args.Paths[0] : null;
            if (type == null)
            {
                foreach (IConnectFlow flow in flows) Console.WriteLine(flow.Group + " " + flow.Type + ": " + flow.Name);
                if (flows.Count == 0) Console.WriteLine("no connection screens: they come with the modules (see qaplay modules)");
                Program.PrintJson(new Dictionary<string, object> { ["flows"] = Flows(flows, modules) });
                return 0;
            }
            IConnectFlow found = flows.Find(flow => flow.Type == type)
                                 ?? throw new UsageException("no connection screen for " + type + " (installed: " + (flows.Count == 0 ? "none" : string.Join(", ", flows.ConvertAll(flow => flow.Type))) + ")");
            var request = new ConnectRequest { settings = settings, korean = args.Get("lang", "en") == "ko" };
            string line = Console.IsInputRedirected ? Console.In.ReadLine() : null;
            if (!string.IsNullOrWhiteSpace(line))
            {
                var given = Json.Parse(line) as Dictionary<string, object> ?? throw new UsageException("the input must be a JSON object");
                request.action = given.GetValueOrDefault("action") as string ?? "";
                if (given.GetValueOrDefault("answers") is Dictionary<string, object> answers)
                    foreach (KeyValuePair<string, object> pair in answers) request.answers[pair.Key] = pair.Value as string;
            }
            ConnectPage page;
            try
            {
                page = found.Next(request);
            }
            catch (UsageException e)
            {
                // 모듈이 받지 못한 답(잘못된 주소 등): 화면은 그대로 두고 까닭만 알린다
                page = new ConnectPage { problem = e.Message };
            }
            Program.PrintJson(page.Data());
            return 0;
        }

        /// <summary>연동 화면들: 무엇의 연동인지, 종류, 이름, 그것을 더한 모듈(에디터가 "밖에서 온 모듈"을 알리는 데 쓴다).</summary>
        public static List<object> Flows(List<IConnectFlow> flows, Modules modules) =>
            flows.ConvertAll(flow => (object)new Dictionary<string, object>
            {
                ["group"] = flow.Group, ["type"] = flow.Type, ["name"] = flow.Name, ["module"] = modules.Of(flow.GetType())?.name,
            });
    }
}
