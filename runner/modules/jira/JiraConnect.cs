using System.Collections.Generic;
using System.Net.Http;

namespace Qaplay.Runner
{
    /// <summary>
    /// Jira를 잇는 화면(qaplay connect jira). 단계: 1 사이트, 2 로그인, 3 프로젝트와 이슈 유형, 연결.
    /// 토큰은 표준 입력으로만 받아 로그인이 되면 이 PC의 사용자 폴더에 둔다(JiraLogin). 설정 파일에는 사이트, 프로젝트, 이슈 유형만 적는다.
    /// </summary>
    sealed class JiraConnect : IConnectFlow
    {
        readonly HttpMessageHandler m_Handler;

        public JiraConnect() : this(null)
        {
        }

        public JiraConnect(HttpMessageHandler handler)
        {
            m_Handler = handler;
        }

        public string Group => "issues";
        public string Type => "jira";
        public string Name => "Jira";

        public ConnectPage Next(ConnectRequest request)
        {
            var page = new ConnectPage();
            Dictionary<string, object> issues = request.settings?.Issues;
            if (issues != null && "jira".Equals(issues.GetValueOrDefault("type"))) Describe(page, request, issues);
            page.intro = request.T("qaplay signs in to Jira Cloud with your Atlassian account's email and an API token. The token stays on this PC (your user folder), never in the project.",
                "qaplay는 Atlassian 계정의 이메일과 API 토큰으로 Jira Cloud에 로그인합니다. 토큰은 이 PC(사용자 폴더)에만 두고 프로젝트에는 넣지 않습니다.");

            // 1. 사이트
            string given = request.Answer("site") ?? (page.connected != null ? issues.GetValueOrDefault("site") as string : null);
            ConnectStep siteStep = page.Step(request.T("1. Jira site", "1. Jira 사이트"));
            siteStep.Field("site", request.T("Site address", "사이트 주소"), given ?? "").ask = true;
            siteStep.hint = request.T("The address you open Jira with, for example your-team.atlassian.net.", "Jira를 열 때의 주소입니다. 예: your-team.atlassian.net");
            if (given == null) return page;
            string site = JiraApi.SiteOf(given);
            var tracker = new JiraTracker(m_Handler);

            // 2. 로그인
            ConnectStep login = page.Step(request.T("2. Log in", "2. 로그인"));
            if (request.action == "login")
            {
                string email = request.Answer("email"), token = request.Answer("token");
                if (email == null || token == null) page.problem = request.T("Give the account email and the API token.", "계정 이메일과 API 토큰을 넣으세요.");
                else
                    try
                    {
                        page.done = request.T("Logged in as ", "로그인했습니다: ") + JiraCommand.LogIn(tracker, site, email, token);
                    }
                    catch (JiraException e)
                    {
                        page.problem = request.T("Could not log in: ", "로그인하지 못했습니다: ") + e.Message;
                    }
            }
            JiraLogin who = JiraLogin.For(site);
            if (who == null || request.action == "relogin" || request.action == "login" && page.problem != null)
            {
                login.Field("email", request.T("Account email", "계정 이메일"), request.Answer("email") ?? who?.Email ?? "");
                login.text = request.T("Make an API token: press \"Create API token\" (not the one with scopes), name it qaplay, pick when it expires, then Copy.",
                    "API 토큰을 만듭니다: \"Create API token\"(범위가 있는 것이 아닌 것)을 누르고, 이름을 qaplay로, 만료일을 고른 뒤 복사합니다.");
                login.linkLabel = request.T("Open: API tokens", "열기: API 토큰");
                login.link = JiraLogin.TokenPage;
                login.Field("token", request.T("API token (paste)", "API 토큰(붙여 넣기)"), null).secret = true;
                login.button = "login";
                login.buttonLabel = request.T("Log in", "로그인");
                login.hint = request.T("When the token expires, make a new one and log in again here.", "토큰이 만료되면 새로 만들어 여기서 다시 로그인합니다.");
                return page;
            }
            login.text = request.T("This PC logs in as ", "이 PC는 이 계정으로 로그인합니다: ") + who.Email;
            login.button = "relogin";
            login.buttonLabel = request.T("Another account...", "다른 계정으로...");

            // 3. 프로젝트와 이슈 유형
            ConnectStep projectStep = page.Step(request.T("3. Project", "3. 프로젝트"));
            projectStep.button = "projects";
            projectStep.buttonLabel = request.T("Read the projects", "프로젝트 불러오기");
            if (request.action != "projects" && request.Answer("project") == null) return page;
            List<(string key, string name, List<string> types)> projects;
            try
            {
                projects = JiraCommand.ReadProjects(tracker.Api(site, who));
            }
            catch (JiraException e)
            {
                page.problem = request.T("Could not read the projects: ", "프로젝트를 불러오지 못했습니다: ") + e.Message;
                return page;
            }
            projectStep.button = projectStep.buttonLabel = null;
            if (projects.Count == 0)
            {
                projectStep.text = request.T("This account sees no project on that site. Ask a Jira admin to add it to the QA project.",
                    "이 계정이 그 사이트에서 보는 프로젝트가 없습니다. Jira 관리자에게 QA 프로젝트에 넣어 달라고 하세요.");
                return page;
            }
            (string key, string name, List<string> types) project = projects.Find(one => one.key == request.Answer("project"));
            if (project.key == null) project = projects[0];
            ConnectField projectField = projectStep.Field("project", request.T("Project", "프로젝트"), project.key);
            projectField.ask = true;
            projectField.choices = projects.ConvertAll(one => (one.key, one.key + "  " + one.name));
            string type = request.Answer("issueType");
            if (!project.types.Contains(type)) type = project.types.Contains("Bug") ? "Bug" : project.types.Count > 0 ? project.types[0] : null;
            if (type == null) return page;
            projectStep.Field("issueType", request.T("Issue type", "이슈 유형"), type).choices = project.types.ConvertAll(one => (one, one));
            projectStep.hint = request.T("Each bug becomes an issue of this type, with the screen, the log and the steps attached and the label qaplay.",
                "버그마다 이 유형의 이슈가 하나 생깁니다. 화면, 로그, 재현 스텝이 첨부되고 qaplay 라벨이 붙습니다.");
            projectStep.button = "connect";
            projectStep.buttonLabel = request.T("Connect", "연결");

            if (request.action == "connect")
            {
                var connected = new Dictionary<string, object> { ["type"] = "jira", ["site"] = site, ["project"] = project.key, ["issueType"] = type };
                request.settings.Set("issues", connected);
                request.settings.Save();
                Describe(page, request, connected);
                page.finished = true;
                page.done = request.T("Just connected. Bugs already on this PC are sent with Send now.", "방금 연결했습니다. 이 PC에 이미 있는 버그는 \"지금 보내기\"로 보냅니다.");
            }
            return page;
        }

        static void Describe(ConnectPage page, ConnectRequest request, Dictionary<string, object> issues)
        {
            string site = issues.GetValueOrDefault("site") as string, project = issues.GetValueOrDefault("project") as string;
            page.url = site == null || project == null ? null : site.TrimEnd('/') + "/browse/" + project;
            page.connected = request.T("Bugs go to Jira: ", "버그가 Jira로 올라갑니다: ") + site + "  " + request.T("project ", "프로젝트 ") + project
                             + "  (" + (issues.GetValueOrDefault("issueType") ?? "Bug") + ")";
        }
    }
}
