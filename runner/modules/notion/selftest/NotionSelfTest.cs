using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Qaplay.Runner
{
    /// <summary>
    /// Notion 모듈의 검사(qaplay selftest가 이 모듈이 설치되어 있으면 부른다). 진짜 Notion 대신 FakeNotion이 답한다:
    /// 로그인 확인, 데이터베이스 찾기, 페이지 만들기, 파일 올리기, 상태 읽고 바꾸기, 한도와 429. 진짜 Notion이 이 가짜와 같게 답하는지는 실제 워크스페이스로 확인한다.
    /// </summary>
    sealed class NotionSelfTest : IModuleSelfTest
    {
        const string Token = "ntn_good-token";

        static void Check(bool condition, string what)
        {
            if (!condition) throw new InvalidOperationException("selftest failed: " + what);
        }

        static Dictionary<string, object> D(params object[] pairs)
        {
            var made = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) made[(string)pairs[i]] = pairs[i + 1];
            return made;
        }

        /// <summary>데이터베이스 둘(상태 속성이 있는 "QA 버그", 없는 "메모")을 가진 가짜 Notion.</summary>
        sealed class FakeNotion : HttpMessageHandler
        {
            public sealed class Page
            {
                public string id, title, statusId = "opt-todo";
                public readonly List<Dictionary<string, object>> blocks = new List<Dictionary<string, object>>();
            }

            public readonly Dictionary<string, Page> pages = new Dictionary<string, Page>();
            public readonly Dictionary<string, (string name, string type, bool sent)> uploads = new Dictionary<string, (string, string, bool)>();
            public long uploadLimit = 5 * 1024 * 1024;
            public int rateLimit, requests;
            public bool refuseCreate, noTodo;

            static readonly Dictionary<string, string> Options = new Dictionary<string, string> { ["opt-todo"] = "Not started", ["opt-doing"] = "In progress", ["opt-done"] = "Done" };

            static HttpResponseMessage Answer(HttpStatusCode status, object body) =>
                new HttpResponseMessage(status) { Content = new StringContent(Json.Write(body), Encoding.UTF8, "application/json") };

            static HttpResponseMessage Refuse(int status, string code, string message) =>
                Answer((HttpStatusCode)status, D("object", "error", "status", status, "code", code, "message", message));

            Dictionary<string, object> Bugs() => D(
                "object", "data_source", "id", "ds-bugs", "title", new List<object> { D("plain_text", "QA "), D("plain_text", "버그") }, "url", "https://www.notion.so/qa-bugs",
                "properties", D(
                    "Name", D("id", "title", "name", "Name", "type", "title", "title", D()),
                    "Status", D("id", "stat", "name", "Status", "type", "status", "status", D(
                        "options", new List<object> { D("id", "opt-todo", "name", "Not started"), D("id", "opt-doing", "name", "In progress"), D("id", "opt-done", "name", "Done") },
                        "groups", new List<object>
                        {
                            D("name", "To-do", "option_ids", noTodo ? new List<object>() : new List<object> { "opt-todo" }),
                            D("name", "In progress", "option_ids", noTodo ? new List<object> { "opt-todo", "opt-doing" } : new List<object> { "opt-doing" }),
                            D("name", "Complete", "option_ids", new List<object> { "opt-done" }),
                        }))));

            static Dictionary<string, object> Plain() => D(
                "object", "data_source", "id", "ds-plain", "title", new List<object> { D("plain_text", "메모") }, "url", "https://www.notion.so/memo",
                "properties", D("Name", D("id", "title", "name", "Name", "type", "title", "title", D())));

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(Handle(request));

            // 진짜 Notion처럼: 글 조각은 2000자, 블록은 한 번에 100개까지
            static string CheckBlocks(List<object> children)
            {
                if (children.Count > 100) return "children: more than 100 blocks";
                foreach (object child in children)
                {
                    var block = (Dictionary<string, object>)child;
                    var body = (Dictionary<string, object>)block[(string)block["type"]];
                    foreach (object piece in body.GetValueOrDefault("rich_text") as List<object> ?? new List<object>())
                        if (((string)((Dictionary<string, object>)((Dictionary<string, object>)piece)["text"])["content"]).Length > 2000) return "rich_text: more than 2000 characters";
                    if (body.GetValueOrDefault("type") as string == "file_upload")
                    {
                        string id = (string)((Dictionary<string, object>)body["file_upload"])["id"];
                        if (!Uploaded(id)) return "file_upload " + id + " was not sent";
                    }
                }
                return null;
            }

            static FakeNotion s_Current;
            static bool Uploaded(string id) => s_Current.uploads.TryGetValue(id, out var upload) && upload.sent;

            HttpResponseMessage Handle(HttpRequestMessage request)
            {
                s_Current = this;
                requests++;
                string url = request.RequestUri.ToString();
                if (!url.StartsWith(NotionApi.Root, StringComparison.Ordinal)) return Refuse(400, "invalid_request_url", "Invalid request URL.");
                if (!request.Headers.TryGetValues("Notion-Version", out IEnumerable<string> versions) || !new List<string>(versions).Contains(NotionApi.Version))
                    return Refuse(400, "missing_version", "Notion-Version header failed validation.");
                if (request.Headers.Authorization?.ToString() != "Bearer " + Token) return Refuse(401, "unauthorized", "API token is invalid.");
                if (rateLimit > 0)
                {
                    rateLimit--;
                    HttpResponseMessage slow = Refuse(429, "rate_limited", "You have been rate limited. Please try again in a few minutes.");
                    slow.Headers.Add("Retry-After", "1");
                    return slow;
                }
                string path = request.RequestUri.AbsolutePath.Substring("/v1/".Length);
                string[] parts = path.Split('/');
                string text = request.Content == null || request.Content is MultipartFormDataContent ? null : request.Content.ReadAsStringAsync().Result;
                var json = string.IsNullOrEmpty(text) ? null : (Dictionary<string, object>)Json.Parse(text);

                if (path == "users/me")
                    return Answer(HttpStatusCode.OK, D("object", "user", "type", "bot", "name", null,
                        "bot", D("owner", D("type", "user", "user", D("name", "QA 담당")), "workspace_name", "게임팀", "workspace_limits", D("max_file_upload_size_in_bytes", uploadLimit))));
                if (path == "search")
                {
                    if (!"data_source".Equals(((Dictionary<string, object>)json["filter"])["value"])) return Refuse(400, "validation_error", "filter.value should be page or data_source");
                    // 한 쪽에 하나씩: 다음 쪽을 읽는지 본다
                    bool second = json.GetValueOrDefault("start_cursor") as string == "c2";
                    return Answer(HttpStatusCode.OK, D("object", "list", "results", new List<object> { second ? Plain() : Bugs() }, "has_more", !second, "next_cursor", second ? null : "c2"));
                }
                if (parts[0] == "data_sources")
                    return parts[1] == "ds-bugs" ? Answer(HttpStatusCode.OK, Bugs()) : parts[1] == "ds-plain" ? Answer(HttpStatusCode.OK, Plain())
                        : Refuse(404, "object_not_found", "Could not find data_source with ID: " + parts[1] + ".");
                if (path == "pages" && request.Method == HttpMethod.Post)
                {
                    if (refuseCreate) return Refuse(403, "restricted_resource", "Insufficient permissions for this endpoint.");
                    var parent = (Dictionary<string, object>)json["parent"];
                    if (!"data_source_id".Equals(parent["type"]) || !"ds-bugs".Equals(parent["data_source_id"])) return Refuse(400, "validation_error", "parent should be a data source");
                    var title = (List<object>)((Dictionary<string, object>)((Dictionary<string, object>)json["properties"])["Name"])["title"];
                    string content = (string)((Dictionary<string, object>)((Dictionary<string, object>)title[0])["text"])["content"];
                    string wrong = content.Length > 2000 ? "title: more than 2000 characters" : CheckBlocks((List<object>)json["children"]);
                    if (wrong != null) return Refuse(400, "validation_error", wrong);
                    var page = new Page { id = "page-" + (pages.Count + 1), title = content };
                    foreach (object child in (List<object>)json["children"]) page.blocks.Add((Dictionary<string, object>)child);
                    pages[page.id] = page;
                    return Answer(HttpStatusCode.OK, D("object", "page", "id", page.id, "url", "https://www.notion.so/" + page.id));
                }
                if (parts[0] == "pages" || parts[0] == "blocks")
                {
                    if (!pages.TryGetValue(parts[1], out Page page)) return Refuse(404, "object_not_found", "Could not find page with ID: " + parts[1] + ".");
                    if (parts[0] == "blocks")
                    {
                        var children = (List<object>)json["children"];
                        string wrong = CheckBlocks(children);
                        if (wrong != null) return Refuse(400, "validation_error", wrong);
                        foreach (object child in children) page.blocks.Add((Dictionary<string, object>)child);
                        return Answer(HttpStatusCode.OK, D("object", "list", "results", children));
                    }
                    if (request.Method.Method == "PATCH")
                    {
                        string id = (string)((Dictionary<string, object>)((Dictionary<string, object>)((Dictionary<string, object>)json["properties"])["Status"])["status"])["id"];
                        if (!Options.ContainsKey(id)) return Refuse(400, "validation_error", "no such status option");
                        page.statusId = id;
                    }
                    return Answer(HttpStatusCode.OK, D("object", "page", "id", page.id, "url", "https://www.notion.so/" + page.id, "properties", D(
                        "Name", D("type", "title", "title", new List<object> { D("plain_text", page.title) }),
                        "Status", D("id", "stat", "type", "status", "status", D("id", page.statusId, "name", Options[page.statusId])))));
                }
                if (path == "file_uploads")
                {
                    string id = "up-" + (uploads.Count + 1);
                    uploads[id] = ((string)json["filename"], (string)json["content_type"], false);
                    return Answer(HttpStatusCode.OK, D("object", "file_upload", "id", id, "status", "pending", "upload_url", NotionApi.Root + "file_uploads/" + id + "/send"));
                }
                if (parts[0] == "file_uploads" && parts.Length == 3 && parts[2] == "send")
                {
                    if (!uploads.TryGetValue(parts[1], out var upload)) return Refuse(404, "object_not_found", "no such upload");
                    foreach (HttpContent part in (MultipartFormDataContent)request.Content)
                        if (part.Headers.ContentDisposition?.Name?.Trim('"') == "file" && part.Headers.ContentDisposition.FileName.Trim('"') == upload.name)
                        {
                            uploads[parts[1]] = (upload.name, upload.type, true);
                            return Answer(HttpStatusCode.OK, D("object", "file_upload", "id", parts[1], "status", "uploaded"));
                        }
                    return Refuse(400, "validation_error", "the form has no file part");
                }
                return Refuse(400, "invalid_request_url", "Invalid request URL: " + path);
            }
        }

        static string BlockText(Dictionary<string, object> block)
        {
            var all = new StringBuilder();
            foreach (object piece in ((Dictionary<string, object>)block[(string)block["type"]]).GetValueOrDefault("rich_text") as List<object> ?? new List<object>())
                all.Append(((Dictionary<string, object>)((Dictionary<string, object>)piece)["text"])["content"]);
            return all.ToString();
        }

        public void Run()
        {
            string folder = Path.Combine(Path.GetTempPath(), "qaplay-selftest-" + Guid.NewGuid().ToString("N"));
            string home = Environment.GetEnvironmentVariable("QAPLAY_HOME"), envToken = Environment.GetEnvironmentVariable("QAPLAY_NOTION_TOKEN");
            try
            {
                Directory.CreateDirectory(folder);
                Environment.SetEnvironmentVariable("QAPLAY_HOME", Path.Combine(folder, "home"));
                Environment.SetEnvironmentVariable("QAPLAY_NOTION_TOKEN", null);
                var notion = new FakeNotion();

                // ---- 연동 화면(qaplay connect notion): 로그인, 데이터베이스와 상태 속성, 연결 ----
                var flow = new NotionConnect(notion);
                string settingsFile = Path.Combine(folder, "qaplay.json");
                ConnectPage Ask(string action, params string[] answers)
                {
                    var request = new ConnectRequest { action = action, settings = ProjectSettings.Load(settingsFile), korean = true };
                    for (int i = 0; i < answers.Length; i += 2) request.answers[answers[i]] = answers[i + 1];
                    return flow.Next(request);
                }
                ConnectPage page = Ask("");
                ConnectStep loginStep = page.steps[0];
                Check(page.steps.Count == 1 && loginStep.button == "login" && loginStep.link == NotionLogin.TokenPage && loginStep.fields.Exists(field => field.key == "token" && field.secret)
                      && page.connected == null, "the screen starts with the login, with the token page and a secret field");
                page = Ask("login", "token", "ntn_wrong");
                Check(page.problem != null && page.problem.StartsWith("로그인하지 못했습니다") && page.problem.Contains("401") && !File.Exists(NotionLogin.DefaultFile) && page.steps.Count == 1,
                    "a wrong token is told and not kept");
                page = Ask("login", "token", Token);
                Check(page.problem == null && page.done == "로그인했습니다: QA 담당 (게임팀)" && page.steps.Count == 2 && page.steps[0].button == "relogin" && page.steps[1].button == "databases",
                    "a good token logs in as its maker, and the next step asks to read the databases");
                Check(!Json.Write(page.Data()).Contains(Token) && NotionLogin.DefaultFile.StartsWith(Path.Combine(folder, "home")), "the token never goes back to the screen and is kept in the user folder");
                page = Ask("databases");
                ConnectStep step = page.steps[1];
                Check(step.fields.Count == 2 && step.fields[0].value == "ds-bugs" && step.fields[0].choices.Count == 2 && step.fields[0].choices[0].label == "QA 버그"
                      && step.fields[1].value == "Status" && step.button == "connect", "every page of the databases is read, the first picked with its Status");
                page = Ask("", "dataSource", "ds-plain");
                step = page.steps[1];
                Check(step.fields.Count == 1 && page.problem.Contains("상태 속성이 없어") && step.button == "databases" && step.buttonLabel == "다시 불러오기", "a database without a status property says, as a problem, to add one");
                page = Ask("connect", "dataSource", "ds-bugs", "status", "Status");
                ProjectSettings settings = ProjectSettings.Load(settingsFile);
                Check(page.finished && page.url == "https://www.notion.so/qa-bugs" && "notion".Equals(settings.Issues["type"]) && "ds-bugs".Equals(settings.Issues["dataSource"])
                      && "Status".Equals(settings.Issues["status"]) && !File.ReadAllText(settingsFile).Contains(Token), "connect writes the database and status, never the token");
                page = Ask("");
                Check(page.connected == "버그가 Notion으로 올라갑니다: QA 버그  (상태 속성 Status)", "a connected Notion is described");

                var tracker = new NotionTracker(notion);
                try { tracker.Check(D("type", "notion", "status", "Status")); Check(false, "a tracker without a data source is refused"); }
                catch (FormatException e) { Check(e.Message.Contains("dataSource"), "and says what is missing"); }
                try { tracker.Check(D("type", "notion", "dataSource", "ds-bugs", "status", "Status", "project", "QA")); Check(false, "an unknown name is refused"); }
                catch (FormatException) { }

                // ---- 맞추기: 페이지와 첨부 ----
                var store = new BugStore(Path.Combine(folder, "bugs"));
                Dictionary<string, object> crash = store.Create("crash", "Crash while running shop");
                crash["platform"] = "Android";
                crash["description"] = new string('설', 4500); // 글 조각 하나(2000자)보다 긴 설명
                store.Save(crash);
                File.WriteAllText(Path.Combine(store.FolderOf("0001"), "steps.yaml"), "name: shop\n---\n- tapOn: 구매\n");
                File.WriteAllText(Path.Combine(store.FolderOf("0001"), "log.txt"), "the game log\n");
                File.WriteAllBytes(Path.Combine(store.FolderOf("0001"), "screenshot.png"), new byte[] { 0x89, 0x50, 0x4E, 0x47 });
                store.Create("manual", new string('긴', 2500)); // 제목 한도(2000자)보다 긴 제목

                var trackers = new IssueTrackers(tracker);
                var said = new List<string>();
                IIssueConnection connection = IssueSync.Open(settings, trackers, out IIssueTracker used);
                Check(used == tracker && IssueSync.Run(store, tracker, connection, said.Add), "the bugs are sent: " + string.Join(" | ", said));
                FakeNotion.Page first = notion.pages["page-1"];
                Check(notion.pages.Count == 2 && first.title == "Crash while running shop" && notion.pages["page-2"].title.Length == 2000, "a page per bug, titles cut to what Notion takes");
                Check(BlockText(first.blocks[0]).Length == 4500, "a long description is split into pieces, not cut");
                Dictionary<string, object> code = first.blocks.Find(block => "code".Equals(block["type"]));
                Check(code != null && "yaml".Equals(((Dictionary<string, object>)code["code"])["language"]) && BlockText(code).Contains("- tapOn: 구매"), "the steps go in as a yaml code block");
                List<Dictionary<string, object>> files = first.blocks.FindAll(block => "image".Equals(block["type"]) || "file".Equals(block["type"]));
                Check(files.Count == 3 && "image".Equals(files[0]["type"]) && notion.uploads.Count == 3 && notion.uploads["up-1"].type == "image/png"
                      && "log.txt".Equals(((Dictionary<string, object>)files[1]["file"])["name"]), "the screen is an image, the log and steps are files, each uploaded before it is attached");
                var linked = (Dictionary<string, object>)store.Load("0001")["issue"];
                Check("page-1".Equals(linked["key"]) && "https://www.notion.so/page-1".Equals(linked["url"]) && "Not started".Equals(linked["status"]), "the bug knows its page");
                Check(said.Exists(line => line.StartsWith("bug 0001 -> page-1")), "and says where it went");

                int blocks = first.blocks.Count;
                Check(IssueSync.Run(store, tracker, connection, said.Add) && notion.pages.Count == 2 && first.blocks.Count == blocks, "syncing again sends nothing twice");

                // ---- Notion에서 Complete 묶음으로 옮기면 이 PC에서도 resolved ----
                first.statusId = "opt-done";
                IssueSync.Run(store, tracker, connection, said.Add);
                Check("resolved".Equals(store.Load("0001")["status"]) && "Done".Equals(((Dictionary<string, object>)store.Load("0001")["issue"])["status"]), "Complete in Notion is resolved here");

                // ---- 다시 났다: 본문에 적고, To-do 묶음으로 되돌린다. 새 로그도 올린다 ----
                Dictionary<string, object> again = store.Load("0001");
                again["count"] = 2;
                again["lastSeen"] = BugStore.Now();
                BugStore.Reopen(again);
                store.Save(again);
                File.WriteAllText(Path.Combine(store.FolderOf("0001"), "log.txt"), "the log of the second crash\n");
                File.SetLastWriteTimeUtc(Path.Combine(store.FolderOf("0001"), "log.txt"), DateTime.UtcNow.AddMinutes(1));
                Check(IssueSync.Run(store, tracker, connection, said.Add), "a bug seen again is synced");
                string last = BlockText(first.blocks[first.blocks.Count - 1]);
                Check(first.statusId == "opt-todo" && last.Contains("2 time(s)") && last.Contains("reopened as a regression"), "it is set back to To-do, with a note at the end");
                Check(notion.uploads.Count == 4 && "open".Equals(store.Load("0001")["status"]), "the new log is uploaded; open here");

                // ---- To-do 묶음에 값이 없는 상태 속성: 적기만 하고, 같은 것을 되풀이하지 않는다 ----
                first.statusId = "opt-done";
                notion.noTodo = true;
                connection = IssueSync.Open(settings, trackers, out _);
                again = store.Load("0001");
                again["count"] = 3;
                store.Save(again);
                blocks = first.blocks.Count;
                Check(IssueSync.Run(store, tracker, connection, said.Add) && first.blocks.Count == blocks + 1 && first.statusId == "opt-done"
                      && said[said.Count - 1].Contains("reopen it in Notion by hand"), "it says to reopen by hand");
                Check(IssueSync.Run(store, tracker, connection, said.Add) && first.blocks.Count == blocks + 1, "and the note is not added again");
                notion.noTodo = false;

                // ---- 워크스페이스가 받지 않는 크기의 파일: 멈추지 않고 그 사실을 적는다 ----
                notion.uploadLimit = 1000;
                connection = IssueSync.Open(settings, trackers, out _);
                store.Create("exception", "NullReferenceException in Shop");
                File.WriteAllText(Path.Combine(store.FolderOf("0003"), "log.txt"), new string('x', 5000));
                int uploads = notion.uploads.Count;
                Check(IssueSync.Run(store, tracker, connection, said.Add) && notion.uploads.Count == uploads, "a file too big for the workspace is not uploaded");
                FakeNotion.Page third = notion.pages["page-3"];
                Check(BlockText(third.blocks[third.blocks.Count - 1]).Contains("larger than this Notion workspace takes"), "and the page says so");

                // ---- 너무 잦다(429): Retry-After만큼 기다렸다 다시 보낸다 ----
                var waited = new List<int>();
                var api = new NotionApi(Token, notion) { wait = waited.Add };
                notion.rateLimit = 2;
                IssueState state = new NotionConnection(api, "ds-bugs", "Status").State("page-1");
                Check(state.name == "Done" && state.done && waited.Count == 2 && waited[0] == 1, "a rate limit is waited out");

                // ---- 만들지 못하면 이어지지 않고, 안내가 권한을 말한다 ----
                notion.refuseCreate = true;
                store.Create("freeze", "Freeze while running gift");
                Check(!IssueSync.Run(store, tracker, connection, said.Add) && !store.Load("0004").ContainsKey("issue") && said[said.Count - 1].Contains("Notion API capability"),
                    "a refused page is not linked, and the hint says which capability");

                // ---- 로그인하지 않은 PC, 그리고 CI ----
                Environment.SetEnvironmentVariable("QAPLAY_HOME", Path.Combine(folder, "other-pc"));
                try { IssueSync.Open(settings, trackers, out _); Check(false, "a PC that is not logged in cannot open Notion"); }
                catch (UsageException e) { Check(e.Message.Contains("not logged in") && e.Message.Contains("Project Settings > qaplay"), "and is told where to log in"); }
                Environment.SetEnvironmentVariable("QAPLAY_NOTION_TOKEN", Token);
                Check(IssueSync.Open(settings, trackers, out _) != null && NotionLogin.Saved().FromEnvironment, "CI logs in with QAPLAY_NOTION_TOKEN");
            }
            finally
            {
                Environment.SetEnvironmentVariable("QAPLAY_HOME", home);
                Environment.SetEnvironmentVariable("QAPLAY_NOTION_TOKEN", envToken);
                Directory.Delete(folder, true);
            }
        }
    }
}
