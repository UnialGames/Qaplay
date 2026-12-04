using System;
using System.Collections.Generic;
using System.IO;

namespace Qaplay.Runner
{
    /// <summary>
    /// 시트의 종류를 고르는 구조의 검사: 종류마다 준비(tc init)가 같은 길로 되는지, 종류를 하나 더 끼우면 나머지가 그대로 도는지.
    /// </summary>
    static class SheetKindsSelfTest
    {
        static void Check(bool condition, string what)
        {
            if (!condition) throw new InvalidOperationException("selftest failed: " + what);
        }

        /// <summary>검사용 종류: 표를 메모리에 둔다. 러너의 다른 코드는 이것이 무엇인지 모른 채 쓴다.</summary>
        sealed class MemoryProvider : ISheetProvider
        {
            public readonly Dictionary<string, List<List<string>>> tables = new Dictionary<string, List<List<string>>>();

            sealed class Store : SheetStore
            {
                readonly MemoryProvider m_Owner;
                readonly SheetConfig m_Config;

                public Store(MemoryProvider owner, SheetConfig config)
                {
                    m_Owner = owner;
                    m_Config = config;
                }

                string Name(string which) => which == "tc" ? m_Config.Tc : m_Config.Summary;
                public override string Where(string which) => Name(which) == null ? null : "memory:" + Name(which);

                public override List<List<string>> Read(string which) =>
                    Name(which) != null && m_Owner.tables.TryGetValue(Name(which), out List<List<string>> rows)
                        ? rows.ConvertAll(row => new List<string>(row))
                        : new List<List<string>>();

                public override void Write(string which, List<List<string>> rows) => m_Owner.tables[Name(which)] = rows.ConvertAll(row => new List<string>(row));
            }

            public string Type => "memory";
            public string Name => "In memory";

            public bool Fits(Args args) => false;

            public void Check(SheetConfig config)
            {
                if (config.Tc == null) throw new FormatException("\"tc\" is missing");
            }

            public SheetStore Open(SheetConfig config) => new Store(this, config);

            public SheetSource Locate(SetupContext context)
            {
                var source = new SheetSource();
                source.settings["note"] = "kept in memory";
                foreach (KeyValuePair<string, List<List<string>>> table in tables)
                    source.tables.Add(new SheetTable { name = table.Key, header = table.Value.Count > 0 ? new List<string>(table.Value[0]) : new List<string>() });
                return source;
            }

            public string SummaryName(string tc, string language) => tc + "-summary";
        }

        public static void Run()
        {
            string folder = Path.Combine(Path.GetTempPath(), "qaplay-selftest-" + Guid.NewGuid().ToString("N"));
            string was = Directory.GetCurrentDirectory();
            var said = new List<string>();
            try
            {
                Directory.CreateDirectory(Path.Combine(folder, "rules"));
                File.WriteAllText(Path.Combine(folder, "rules", "buy.yaml"), "tc: TC-1\n---\n- tapOn: 구매\n");
                // 사람이 프로젝트 폴더에서 명령을 치는 것처럼, 경로는 그 폴더 기준으로 준다
                Directory.SetCurrentDirectory(folder);
                SheetProviders providers = SheetProviders.Installed(Modules.None);
                var ran = new Outcome { file = "buy.yaml", rule = RuleReader.Read("tc: TC-1\n---\n- tapOn: a\n"), passed = true };

                // ---- 종류를 모르는 값은 무엇을 쓸 수 있는지와 함께 거절한다 ----
                try { providers.Get("numbers"); Check(false, "an unknown kind is refused"); }
                catch (FormatException e) { Check(e.Message == "type must be csv", "the refusal lists the kinds that exist"); }

                // ---- CSV: 팀이 쓰던 파일. 종류는 파일 이름에서 안다 ----
                File.WriteAllText("cases.csv", "ID,Area,Description,Expected result\r\nTC-1,Shop,Press buy,Gold goes down by 100\r\n");
                Check(SheetSetup.Run(new Args(new[] { "tc", "init", "--settings", "csv.json", "--file", "cases.csv", "--rules", "rules" }),
                    providers, question => null, said.Add) == 0, "a CSV sheet is set up; the kind is taken from the file name");
                SheetConfig csv = SheetSettings.Load("csv.json", providers);
                Check(csv.Type == "csv" && csv.Tc == "cases.csv" && csv.Summary == "summary.csv" && csv.Column("tc") == "ID" && csv.Column("content") == "Description"
                      && csv.Column("expected") == "Expected result" && csv.Label("passed") == "passed", "the columns of an existing CSV are found; English stays English");
                providers.Sheet(csv).Record(new List<Outcome> { ran }, "1.2", "PC");
                Check(File.ReadAllText("cases.csv").Contains("TC-1,Shop,Press buy,Gold goes down by 100,ok,passed,") && File.Exists("summary.csv"), "results are written to the CSV files");

                // ---- 연동 화면(qaplay connect csv): 파일, 열어 보기, 탭과 칸, 연결. 종류와 상관없는 단계는 코어가 그린다 ----
                {
                    IConnectFlow flow = SheetConnect.For(providers).Find(one => one.Type == "csv");
                    ConnectPage Ask(string action, params (string key, string value)[] answers)
                    {
                        var request = new ConnectRequest { action = action, settings = ProjectSettings.Load("screen.json") };
                        foreach ((string key, string value) in answers) request.answers[key] = value;
                        return flow.Next(request);
                    }
                    ConnectPage first = Ask("");
                    Check(flow.Group == "sheet" && first.steps.Count == 1 && first.steps[0].fields[0].pick == "new" && first.steps[0].fields[0].extension == "csv",
                        "the CSV screen starts by picking or making a file");
                    ConnectPage picked = Ask("", ("file", "cases.csv"));
                    Check(picked.steps.Count == 2 && picked.steps[1].button == "check" && picked.steps[1].fields.Count == 0, "with a file, the sheet is opened only when asked");
                    ConnectPage opened = Ask("check", ("file", "cases.csv"));
                    ConnectField Field(ConnectPage page, string key) => page.steps[1].fields.Find(field => field.key == key);
                    Check(opened.problem == null && Field(opened, "tcColumn").value == "ID" && Field(opened, "contentColumn").value == "Description" && Field(opened, "lang").value == "en"
                          && opened.steps[1].button == "connect", "opening shows the tab and the columns found, as tc init would find them");
                    Check(Field(Ask("check", ("file", "cases.csv"), ("tab", "cases.csv"), ("contentColumn", "")), "contentColumn").value == "", "a column chosen as none stays none");
                    Check(Ask("check", ("file", "notes.txt")).problem != null && Ask("check", ("file", "missing.csv")).problem == null,
                        "a file that is not CSV is refused on the screen; a new one is fine (it is made when connecting)");
                    ConnectPage done = Ask("connect", ("file", "new-cases.csv"), ("tab", "new-cases.csv"), ("lang", "ko"));
                    SheetConfig made = SheetSettings.Load("screen.json", providers);
                    Check(done.finished && done.problem == null && made.Tc == "new-cases.csv" && made.Label("passed") == "통과" && File.ReadAllText("new-cases.csv").StartsWith("TC 번호,내용,기대 결과"),
                        "connecting writes the sheet into the settings, and an empty file gets the column names in the chosen language");
                    ConnectPage connected = Ask("");
                    Check(connected.connected != null && connected.connected.Contains("new-cases.csv") && connected.url == Path.GetFullPath("new-cases.csv"),
                        "a connected sheet is described, with the file to open");
                }

                // ---- 물어 가며: 종류를 고르고, 파일을 적는다 ----
                var asked = new List<string>();
                string Answer(string question)
                {
                    asked.Add(question);
                    if (question.StartsWith("Which kind")) return "1";
                    if (question.StartsWith("Path of the CSV file")) return "new/tc.csv";
                    if (question.StartsWith("Language")) return "";
                    if (question.StartsWith("Folder")) return "rules";
                    throw new InvalidOperationException("unexpected question: " + question);
                }
                Check(SheetSetup.Run(new Args(new[] { "tc", "init", "--settings", "asked.json" }), providers, Answer, said.Add) == 0, "init by answering: kind, then where");
                Check(said.Contains("  1. CSV file") && !said.Exists(line => line.StartsWith("  2.")), "the kinds to choose from are the ones registered");
                Check(File.ReadAllText(Path.Combine("new", "tc.csv")).Contains("TC,Steps,Expected,Rule,Result") && SheetSettings.Load("asked.json", providers).Summary == "new/summary.csv",
                    "a new CSV gets its column names; the summary goes next to it");

                // ---- 종류를 하나 더 끼운다: 러너의 나머지 코드는 고치지 않는다 ----
                var memory = new MemoryProvider();
                memory.tables["cases"] = new List<List<string>> { new List<string> { "TC", "Steps", "Expected" }, new List<string> { "TC-1", "Press buy", "Gold -100" } };
                var extended = new SheetProviders(new CsvProvider(), memory);
                Check(SheetSetup.Run(new Args(new[] { "tc", "init", "--settings", "memory.json", "--type", "memory", "--rules", "rules" }), extended, question => null, said.Add) == 0,
                    "a kind that was plugged in is set up like the built-in ones");
                SheetConfig custom = SheetSettings.Load("memory.json", extended);
                extended.Sheet(custom).Record(new List<Outcome> { ran }, "1.2", "PC");
                Check(custom.Type == "memory" && custom.Summary == "cases-summary" && File.ReadAllText("memory.json").Contains("kept in memory")
                      && memory.tables["cases"][1][4] == "passed" && memory.tables["cases-summary"].Count == 2, "results go through the plugged-in kind");
                try { SheetSettings.Load("memory.json", providers); Check(false, "settings of a kind that is not registered are refused"); }
                catch (UsageException e) { Check(e.Message.Contains("type must be csv"), "and the refusal says which kinds there are"); }
            }
            finally
            {
                Directory.SetCurrentDirectory(was);
                Directory.Delete(folder, true);
            }
        }
    }
}
