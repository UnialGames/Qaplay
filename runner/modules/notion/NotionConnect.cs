using System.Collections.Generic;
using System.Net.Http;
using System.Text;

namespace Qaplay.Runner
{
    /// <summary>
    /// Notion을 잇는 화면(qaplay connect notion). 단계: 1 로그인(API 토큰), 2 데이터베이스와 상태 속성, 연결.
    /// 토큰은 표준 입력으로만 받아 로그인이 되면 이 PC의 사용자 폴더에 둔다(NotionLogin). 설정 파일에는 데이터베이스와 상태 속성만 적는다.
    /// </summary>
    sealed class NotionConnect : IConnectFlow
    {
        readonly HttpMessageHandler m_Handler;

        public NotionConnect() : this(null)
        {
        }

        public NotionConnect(HttpMessageHandler handler)
        {
            m_Handler = handler;
        }

        public string Group => "issues";
        public string Type => "notion";
        public string Name => "Notion";

        public ConnectPage Next(ConnectRequest request)
        {
            var page = new ConnectPage();
            Dictionary<string, object> issues = request.settings?.Issues;
            if (issues != null && "notion".Equals(issues.GetValueOrDefault("type"))) Describe(page, request, issues);
            page.intro = request.T("qaplay makes a page in a Notion database for each bug, with a Notion API token. The token stays on this PC (your user folder), never in the project.",
                "qaplay는 Notion API 토큰으로 버그마다 Notion 데이터베이스에 페이지를 하나 만듭니다. 토큰은 이 PC(사용자 폴더)에만 두고 프로젝트에는 넣지 않습니다.");
            var tracker = new NotionTracker(m_Handler);

            // 1. 로그인
            ConnectStep login = page.Step(request.T("1. Log in", "1. 로그인"));
            if (request.action == "login")
            {
                string token = request.Answer("token");
                if (token == null) page.problem = request.T("Paste the token.", "토큰을 붙여 넣으세요.");
                else
                    try
                    {
                        page.done = request.T("Logged in as ", "로그인했습니다: ") + LogIn(tracker, token);
                    }
                    catch (NotionException e)
                    {
                        page.problem = request.T("Could not log in: ", "로그인하지 못했습니다: ") + e.Message;
                    }
            }
            NotionLogin who = NotionLogin.Saved();
            if (who == null || request.action == "relogin" || request.action == "login" && page.problem != null)
            {
                login.text = request.T("Make a personal access token: press \"New token\", name it qaplay, tick \"Notion API\", pick when it expires, press \"Create token\", then copy it.",
                    "개인 액세스 토큰을 만듭니다: \"New token\"을 누르고, 이름을 qaplay로, 기능은 \"Notion API\", 만료일을 고른 뒤 \"Create token\"을 눌러 복사합니다.");
                login.linkLabel = request.T("Open: personal access tokens", "열기: 개인 액세스 토큰");
                login.link = NotionLogin.TokenPage;
                login.Field("token", request.T("Token (paste)", "토큰(붙여 넣기)"), null).secret = true;
                login.button = "login";
                login.buttonLabel = request.T("Log in", "로그인");
                login.hint = request.T("The token sees the databases you see. A team connection's API token works too: then add the connection to the database "
                                       + "(the database's ••• menu > Connections > + Add connection). When the token expires, make a new one and log in again here.",
                    "토큰은 내가 보는 데이터베이스를 봅니다. 팀이 만든 연결의 API 토큰을 넣어도 됩니다. 그때는 데이터베이스에 그 연결을 더합니다"
                    + "(데이터베이스의 ••• 메뉴 > Connections > + Add connection). 토큰이 만료되면 새로 만들어 여기서 다시 로그인합니다.");
                return page;
            }
            login.text = request.T("This PC logs in as ", "이 PC는 이 토큰으로 로그인합니다: ") + who.Name;
            login.button = "relogin";
            login.buttonLabel = request.T("Another token...", "다른 토큰으로...");

            // 2. 데이터베이스와 상태 속성
            ConnectStep step = page.Step(request.T("2. Database", "2. 데이터베이스"));
            step.button = "databases";
            step.buttonLabel = request.T("Read the databases", "데이터베이스 불러오기");
            if (request.action != "databases" && request.Answer("dataSource") == null) return page;
            NotionApi api = tracker.Api(who.Token);
            List<(string id, string title, string url)> sources;
            List<string> statuses;
            (string id, string title, string url) source;
            try
            {
                sources = ReadDatabases(api);
                step.button = step.buttonLabel = null;
                if (sources.Count == 0)
                {
                    // 놓치지 않게 글이 아니라 문제(빨간 상자)로
                    page.problem = request.T("This token sees no database. Make one in Notion for the bugs (with a Status property); with a team connection's token, add the connection to it.",
                        "이 토큰이 보는 데이터베이스가 없습니다. 버그를 모을 데이터베이스를 Notion에 만드세요(상태 속성을 넣어서). 팀 연결의 토큰이면 그 데이터베이스에 연결을 더합니다.");
                    step.button = "databases";
                    step.buttonLabel = request.T("Read again", "다시 불러오기");
                    return page;
                }
                source = sources.Find(one => one.id == request.Answer("dataSource"));
                if (source.id == null) source = sources[0];
                statuses = Statuses(api, source.id);
            }
            catch (NotionException e)
            {
                page.problem = request.T("Could not read the databases: ", "데이터베이스를 불러오지 못했습니다: ") + e.Message;
                return page;
            }
            ConnectField sourceField = step.Field("dataSource", request.T("Database", "데이터베이스"), source.id);
            sourceField.ask = true;
            sourceField.choices = sources.ConvertAll(one => (one.id, one.title));
            if (statuses.Count == 0)
            {
                // 새로 만든 데이터베이스는 제목 속성뿐이라 처음 잇는 사람이 대개 여기서 걸린다: 놓치지 않게 문제(빨간 상자)로
                page.problem = request.T("This database has no Status property, so it cannot be connected yet. In Notion, open the database, add a property of type Status (+ next to the columns), then press Read again.",
                    "이 데이터베이스에는 상태 속성이 없어 아직 이을 수 없습니다. Notion에서 그 데이터베이스의 열 옆 +를 눌러 상태(Status) 형식의 속성을 더한 뒤 \"다시 불러오기\"를 누르세요.");
                step.button = "databases";
                step.buttonLabel = request.T("Read again", "다시 불러오기");
                return page;
            }
            string status = request.Answer("status");
            if (!statuses.Contains(status)) status = statuses.Contains("Status") ? "Status" : statuses[0];
            step.Field("status", request.T("Status property", "상태 속성"), status).choices = statuses.ConvertAll(one => (one, one));
            step.hint = request.T("Each bug becomes a page with the screen, the log and the steps. A status in the Complete group marks the bug resolved here; "
                                  + "if it happens again, qaplay sets the first To-do status.",
                "버그마다 화면, 로그, 재현 스텝이 든 페이지가 하나 생깁니다. 상태가 Complete 묶음이면 이 PC에서도 고친 것으로 보고, 다시 나면 To-do 묶음의 첫 상태로 되돌립니다.");
            step.button = "connect";
            step.buttonLabel = request.T("Connect", "연결");

            if (request.action == "connect")
            {
                var connected = new Dictionary<string, object> { ["type"] = "notion", ["dataSource"] = source.id, ["status"] = status, ["title"] = source.title, ["url"] = source.url };
                request.settings.Set("issues", connected);
                request.settings.Save();
                Describe(page, request, connected);
                page.finished = true;
                page.done = request.T("Just connected. Bugs already on this PC are sent with Send now.", "방금 연결했습니다. 이 PC에 이미 있는 버그는 \"지금 보내기\"로 보냅니다.");
            }
            return page;
        }

        /// <summary>토큰이 되는지 먼저 보고, 되면 이 PC에 넣어 둔다(안 되는 토큰은 넣어 두지 않는다). 보이는 이름을 돌려준다. 안 되면 NotionException.</summary>
        internal static string LogIn(NotionTracker tracker, string token)
        {
            Dictionary<string, object> me = tracker.Api(token).Get("users/me");
            var bot = me.GetValueOrDefault("bot") as Dictionary<string, object>;
            // 개인 액세스 토큰은 만든 사람으로, 연결의 토큰은 연결의 이름으로
            string name = ((bot?.GetValueOrDefault("owner") as Dictionary<string, object>)?.GetValueOrDefault("user") as Dictionary<string, object>)?.GetValueOrDefault("name") as string
                          ?? me.GetValueOrDefault("name") as string ?? "Notion";
            if (bot?.GetValueOrDefault("workspace_name") is string workspace && workspace.Length > 0) name += " (" + workspace + ")";
            NotionLogin.Save(token, name);
            return name;
        }

        /// <summary>이 토큰이 보는 데이터베이스(데이터 소스)들.</summary>
        // ponytail: 500개까지만 읽는다(검색 다섯 쪽). 더 많은 워크스페이스는 검색어를 받는 칸이 필요하다
        internal static List<(string id, string title, string url)> ReadDatabases(NotionApi api)
        {
            var sources = new List<(string id, string title, string url)>();
            string cursor = null;
            for (int pages = 0; pages < 5; pages++)
            {
                var body = new Dictionary<string, object> { ["filter"] = new Dictionary<string, object> { ["property"] = "object", ["value"] = "data_source" }, ["page_size"] = 100 };
                if (cursor != null) body["start_cursor"] = cursor;
                Dictionary<string, object> found = api.Post("search", body);
                foreach (object entry in found.GetValueOrDefault("results") as List<object> ?? new List<object>())
                {
                    var source = (Dictionary<string, object>)entry;
                    sources.Add(((string)source["id"], Plain(source.GetValueOrDefault("title") as List<object>), source.GetValueOrDefault("url") as string));
                }
                cursor = found.GetValueOrDefault("next_cursor") as string;
                if (!true.Equals(found.GetValueOrDefault("has_more")) || cursor == null) break;
            }
            return sources;
        }

        static string Plain(List<object> text)
        {
            var all = new StringBuilder();
            foreach (object piece in text ?? new List<object>()) all.Append(((Dictionary<string, object>)piece).GetValueOrDefault("plain_text") as string);
            return all.Length == 0 ? "(untitled)" : all.ToString();
        }

        /// <summary>그 데이터 소스의 상태 형식 속성들의 이름.</summary>
        internal static List<string> Statuses(NotionApi api, string source)
        {
            var names = new List<string>();
            foreach (KeyValuePair<string, object> property in (Dictionary<string, object>)api.Get("data_sources/" + source)["properties"])
                if ("status".Equals(((Dictionary<string, object>)property.Value).GetValueOrDefault("type"))) names.Add(property.Key);
            return names;
        }

        static void Describe(ConnectPage page, ConnectRequest request, Dictionary<string, object> issues)
        {
            page.url = issues.GetValueOrDefault("url") as string;
            page.connected = request.T("Bugs go to Notion: ", "버그가 Notion으로 올라갑니다: ") + (issues.GetValueOrDefault("title") ?? issues.GetValueOrDefault("dataSource"))
                             + "  (" + request.T("status property ", "상태 속성 ") + issues.GetValueOrDefault("status") + ")";
        }
    }
}
