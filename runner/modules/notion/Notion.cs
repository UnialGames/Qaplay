using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Qaplay.Runner
{
    /// <summary>Notion이 거절했거나 닿지 않았다. 까닭과 사람이 할 일(Hint)을 함께 알린다.</summary>
    sealed class NotionException : IOException
    {
        public readonly int Status;
        public readonly string Code, Hint;

        public NotionException(int status, string code, string message, string hint) : base(message + (hint == null ? "" : " (" + hint + ")"))
        {
            Status = status;
            Code = code;
            Hint = hint;
        }
    }

    /// <summary>
    /// 이 PC의 Notion 로그인 정보: API 토큰 하나와 그 토큰이 누구인지. 사용자 폴더의 .qaplay/notion.json에 둔다(저장소 밖, 그 PC의 그 사용자 것).
    /// CI에서는 환경 변수 QAPLAY_NOTION_TOKEN이 먼저다(파일을 두지 않는다).
    /// </summary>
    // ponytail: 토큰은 PC마다 하나다(워크스페이스마다 따로 두지 않는다). 다른 워크스페이스의 데이터베이스를 쓰려면 다시 로그인한다
    sealed class NotionLogin
    {
        /// <summary>개인 액세스 토큰을 만드는 곳. 그 토큰은 만든 사람이 보는 데이터베이스를 그대로 본다(연결을 더하는 단계가 없다).</summary>
        public const string TokenPage = "https://www.notion.so/developers/tokens";

        public string Token, Name;
        public bool FromEnvironment;

        public static string DefaultFile => QaplayHome.File("notion.json");

        /// <summary>이 PC의 로그인 정보. 없으면 null.</summary>
        public static NotionLogin Saved()
        {
            string fromEnv = Environment.GetEnvironmentVariable("QAPLAY_NOTION_TOKEN");
            if (!string.IsNullOrEmpty(fromEnv)) return new NotionLogin { Token = fromEnv, Name = "QAPLAY_NOTION_TOKEN", FromEnvironment = true };
            if (!File.Exists(DefaultFile)) return null;
            try
            {
                return Json.Parse(File.ReadAllText(DefaultFile)) is Dictionary<string, object> saved && saved.GetValueOrDefault("token") is string token
                    ? new NotionLogin { Token = token, Name = saved.GetValueOrDefault("name") as string }
                    : null;
            }
            catch (FormatException)
            {
                // 내용은 보여 주지 않는다(토큰이 들어 있다)
                throw new UsageException(DefaultFile + " cannot be read: log in to Notion again (Unity: Project Settings > qaplay)");
            }
        }

        public static void Save(string token, string name)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DefaultFile));
            File.WriteAllText(DefaultFile, Json.Write(new Dictionary<string, object> { ["token"] = token, ["name"] = name }, true), new UTF8Encoding(false));
        }
    }

    /// <summary>Notion REST API. 토큰(개인 액세스 토큰이나 연결의 API 토큰)으로 부른다. 요청을 보내는 것(handler)은 넣어 줄 수 있다(검사는 가짜를 넣는다).</summary>
    sealed class NotionApi
    {
        public const string Root = "https://api.notion.com/v1/";
        /// <summary>쓰는 API 버전. 데이터베이스 안의 데이터 소스(data_source)를 부모로 쓰는 버전이다.</summary>
        public const string Version = "2026-12-01";

        readonly HttpClient m_Http;
        /// <summary>너무 잦다(429)고 하면 Retry-After만큼 기다린다. 검사는 기다리지 않게 바꾼다.</summary>
        internal Action<int> wait = seconds => Thread.Sleep(TimeSpan.FromSeconds(Math.Min(seconds, 30)));

        public NotionApi(string token, HttpMessageHandler handler)
        {
            m_Http = handler == null ? new HttpClient() : new HttpClient(handler, false);
            m_Http.Timeout = TimeSpan.FromSeconds(60);
            m_Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            m_Http.DefaultRequestHeaders.Add("Notion-Version", Version);
            m_Http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        public Dictionary<string, object> Get(string path) => Send(() => new HttpRequestMessage(HttpMethod.Get, Root + path));

        public Dictionary<string, object> Post(string path, object body) => Send(() => new HttpRequestMessage(HttpMethod.Post, Root + path) { Content = JsonBody(body) });

        public Dictionary<string, object> Patch(string path, object body) => Send(() => new HttpRequestMessage(HttpMethod.Patch, Root + path) { Content = JsonBody(body) });

        static HttpContent JsonBody(object body) => new StringContent(Json.Write(body), Encoding.UTF8, "application/json");

        /// <summary>파일 하나를 올린다(한 번에 보내는 방식). 블록에 붙일 때 쓰는 올린 파일의 id를 돌려준다.</summary>
        public string Upload(string file, string type)
        {
            string name = Path.GetFileName(file);
            string id = (string)Post("file_uploads", new Dictionary<string, object> { ["mode"] = "single_part", ["filename"] = name, ["content_type"] = type })["id"];
            byte[] bytes = File.ReadAllBytes(file);
            Send(() =>
            {
                var part = new ByteArrayContent(bytes);
                part.Headers.ContentType = new MediaTypeHeaderValue(type);
                var form = new MultipartFormDataContent { { part, "file", name } };
                return new HttpRequestMessage(HttpMethod.Post, Root + "file_uploads/" + id + "/send") { Content = form };
            });
            return id;
        }

        Dictionary<string, object> Send(Func<HttpRequestMessage> make)
        {
            for (int tries = 1; ; tries++)
            {
                HttpResponseMessage response;
                try
                {
                    response = m_Http.SendAsync(make()).GetAwaiter().GetResult();
                }
                catch (HttpRequestException e)
                {
                    throw new NotionException(0, null, "cannot reach api.notion.com: " + e.Message, "check the network");
                }
                catch (TaskCanceledException)
                {
                    throw new NotionException(0, null, "api.notion.com did not answer in 60 seconds", "check the network");
                }
                string text = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                int status = (int)response.StatusCode;
                if (status >= 200 && status < 300) return text.Trim().Length == 0 ? null : Json.Parse(text) as Dictionary<string, object>;
                Dictionary<string, object> error = null;
                try
                {
                    error = Json.Parse(text) as Dictionary<string, object>;
                }
                catch (FormatException)
                {
                }
                string code = error?.GetValueOrDefault("code") as string;
                // 너무 잦다: 그 요청은 처리되지 않았으니 기다렸다 다시 보낸다
                if (status == 429 && code != "public_api_request_blocked" && tries < 4)
                {
                    wait(response.Headers.RetryAfter?.Delta is TimeSpan delta ? (int)delta.TotalSeconds : 1);
                    continue;
                }
                string message = error?.GetValueOrDefault("message") as string ?? (text.Length > 200 ? text.Substring(0, 200) : text);
                throw new NotionException(status, code, "Notion answered " + status + (code == null ? "" : " " + code) + ": " + message, Hint(status));
            }
        }

        static string Hint(int status) => status switch
        {
            401 => "the token is wrong or has expired: make a new one at " + NotionLogin.TokenPage + " and log in again",
            403 => "the token may not do that: give it the Notion API capability (a connection's token needs Read, Update and Insert content)",
            404 => "it is not there, or this token cannot see it: a connection's token sees a database only after you add the connection to it "
                   + "(in Notion: the database's ••• menu > Connections > + Add connection)",
            _ => null,
        };
    }

    /// <summary>Notion(전략). Notion 모듈이 더하는 이슈 관리 도구다. 설정: issues = { type: notion, dataSource, status, title, url }.</summary>
    sealed class NotionTracker : IIssueTracker
    {
        static readonly string[] Keys = { "type", "dataSource", "status", "title", "url" };
        readonly HttpMessageHandler m_Handler;

        public NotionTracker() : this(null)
        {
        }

        /// <param name="handler">Notion에 요청을 보내는 것. null이면 진짜 Notion이다.</param>
        public NotionTracker(HttpMessageHandler handler)
        {
            m_Handler = handler;
        }

        public string Type => "notion";
        public string Name => "Notion";

        public void Check(Dictionary<string, object> config)
        {
            foreach (string key in config.Keys)
                if (Array.IndexOf(Keys, key) < 0) throw new FormatException("unknown name \"" + key + "\" (use " + string.Join(", ", Keys) + ")");
            if (!(config.GetValueOrDefault("dataSource") is string source) || source.Trim().Length == 0)
                throw new FormatException("a notion tracker needs \"dataSource\": the id of the database's data source (connect it in Unity: Project Settings > qaplay)");
            if (!(config.GetValueOrDefault("status") is string status) || status.Trim().Length == 0)
                throw new FormatException("a notion tracker needs \"status\": the name of the database's status property");
        }

        public IIssueConnection Open(Dictionary<string, object> config)
        {
            NotionLogin login = NotionLogin.Saved() ?? throw new UsageException("this PC is not logged in to Notion: log in in Unity (Project Settings > qaplay)");
            return new NotionConnection(Api(login.Token), ((string)config["dataSource"]).Trim(), ((string)config["status"]).Trim());
        }

        public NotionApi Api(string token) => new NotionApi(token, m_Handler);
    }

    /// <summary>
    /// 버그 하나가 데이터베이스의 페이지 하나다. 제목은 그 데이터베이스의 제목 속성, 정보와 재현 스텝은 페이지의 본문, 첨부는 본문 끝의 이미지와 파일 블록.
    /// 상태는 고른 상태 속성으로 읽는다: Complete 묶음의 값이면 끝난 것. 다시 열 때는 To-do 묶음의 첫 값으로 바꾼다.
    /// </summary>
    sealed class NotionConnection : IIssueConnection
    {
        // Notion이 받는 한도: 글 조각 하나 2000자, 한 번에 보내는 블록 100개
        const int TextLimit = 2000, BlockLimit = 100;
        // 한 번에 보내는 방식으로 올리는 파일의 한도. 워크스페이스의 한도(무료 5 MB)가 더 작으면 그것을 쓴다
        const long UploadLimit = 20L * 1024 * 1024;

        readonly NotionApi m_Api;
        readonly string m_Source, m_Status;
        Dictionary<string, object> m_Schema;
        long m_UploadLimit = -1;

        public NotionConnection(NotionApi api, string source, string status)
        {
            m_Api = api;
            m_Source = source;
            m_Status = status;
        }

        /// <summary>데이터 소스의 속성들(이름마다). 한 번만 읽는다.</summary>
        Dictionary<string, object> Schema => m_Schema ??= (Dictionary<string, object>)m_Api.Get("data_sources/" + m_Source)["properties"];

        /// <summary>그 데이터베이스의 제목 속성의 이름(보통 Name).</summary>
        internal static string TitleOf(Dictionary<string, object> properties)
        {
            foreach (KeyValuePair<string, object> property in properties)
                if ("title".Equals(((Dictionary<string, object>)property.Value).GetValueOrDefault("type"))) return property.Key;
            throw new UsageException("the Notion database has no title property");
        }

        /// <summary>상태 속성의 묶음(To-do, In progress, Complete)마다 그 값들의 id.</summary>
        Dictionary<string, List<object>> Groups()
        {
            var status = Schema.GetValueOrDefault(m_Status) as Dictionary<string, object>;
            if (status == null || !"status".Equals(status.GetValueOrDefault("type")))
                throw new UsageException("the Notion database has no status property \"" + m_Status + "\": connect it again in Unity (Project Settings > qaplay)");
            var groups = new Dictionary<string, List<object>>();
            foreach (object group in ((Dictionary<string, object>)status["status"])["groups"] as List<object> ?? new List<object>())
            {
                var one = (Dictionary<string, object>)group;
                groups[(string)one["name"]] = one.GetValueOrDefault("option_ids") as List<object> ?? new List<object>();
            }
            return groups;
        }

        static Dictionary<string, object> Text(string text) => new Dictionary<string, object>
        {
            ["type"] = "text", ["text"] = new Dictionary<string, object> { ["content"] = text },
        };

        /// <summary>글을 Notion이 받는 조각(2000자)들로 나눈다.</summary>
        static List<object> Pieces(string text)
        {
            var pieces = new List<object>();
            for (int at = 0; at < text.Length; at += TextLimit) pieces.Add(Text(text.Substring(at, Math.Min(TextLimit, text.Length - at))));
            return pieces;
        }

        static Dictionary<string, object> Block(string type, Dictionary<string, object> body)
        {
            body = body ?? new Dictionary<string, object>();
            return new Dictionary<string, object> { ["object"] = "block", ["type"] = type, [type] = body };
        }

        static Dictionary<string, object> Paragraph(string text) => Block("paragraph", new Dictionary<string, object> { ["rich_text"] = Pieces(text) });

        public IssueRef Create(BugDraft bug)
        {
            string title = (bug.title ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (title.Length == 0) title = "qaplay bug " + bug.id;
            if (title.Length > TextLimit) title = title.Substring(0, TextLimit);
            var children = new List<object>();
            foreach (string line in bug.lines)
                if (children.Count < BlockLimit - 2) children.Add(Paragraph(line));
            if (bug.steps != null)
            {
                children.Add(Paragraph("Steps to reproduce (a qaplay rule file; replay it with qaplay run):"));
                // ponytail: 스텝이 200 KB(조각 100개)를 넘으면 잘린다. 전부는 첨부한 steps.yaml에 있다
                List<object> code = Pieces(bug.steps);
                if (code.Count > 100) code = code.GetRange(0, 100);
                children.Add(Block("code", new Dictionary<string, object> { ["rich_text"] = code, ["language"] = "yaml" }));
            }
            Dictionary<string, object> page = m_Api.Post("pages", new Dictionary<string, object>
            {
                ["parent"] = new Dictionary<string, object> { ["type"] = "data_source_id", ["data_source_id"] = m_Source },
                ["properties"] = new Dictionary<string, object> { [TitleOf(Schema)] = new Dictionary<string, object> { ["title"] = new List<object> { Text(title) } } },
                ["children"] = children,
            });
            return new IssueRef { key = (string)page["id"], url = page.GetValueOrDefault("url") as string };
        }

        long Limit()
        {
            if (m_UploadLimit >= 0) return m_UploadLimit;
            long limit = UploadLimit;
            if ((m_Api.Get("users/me").GetValueOrDefault("bot") as Dictionary<string, object>)?.GetValueOrDefault("workspace_limits") is Dictionary<string, object> limits
                && limits.GetValueOrDefault("max_file_upload_size_in_bytes") is object max && max != null)
                limit = Math.Min(limit, Convert.ToInt64(max));
            return m_UploadLimit = limit;
        }

        public void Attach(string key, string file)
        {
            string name = Path.GetFileName(file);
            long size = new FileInfo(file).Length, limit = Limit();
            Dictionary<string, object> block;
            if (size > limit)
            {
                // 올리지 못하는 크기다. 실패로 멈추면 다음 맞추기도 같은 데서 멈추니, 그 사실만 적어 둔다
                block = Paragraph(name + " (" + (size / 1024) + " KB) is larger than this Notion workspace takes (" + (limit / 1024) + " KB); it is in the bug's folder on the PC that found it");
            }
            else
            {
                bool image = name.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
                string id = m_Api.Upload(file, image ? "image/png" : "text/plain");
                var upload = new Dictionary<string, object> { ["type"] = "file_upload", ["file_upload"] = new Dictionary<string, object> { ["id"] = id } };
                if (!image) upload["name"] = name;
                block = Block(image ? "image" : "file", upload);
            }
            m_Api.Patch("blocks/" + key + "/children", new Dictionary<string, object> { ["children"] = new List<object> { block } });
        }

        public IssueState State(string key)
        {
            Dictionary<string, object> page = m_Api.Get("pages/" + key);
            var value = ((page.GetValueOrDefault("properties") as Dictionary<string, object>)?.GetValueOrDefault(m_Status) as Dictionary<string, object>)
                ?.GetValueOrDefault("status") as Dictionary<string, object>;
            if (value == null) return new IssueState { name = "", done = false };
            return new IssueState { name = value.GetValueOrDefault("name") as string ?? "", done = Groups().GetValueOrDefault("Complete")?.Contains(value.GetValueOrDefault("id")) == true };
        }

        public bool Seen(string key, string note, bool reopen)
        {
            // 다시 열기: 상태를 To-do 묶음의 첫 값으로. 그 묶음에 값이 없으면 열지 못한다(적기만 하고, 같은 것을 다시 적지 않게 실패로 멈추지 않는다)
            bool reopened = false;
            if (reopen && Groups().GetValueOrDefault("To-do") is List<object> todo && todo.Count > 0)
            {
                m_Api.Patch("pages/" + key, new Dictionary<string, object>
                {
                    ["properties"] = new Dictionary<string, object> { [m_Status] = new Dictionary<string, object> { ["status"] = new Dictionary<string, object> { ["id"] = todo[0] } } },
                });
                reopened = true;
            }
            // 덧글 대신 본문 끝에 적는다: 덧글은 연결에 따로 권한을 줘야 하고, 본문은 페이지를 만들 수 있으면 쓸 수 있다
            m_Api.Patch("blocks/" + key + "/children", new Dictionary<string, object>
            {
                ["children"] = new List<object> { Paragraph(reopened ? note + " (reopened as a regression)" : note) },
            });
            return !reopen || reopened;
        }
    }
}
