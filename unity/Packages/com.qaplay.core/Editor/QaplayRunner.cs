using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Qaplay.Editor
{
    /// <summary>
    /// 에디터에서 러너(qaplay 명령)를 찾아 부른다. 시트와 Google에 닿는 일은 러너가 하고, 에디터의 창은 그 결과를 보여 준다.
    /// 같은 일을 두 벌로 만들지 않으려는 것이다.
    /// </summary>
    public static class QaplayRunner
    {
        const string PrefKey = "qaplay.runner";

        public sealed class Result
        {
            public int code;
            /// <summary>표준 출력(--json이면 JSON 하나)과 표준 오류(사람이 읽는 줄).</summary>
            public string output = "", error = "";
            /// <summary>표준 출력이 JSON 객체였으면 그것. 아니면 null.</summary>
            public Dictionary<string, object> json;
        }

        static string FileName => Application.platform == RuntimePlatform.WindowsEditor ? "qaplay.exe" : "qaplay";

        /// <summary>사람이 직접 고른 러너의 경로. 비어 있으면 Find가 찾는다.</summary>
        public static string Chosen
        {
            get => EditorPrefs.GetString(PrefKey, "");
            set => EditorPrefs.SetString(PrefKey, value ?? "");
        }

        /// <summary>
        /// 러너를 찾는다. 찾는 순서: 직접 고른 경로, 환경 변수 QAPLAY_RUNNER, 이 프로젝트의 위쪽 폴더들에 있는 runner 빌드 결과
        /// (qaplay 저장소 안에서 쓰는 경우), 설정 화면의 "설치"로 받아 둔 이 패키지 버전의 러너(QaplayRunnerInstall), PATH. 없으면 null.
        /// </summary>
        public static string Find()
        {
            foreach (string candidate in new[] { Chosen, Environment.GetEnvironmentVariable("QAPLAY_RUNNER") })
                if (!string.IsNullOrEmpty(candidate) && File.Exists(candidate)) return candidate;

            DirectoryInfo folder = Directory.GetParent(Application.dataPath);
            for (int up = 0; up < 4 && folder != null; up++, folder = folder.Parent)
                foreach (string build in new[] { "Release", "Debug" })
                {
                    string candidate = Path.Combine(folder.FullName, "runner", "bin", build, "net10.0", FileName);
                    if (File.Exists(candidate)) return candidate;
                }

            string installed = QaplayRunnerInstall.Installed;
            if (installed != null) return installed;

            foreach (string place in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                if (place.Trim().Length == 0) continue;
                try
                {
                    string candidate = Path.Combine(place.Trim(), FileName);
                    if (File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException)
                {
                    // PATH에 경로로 쓸 수 없는 글자가 든 항목
                }
            }
            return null;
        }

        // 명령줄의 인자 하나. 빈칸이나 따옴표가 있으면 따옴표로 싼다(Windows의 규칙: 따옴표 앞의 역슬래시는 두 배로)
        static string Quote(string argument)
        {
            if (argument.Length > 0 && argument.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return argument;
            var quoted = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in argument)
            {
                if (c == '\\') slashes++;
                else
                {
                    if (c == '"') quoted.Append('\\', slashes + 1);
                    slashes = 0;
                }
                quoted.Append(c);
            }
            return quoted.Append('\\', slashes).Append('"').ToString();
        }

        /// <summary>인자들을 명령줄 한 줄로(빈칸이나 따옴표가 있는 인자는 따옴표로 싼다).</summary>
        public static string CommandLine(string[] arguments) => string.Join(" ", Array.ConvertAll(arguments, Quote));

        static readonly Dictionary<string, string> s_Versions = new Dictionary<string, string>();

        /// <summary>그 러너의 버전(qaplay version). 알 수 없으면 null. 파일이 바뀌지 않았으면 다시 묻지 않는다.</summary>
        public static string VersionOf(string runner)
        {
            if (runner == null || !File.Exists(runner)) return null;
            string key = runner + "|" + File.GetLastWriteTimeUtc(runner).Ticks;
            if (s_Versions.TryGetValue(key, out string known)) return known;
            var start = new ProcessStartInfo(runner, "version") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            string version = null;
            try
            {
                using (Process process = Process.Start(start))
                {
                    string output = process.StandardOutput.ReadToEnd().Trim();
                    if (process.WaitForExit(10000) && process.ExitCode == 0 && output.Length > 0 && output.Length < 40) version = output;
                }
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is IOException || e is InvalidOperationException)
            {
                // 버전을 모른다
            }
            return s_Versions[key] = version;
        }

        /// <summary>러너가 이 패키지보다 옛 버전이면 true. 모르면 false(알리지 않는다).</summary>
        public static bool Older(string version) =>
            version != null && System.Version.TryParse(version.Split('-')[0], out System.Version have)
                            && System.Version.TryParse(QaplayRunnerInstall.Version.Split('-')[0], out System.Version want) && have < want;

        static readonly System.Collections.Concurrent.ConcurrentQueue<Action> s_Finished = new System.Collections.Concurrent.ConcurrentQueue<Action>();

        [InitializeOnLoadMethod]
        static void DeliverFinished() => EditorApplication.update += () =>
        {
            while (s_Finished.TryDequeue(out Action finished)) finished();
        };

        /// <summary>
        /// 러너를 뒤에서 실행하고, 끝나면 에디터의 메인 스레드에서 done을 부른다. 게임(Play)에 닿는 명령은 이것으로 부른다:
        /// 게임의 에이전트도 에디터의 메인 스레드에서 답하므로, Run으로 기다리면 둘이 서로를 기다린다.
        /// </summary>
        public static void RunLater(string workingFolder, Action<Result> done, params string[] arguments) =>
            System.Threading.Tasks.Task.Run(() =>
            {
                Result result = Run(workingFolder, arguments);
                s_Finished.Enqueue(() => done(result));
            });

        /// <summary>러너를 실행하고 끝날 때까지 기다린다(최대 60초). 러너가 없으면 code가 -1이다.</summary>
        public static Result Run(string workingFolder, params string[] arguments) => RunWithInput(workingFolder, null, arguments);

        /// <summary>표준 입력으로 글 한 줄을 넘기며 실행한다. 비밀(API 토큰)은 이렇게 넘긴다: 명령줄은 다른 프로그램이 볼 수 있다.</summary>
        public static Result RunWithInput(string workingFolder, string input, params string[] arguments)
        {
            var result = new Result();
            string runner = Find();
            if (runner == null)
            {
                result.code = -1;
                result.error = "the qaplay runner was not found";
                return result;
            }
            var start = new ProcessStartInfo(runner)
            {
                Arguments = string.Join(" ", Array.ConvertAll(arguments, Quote)),
                WorkingDirectory = workingFolder,
                UseShellExecute = false, CreateNoWindow = true,
                // 입력을 닫아 둔다: 러너가 무엇을 물으려 해도 기다리지 않고 "답할 사람이 없다"로 끝난다
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false),
            };
            try
            {
                using (Process process = Process.Start(start))
                {
                    var output = new StringBuilder();
                    var error = new StringBuilder();
                    // 출력의 끝(Data가 null)이 오면 알린다. 프로세스가 끝났어도 남은 줄이 아직 오는 중일 수 있다
                    using var outputEnded = new System.Threading.ManualResetEventSlim();
                    using var errorEnded = new System.Threading.ManualResetEventSlim();
                    process.OutputDataReceived += (sender, line) =>
                    {
                        if (line.Data == null) outputEnded.Set();
                        else lock (output) output.AppendLine(line.Data);
                    };
                    process.ErrorDataReceived += (sender, line) =>
                    {
                        if (line.Data == null) errorEnded.Set();
                        else lock (error) error.AppendLine(line.Data);
                    };
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    if (input != null) process.StandardInput.WriteLine(input);
                    process.StandardInput.Close();
                    // 기다리는 시간에 늘 끝이 있다. 러너가 띄운 다른 프로그램이 출력 통로를 쥐고 있어도 에디터가 멈추지 않는다
                    if (!process.WaitForExit(60000))
                    {
                        process.Kill();
                        result.code = -1;
                        result.error = "the runner did not finish in 60 seconds";
                        return result;
                    }
                    // 남은 출력을 받는다. 러너가 띄운 다른 프로그램이 출력 통로를 쥐고 있으면 끝이 오지 않으니 2초까지만 기다린다
                    outputEnded.Wait(2000);
                    errorEnded.Wait(2000);
                    result.code = process.ExitCode;
                    lock (output) result.output = output.ToString().Trim();
                    lock (error) result.error = error.ToString().Trim();
                }
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is IOException || e is InvalidOperationException)
            {
                result.code = -1;
                result.error = "could not start " + runner + ": " + e.Message;
                return result;
            }
            if (result.output.StartsWith("{"))
            {
                try
                {
                    result.json = Json.Parse(result.output) as Dictionary<string, object>;
                }
                catch (FormatException)
                {
                    // JSON이 아닌 출력
                }
            }
            return result;
        }
    }
}
