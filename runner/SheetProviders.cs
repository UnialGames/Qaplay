using System;
using System.Collections.Generic;
using System.IO;

namespace Qaplay.Runner
{

    /// <summary>
    /// 쓸 수 있는 시트의 종류들. 프로그램이 시작할 때 한 번 만들어(조립) 필요한 곳에 넘겨준다.
    /// 종류를 고르는 조건문은 여기에만 있다: 설정의 type으로 전략을 찾는다.
    /// </summary>
    sealed class SheetProviders
    {
        readonly List<ISheetProvider> m_All;
        readonly string m_ModulesFolder;

        public SheetProviders(params ISheetProvider[] providers) : this(null, providers)
        {
        }

        SheetProviders(string modulesFolder, IEnumerable<ISheetProvider> providers)
        {
            m_ModulesFolder = modulesFolder;
            m_All = new List<ISheetProvider>(providers);
        }

        /// <summary>코어에 든 CSV와, 설치된 모듈이 더하는 종류들(Excel 모듈의 xlsx, Google 모듈의 google).</summary>
        public static SheetProviders Installed(Modules modules)
        {
            var all = new List<ISheetProvider> { new CsvProvider() };
            all.AddRange(modules.Create<ISheetProvider>());
            return new SheetProviders(modules.Folder, all);
        }

        public IReadOnlyList<ISheetProvider> All => m_All;

        public ISheetProvider Get(string type)
        {
            ISheetProvider found = m_All.Find(provider => provider.Type == type);
            if (found != null) return found;
            List<string> names = m_All.ConvertAll(provider => provider.Type);
            string last = names[names.Count - 1];
            names.RemoveAt(names.Count - 1);
            throw new FormatException("type must be " + (names.Count == 0 ? last : string.Join(", ", names) + " or " + last)
                                      + (m_ModulesFolder == null ? "" : " (other kinds come as modules in " + m_ModulesFolder + ": see qaplay modules)"));
        }

        /// <summary>설정에 적힌 종류의 시트를 열어 TC 표를 다루는 것을 만든다.</summary>
        public TcSheet Sheet(SheetConfig config) => new TcSheet(config, Get(config.Type).Open(config));
    }

    /// <summary>CSV 파일: TC 표 파일 하나, 요약 표 파일 하나.</summary>
    sealed class CsvProvider : ISheetProvider, ISheetConnectSource
    {
        public string Type => "csv";
        public string Name => "CSV file";

        public bool Fits(Args args) => args.Get("file", null) is string file && file.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);

        public void Check(SheetConfig config)
        {
            if (config.Tc == null) throw new FormatException("\"tc\" is missing: the CSV file with the test cases");
        }

        public SheetStore Open(SheetConfig config) => new CsvSheet(config);

        public SheetSource Locate(SetupContext context)
        {
            string path = context.Need("file", "FILE.csv", "Path of the CSV file with the test cases (it is created if it does not exist)");
            if (!path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) throw new UsageException("a CSV sheet is a .csv file: " + path);
            var source = new SheetSource();
            var table = new SheetTable { name = context.Stored(path) };
            if (File.Exists(path))
            {
                List<List<string>> rows = Csv.Parse(File.ReadAllText(path));
                if (rows.Count > 0) table.header = rows[0];
            }
            source.tables.Add(table);
            return source;
        }

        public Dictionary<string, string> Source(ConnectPage page, ConnectRequest request) =>
            SheetFileStep.Add(page, request, "csv", request.T("1. CSV file", "1. CSV 파일"),
                request.T("A plain text file. The summary goes to summary.csv next to it. It works with any spreadsheet program and with Git.",
                    "글자로 된 파일입니다. 요약은 그 옆의 summary.csv에 쌓입니다. 어떤 표 프로그램으로도 열리고 Git으로 관리하기 좋습니다."));

        public string Explain(SheetAccessException failure, ConnectRequest request) => request.T("The file could not be opened: ", "파일을 열지 못했습니다: ") + failure.Message;

        public string Address(SheetConfig config) => Path.GetFullPath(Path.Combine(config.Folder, config.Tc));

        // 요약은 TC 파일 옆의 summary.csv다
        public string SummaryName(string tc, string language)
        {
            int slash = tc.LastIndexOf('/');
            return (slash < 0 ? "" : tc.Substring(0, slash + 1)) + "summary.csv";
        }
    }
}
