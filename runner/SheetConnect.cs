using System;
using System.Collections.Generic;
using System.IO;

namespace Qaplay.Runner
{
    /// <summary>
    /// 시트를 잇는 화면(qaplay connect csv, xlsx, google). 시트가 어디에 있는지는 그 종류가 받는다(ISheetConnectSource).
    /// 그다음은 종류와 상관없이 같다: 시트를 열어 보고, TC가 있는 탭과 칸과 도구가 적는 말을 고르고, 잇는다(qaplay tc init과 같은 길).
    /// </summary>
    sealed class SheetConnect : IConnectFlow
    {
        public readonly ISheetProvider Provider;
        readonly ISheetConnectSource m_Source;
        readonly SheetProviders m_Providers;

        SheetConnect(ISheetProvider provider, SheetProviders providers)
        {
            Provider = provider;
            m_Source = (ISheetConnectSource)provider;
            m_Providers = providers;
        }

        /// <summary>화면에서 이을 수 있는 종류마다 하나.</summary>
        public static List<IConnectFlow> For(SheetProviders providers)
        {
            var flows = new List<IConnectFlow>();
            foreach (ISheetProvider provider in providers.All)
                if (provider is ISheetConnectSource) flows.Add(new SheetConnect(provider, providers));
            return flows;
        }

        public string Group => "sheet";
        public string Type => Provider.Type;
        public string Name => Provider.Name;

        static readonly (string key, string en, string ko)[] Columns =
        {
            ("tc", "Column: test case number", "칸: TC 번호"), ("content", "Column: what to do", "칸: 내용(스텝)"), ("expected", "Column: expected result", "칸: 기대 결과"),
        };

        public ConnectPage Next(ConnectRequest request)
        {
            var settings = (ProjectSettings)request.settings;
            var page = new ConnectPage();
            if (settings.Sheet != null && Type.Equals(settings.Sheet.GetValueOrDefault("type") ?? "csv")) Describe(page, request, settings);

            Dictionary<string, string> options = m_Source.Source(page, request);
            if (options == null) return page;

            ConnectStep step = page.Step(page.steps.Count + 1 + request.T(". Tab and columns", ". 탭과 칸"));
            if (request.action != "check" && request.action != "connect" && request.Answer("tab") == null)
                return Check(page, step, request);
            SheetSource source;
            try
            {
                source = Provider.Locate(new SetupContext(ArgsOf("tc", options), question => null, line => { }, settings.Folder));
            }
            catch (SheetAccessException e)
            {
                page.problem = m_Source.Explain(e, request);
                return Check(page, step, request);
            }
            catch (Exception e) when (e is UsageException || e is IOException)
            {
                page.problem = request.T("The sheet could not be opened: ", "시트를 열지 못했습니다: ") + e.Message;
                return Check(page, step, request);
            }
            if (source.tables.Count == 0)
            {
                page.problem = request.T("The sheet has no tab.", "시트에 탭이 없습니다.");
                return Check(page, step, request);
            }

            // 탭: 고른 것, 없으면 TC 번호로 보이는 칸이 있는 첫 탭
            SheetTable table = source.tables.Find(one => one.name == request.Answer("tab"))
                               ?? source.tables.Find(one => SheetSetup.Suggest(one.header, "tc") != null) ?? source.tables[0];
            step.text = request.T("The sheet opened. Check the tab and the columns found, then press Connect. The tool adds its own columns (rule status, latest result, ...) after yours and never changes the columns you wrote.",
                "시트를 열었습니다. 찾은 탭과 칸을 확인하고 \"연결\"을 누르세요. 도구는 사람이 적은 칸 뒤에 자기 칸(규칙 상태, 최신 결과 등)을 더하고, 사람이 적은 칸은 고치지 않습니다.");
            ConnectField tab = step.Field("tab", request.T("Tab with the test cases", "TC가 있는 탭"), table.name);
            tab.ask = true;
            tab.choices = source.tables.ConvertAll(one => (one.name, one.name));

            List<string> header = table.header;
            bool empty = header.TrueForAll(string.IsNullOrWhiteSpace);
            var chosen = new Dictionary<string, string>();
            if (empty)
                step.hint = request.T("This tab is empty. When you connect, the column names (TC, Steps, Expected) are written in it; then write your test cases under them.",
                    "이 탭은 비어 있습니다. 연결하면 칸 이름(TC 번호, 내용, 기대 결과)을 적어 드립니다. 그 아래에 TC를 적으면 됩니다.");
            else
            {
                var choices = new List<(string, string)> { ("", request.T("(none)", "(없음)")) };
                choices.AddRange(header.ConvertAll(name => (name, name)));
                foreach ((string key, string en, string ko) in Columns)
                {
                    // 고른 것("" 은 없음을 고른 것), 고르지 않았거나 다른 탭의 칸이면 흔한 이름에서 찾은 것
                    string picked = request.answers.TryGetValue(key + "Column", out string given) && given != null && (given.Length == 0 || header.Contains(given))
                        ? given : SheetSetup.Suggest(header, key) ?? "";
                    chosen[key] = picked;
                    step.Field(key + "Column", request.T(en, ko), picked).choices = choices;
                }
            }
            string language = request.Answer("lang") ?? (header.Exists(SheetSetup.Korean) || SheetSetup.Korean(table.name) ? "ko" : "en");
            step.Field("lang", request.T("Words the tool writes", "도구가 적는 말"), language).choices =
                new List<(string, string)> { ("en", "English (passed, failed)"), ("ko", "한국어 (통과, 실패)") };
            step.button = "connect";
            step.buttonLabel = page.connected != null ? request.T("Connect this sheet instead", "이 시트로 바꿔 연결") : request.T("Connect", "연결");
            if (request.action != "connect") return page;

            if (!empty && chosen["tc"].Length == 0)
            {
                page.problem = request.T("Choose the column that holds the test case number.", "TC 번호가 적힌 칸을 고르세요.");
                return page;
            }
            var connect = new Dictionary<string, string>(options) { ["type"] = Type, ["tab"] = table.name, ["lang"] = language };
            foreach (KeyValuePair<string, string> pair in chosen)
                if (pair.Value.Length > 0) connect[pair.Key + "-column"] = pair.Value;
            try
            {
                SheetSetup.Run(settings, ArgsOf("tc", connect, "--replace"), m_Providers, question => null, line => { });
            }
            catch (SheetAccessException e)
            {
                page.problem = m_Source.Explain(e, request);
                return page;
            }
            catch (Exception e) when (e is UsageException || e is IOException || e is FormatException)
            {
                page.problem = request.T("The sheet could not be connected: ", "시트를 잇지 못했습니다: ") + e.Message;
                return page;
            }
            Describe(page, request, settings);
            page.finished = true;
            page.done = request.T("Just connected. qaplay run writes each test case's latest result there, and a row in the summary.",
                "방금 연결했습니다. qaplay run을 돌리면 TC마다의 최신 결과와 요약 한 줄이 거기에 적힙니다.");
            return page;
        }

        // 아직 열어 보지 않았거나 열지 못했다: "확인" 버튼
        static ConnectPage Check(ConnectPage page, ConnectStep step, ConnectRequest request)
        {
            step.text ??= request.T("Open the sheet to see its tabs and columns.", "시트를 열어 탭과 칸을 봅니다.");
            step.button = "check";
            step.buttonLabel = request.T("Check: open the sheet", "확인: 시트 열어 보기");
            return page;
        }

        static Args ArgsOf(string command, Dictionary<string, string> options, params string[] flags)
        {
            var argv = new List<string>(flags);
            argv.Insert(0, command);
            foreach (KeyValuePair<string, string> pair in options) argv.AddRange(new[] { "--" + pair.Key, pair.Value });
            return new Args(argv.ToArray());
        }

        // 이어진 시트: 무엇에 이어졌는지 한 줄씩과 여는 곳
        void Describe(ConnectPage page, ConnectRequest request, ProjectSettings settings)
        {
            SheetConfig config;
            try
            {
                config = SheetSettings.From(settings, m_Providers);
            }
            catch (UsageException e)
            {
                page.connected = Name + " (" + e.Message + ")";
                return;
            }
            page.url = m_Source.Address(config);
            bool korean = config.Label("passed") == "통과";
            page.connected = string.Join("\n",
                Name + ": " + page.url,
                request.T("Test cases: ", "TC 표: ") + config.Tc + (config.Summary != null ? request.T("    Summary: ", "    요약 표: ") + config.Summary : ""),
                request.T("Columns: test case ", "칸: TC 번호 ") + config.Column("tc") + ", " + request.T("steps ", "내용 ") + config.Column("content")
                + ", " + request.T("expected ", "기대 결과 ") + config.Column("expected"),
                request.T("Words the tool writes: ", "도구가 적는 말: ") + (korean ? "한국어" : "English"));
        }
    }
}
