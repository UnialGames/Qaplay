using System;
using System.Collections.Generic;

namespace Qaplay.Runner
{

    /// <summary>
    /// qaplay connect: 연동 화면들. 시트는 종류마다 하나(SheetConnect, 코어가 그린다), 나머지는 모듈이 더한 것. qaplay connect TYPE --json은 표준 입력의 한 줄({"action": ..., "answers": {...}})을 받아
    /// 그다음 화면을 JSON으로 낸다. 비밀은 명령줄이 아닌 표준 입력으로만 온다.
    /// </summary>
    static class ConnectCommand
    {
        /// <summary>쓸 수 있는 연동 화면 모두: 화면에서 이을 수 있는 시트의 종류마다 하나와, 모듈이 더한 것.</summary>
        public static List<IConnectFlow> All(Modules modules)
        {
            List<IConnectFlow> flows = SheetConnect.For(SheetProviders.Installed(modules));
            flows.AddRange(modules.Create<IConnectFlow>());
            return flows;
        }

        /// <summary>그 화면을 더한 형(시트 화면이면 그 종류). 어느 모듈의 것인지 가르는 데 쓴다.</summary>
        public static Type Origin(IConnectFlow flow) => (flow as SheetConnect)?.Provider.GetType() ?? flow.GetType();

        public static int Run(Args args, ProjectSettings settings, Modules modules)
        {
            List<IConnectFlow> flows = All(modules);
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
            // 답은 UTF-8 한 줄이다(한글 탭 이름 등). 이 PC의 콘솔 코드 페이지로 읽으면 깨진다
            string line = Console.IsInputRedirected ? new System.IO.StreamReader(Console.OpenStandardInput(), new System.Text.UTF8Encoding(false)).ReadLine() : null;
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
                ["group"] = flow.Group, ["type"] = flow.Type, ["name"] = flow.Name, ["module"] = modules.Of(Origin(flow))?.name,
            });
    }
}
