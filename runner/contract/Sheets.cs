using System;
using System.Collections.Generic;
using System.IO;

namespace Qaplay.Runner
{
    /// <summary>
    /// 시트의 종류 하나(전략). 그 종류의 시트를 어떻게 읽고 쓰는지와, 처음 이을 때 무엇을 받아야 하는지를 안다.
    /// TC 표를 다루는 쪽(TcSheet)과 준비 명령(SheetSetup)은 종류를 모른다. 새 종류는 이것을 하나 더 만들어 SheetProviders에 넣으면 된다.
    /// </summary>
    public interface ISheetProvider
    {
        /// <summary>설정 파일의 type에 적는 이름.</summary>
        string Type { get; }
        /// <summary>사람에게 보여 주는 이름.</summary>
        string Name { get; }
        /// <summary>이 종류가 받는 옵션 가운데 코어가 모르는 것의 이름(Google의 spreadsheet 등).</summary>
        string[] Options => Array.Empty<string>();
        /// <summary>준비 명령에 --type 없이 준 옵션이 이 종류의 것으로 보이는지(파일의 확장자, 시트의 주소).</summary>
        bool Fits(Args args);
        /// <summary>설정이 이 종류에 맞는지. 모자라면 FormatException.</summary>
        void Check(SheetConfig config);
        /// <summary>표를 읽고 쓰는 곳.</summary>
        SheetStore Open(SheetConfig config);
        /// <summary>
        /// 준비: 이 종류의 시트가 어디에 있는지를 받아(옵션이나 물음으로) 닿는지 확인하고, 설정에 적을 값과 그 안의 표들을 돌려준다.
        /// 아무것도 만들거나 고치지 않는다(Google 키를 그 PC에 넣어 두는 것은 예외다).
        /// </summary>
        SheetSource Locate(SetupContext context);
        /// <summary>요약 표의 이름. TC 표의 이름과 고른 언어(en, ko)에서 정한다.</summary>
        string SummaryName(string tc, string language);
    }

    /// <summary>
    /// 시트의 종류가 에디터의 연동 화면(qaplay connect TYPE)에서 "시트가 어디에 있는지"를 받는 단계들.
    /// 그다음(시트를 열어 보고, 탭과 칸을 고르고, 잇는 것)은 코어가 종류와 상관없이 한다. 이것을 구현한 종류만 화면에서 이을 수 있다.
    /// </summary>
    public interface ISheetConnectSource
    {
        /// <summary>단계를 page에 더한다. 다 받았으면 Locate에 줄 옵션(file, spreadsheet 등)을, 아직이면 null을 돌려준다.</summary>
        Dictionary<string, string> Source(ConnectPage page, ConnectRequest request);
        /// <summary>시트에 닿지 못했을 때 사람에게 보일 말: 무엇이 안 되고 무엇을 하면 되는지.</summary>
        string Explain(SheetAccessException failure, ConnectRequest request);
        /// <summary>이어진 시트를 여는 곳: 웹 주소나 파일의 전체 경로.</summary>
        string Address(SheetConfig config);
    }

    /// <summary>파일로 된 시트(CSV, Excel)가 함께 쓰는 단계: 파일 하나를 고르거나 새로 만든다.</summary>
    public static class SheetFileStep
    {
        public static Dictionary<string, string> Add(ConnectPage page, ConnectRequest request, string extension, string title, string about)
        {
            ConnectStep step = page.Step(title);
            step.text = about + " " + request.T("Pick the file your team already uses, or make a new one (it is created with the column names when you connect). "
                                                 + "Keep it where the whole team can reach it: in the project (shared through Git) or on a shared drive.",
                "팀이 쓰던 파일을 고르거나 새로 만듭니다(새 파일은 연결할 때 칸 이름과 함께 만들어집니다). 팀이 함께 볼 수 있는 곳에 둡니다: 프로젝트 안(Git으로 공유)이나 공유 드라이브.");
            ConnectField field = step.Field("file", request.T("File", "파일"), request.Answer("file") ?? "");
            field.ask = true;
            field.pick = "new";
            field.extension = extension;
            string file = request.Answer("file");
            return file == null ? null : new Dictionary<string, string> { ["file"] = file };
        }
    }

    /// <summary>표 하나: 탭이나 파일. header는 첫 줄의 칸 이름이고, 비어 있으면 빈 표다.</summary>
    public sealed class SheetTable
    {
        public string name;
        public List<string> header = new List<string>();
    }

    /// <summary>준비 과정에서 찾아낸 시트.</summary>
    public sealed class SheetSource
    {
        /// <summary>설정 파일에 그대로 들어갈 값(type, tc, summary는 뺀 것: file, spreadsheet 등).</summary>
        public readonly Dictionary<string, object> settings = new Dictionary<string, object>();
        public readonly List<SheetTable> tables = new List<SheetTable>();
        /// <summary>시트를 공유해 줘야 하는 계정(Google의 서비스 계정 메일). 없는 종류는 null.</summary>
        public string account;
    }

    /// <summary>시트에 닿지 못했다. 까닭(message)과 사람이 할 일(Hint)을 함께 알린다.</summary>
    public sealed class SheetAccessException : IOException
    {
        public readonly int Status;
        public readonly string Hint, Account;
        /// <summary>할 일의 종류(종류마다 정한다. Google: not_found, api_disabled, not_shared). 화면은 이것으로 안내를 고른다. 없으면 null.</summary>
        public readonly string Problem;

        public SheetAccessException(int status, string message, string hint, string account, string problem = null) : base(message + " (" + hint + ")")
        {
            Status = status;
            Hint = hint;
            Account = account;
            Problem = problem;
        }
    }

    /// <summary>준비 과정이 값을 얻는 길: 옵션으로 왔으면 그것, 아니면 사람에게 묻는다.</summary>
    public sealed class SetupContext
    {
        public readonly Args args;
        /// <summary>물음을 보여 주고 답 한 줄을 받는다. 답할 사람이 없으면 null.</summary>
        public readonly Func<string, string> ask;
        public readonly Action<string> say;
        /// <summary>설정 파일이 놓일 폴더. 설정에 적는 경로는 이 폴더 기준이다.</summary>
        public readonly string folder;

        public SetupContext(Args args, Func<string, string> ask, Action<string> say, string folder)
        {
            this.args = args;
            this.ask = ask;
            this.say = say;
            this.folder = folder;
        }

        /// <summary>옵션의 값, 없으면 물어서 받은 값. 둘 다 없으면 어떤 옵션이 모자란지 알린다.</summary>
        public string Need(string option, string hint, string question)
        {
            string value = args.Get(option, null) ?? ask(question);
            if (value == null) throw new UsageException("nobody is here to answer: give --" + option + " " + hint);
            return value.Trim().Trim('"');
        }

        /// <summary>설정 파일에 적을 모습: 설정 파일의 폴더 안이면 그 폴더 기준의 경로, 밖이면 전체 경로.</summary>
        public string Stored(string path)
        {
            string full = Path.GetFullPath(path), relative = Path.GetRelativePath(folder, full);
            return (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? full : relative).Replace('\\', '/');
        }
    }

    /// <summary>
    /// 시트 설정: 프로젝트 설정 파일(qaplay.json)의 sheet 부분. 어디에 있는 어떤 시트인지, 칸 이름과 적을 말을 팀의 양식에 맞춰 정한다.
    /// 경로는 설정 파일이 있는 폴더 기준이다. 규칙 폴더는 프로젝트 설정의 것(rules)을 함께 쓴다.
    /// </summary>
    public sealed class SheetConfig
    {
        /// <summary>
        /// Type은 시트의 종류(csv, 모듈이 더하는 xlsx와 google). Tc와 Summary는 TC 표와 요약 표: csv에서는 파일이고, 다른 종류에서는 그 안의 탭 이름이다.
        /// </summary>
        public string Folder, Type, Tc, Summary;
        /// <summary>설정의 sheet 부분 그대로. 종류마다의 값(xlsx의 file, google의 spreadsheet와 credentials)은 그 종류가 Value로 읽는다.</summary>
        public Dictionary<string, object> Values = new Dictionary<string, object>();
        public readonly List<string> Rules = new List<string>();

        /// <summary>종류마다의 값 하나. 없으면 null. 글자가 아니면 InvalidCastException(설정을 읽는 곳이 알린다).</summary>
        public string Value(string key) => Values.TryGetValue(key, out object value) ? (string)value : null;

        // 칸 이름. 설정의 columns로 바꾼다. 앞의 아홉은 TC 표, 뒤의 여덟은 요약 표다
        readonly Dictionary<string, string> m_Columns = new Dictionary<string, string>
        {
            ["tc"] = "TC", ["content"] = "Steps", ["expected"] = "Expected",
            ["rule"] = "Rule", ["result"] = "Result", ["run"] = "Last run", ["bugs"] = "Bugs", ["report"] = "Report", ["basis"] = "Rule basis",
            ["build"] = "Build", ["time"] = "Time", ["device"] = "Device",
            ["total"] = "Total", ["passed"] = "Passed", ["failed"] = "Failed", ["flaky"] = "Flaky", ["rate"] = "Pass rate",
        };

        // 칸에 적는 말. 설정의 labels로 바꾼다
        readonly Dictionary<string, string> m_Labels = new Dictionary<string, string>
        {
            ["passed"] = "passed", ["failed"] = "failed", ["flaky"] = "flaky", ["notRun"] = "not run",
            ["ruleOk"] = "ok", ["ruleMissing"] = "missing", ["ruleOutdated"] = "outdated",
        };

        public string Column(string key) => m_Columns[key];
        public string Label(string key) => m_Labels[key];

        /// <summary>
        /// 시트 설정을 읽는다. folder는 설정 안의 경로가 기준으로 삼는 폴더이고, rules는 규칙 폴더들(그 폴더 기준)이다.
        /// 그 종류에 맞는 설정인지는 보지 않는다(코어가 그 종류에게 묻는다). 틀렸으면 FormatException.
        /// </summary>
        public static SheetConfig Read(Dictionary<string, object> json, string folder, IEnumerable<string> rules)
        {
            var config = new SheetConfig
            {
                Folder = folder,
                Type = json.TryGetValue("type", out object type) ? (string)type : "csv",
                Tc = json.TryGetValue("tc", out object tc) ? (string)tc : null,
                Summary = json.TryGetValue("summary", out object summary) ? (string)summary : null,
                Values = json,
            };
            if (json.ContainsKey("rules")) throw new FormatException("\"rules\" belongs at the top of the settings, not in \"sheet\"");
            config.Rules.AddRange(rules);
            Override(config.m_Columns, json, "columns");
            Override(config.m_Labels, json, "labels");
            return config;
        }

        static void Override(Dictionary<string, string> target, Dictionary<string, object> json, string field)
        {
            if (!json.TryGetValue(field, out object value)) return;
            foreach (KeyValuePair<string, object> pair in (Dictionary<string, object>)value)
            {
                // 모르는 이름을 조용히 넘기면 오타 난 설정이 적용되지 않은 채로 돈다
                if (!target.ContainsKey(pair.Key)) throw new FormatException("unknown name in " + field + ": " + pair.Key);
                target[pair.Key] = (string)pair.Value;
            }
        }

        public string PathOf(string relative) => Path.GetFullPath(Path.Combine(Folder, relative));
    }

    /// <summary>
    /// 표를 읽고 쓰는 곳. 표는 줄의 목록이고 줄은 칸(글자)의 목록이다. 첫 줄이 칸 이름이다.
    /// 어떤 종류의 시트인지는 그 종류(ISheetProvider)가 알고, 여기를 쓰는 쪽은 모른다.
    /// </summary>
    public abstract class SheetStore
    {
        /// <summary>which: "tc" 또는 "summary". 아직 없는 표는 빈 목록.</summary>
        public abstract List<List<string>> Read(string which);
        public abstract void Write(string which, List<List<string>> rows);
        /// <summary>사람에게 보여 줄 그 표의 위치.</summary>
        public abstract string Where(string which);
    }
}
