using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;

namespace Qaplay.Editor
{
    /// <summary>
    /// 러너로 규칙을 실행하는 프로세스 하나. 화면이 없다: 실행 창과 테스트가 함께 쓴다.
    /// QaplayRunner.Run과 달리 기한 없이 돌고, 사람이 읽는 줄을 오는 대로 받고, 멈출 수 있다.
    /// 멈추기는 러너의 표준 입력에 "stop"을 보낸다(러너가 돌던 규칙을 그만두고 끝난 것까지의 결과를 남긴다).
    /// 그래도 끝나지 않으면 StopGraceSeconds 뒤에 프로세스를 끝낸다.
    /// </summary>
    public sealed class RunProcess
    {
        /// <summary>실행 중인 러너의 프로세스 번호를 적어 두는 곳. 스크립트를 다시 읽어 이 객체를 잃어도 멈출 수 있게 한다(대시보드와 같은 방법).</summary>
        public const string PidKey = "qaplay.run.pid";

        /// <summary>지금 에디터에서 도는 실행. 없으면 null. 한 번에 하나만 돈다.</summary>
        public static RunProcess Current { get; private set; }

        /// <summary>사람이 읽는 줄(러너의 표준 오류). 받은 차례대로.</summary>
        public readonly List<string> Lines = new List<string>();
        /// <summary>끝났을 때 러너가 낸 JSON(--json의 결과). 없으면 null.</summary>
        public Dictionary<string, object> Result { get; private set; }
        /// <summary>종료 코드. 아직 돌면 null. 러너를 띄우지 못했으면 -1.</summary>
        public int? ExitCode { get; private set; }
        public bool Running => ExitCode == null;
        /// <summary>멈추라고 했는지.</summary>
        public bool Stopping { get; private set; }
        /// <summary>멈추라고 한 뒤 이만큼 지나도 끝나지 않으면 프로세스를 끝낸다.</summary>
        public double StopGraceSeconds = 15;

        /// <summary>줄이 오거나 끝났을 때. 에디터의 메인 스레드에서 부른다(Pump 안에서).</summary>
        public event Action Changed;

        readonly Process m_Process;
        readonly ConcurrentQueue<string> m_Incoming = new ConcurrentQueue<string>();
        readonly StringBuilder m_Stdout = new StringBuilder();
        // 출력과 오류 통로의 끝이 왔다(Data가 null). 프로세스가 끝났어도 남은 줄이 아직 오는 중일 수 있다
        readonly System.Threading.ManualResetEventSlim m_StdoutEnded = new System.Threading.ManualResetEventSlim(), m_StderrEnded = new System.Threading.ManualResetEventSlim();
        DateTime m_StopAt;
        bool m_Locked;

        RunProcess(Process process) => m_Process = process;

        /// <summary>
        /// 러너를 띄운다. arguments 앞에 run이 오고 뒤에 --json과 --stop-on-input이 붙는다.
        /// runner가 null이면 찾는다(QaplayRunner.Find). 띄우지 못하면 ExitCode가 -1이고 Lines에 까닭이 있다.
        /// </summary>
        public static RunProcess Start(string runner, string workingFolder, params string[] arguments)
        {
            if (Current != null && Current.Running) throw new InvalidOperationException("a run is already going");
            runner ??= QaplayRunner.Find();
            var all = new List<string> { "run" };
            all.AddRange(arguments);
            all.Add("--json");
            all.Add("--stop-on-input");
            var start = new ProcessStartInfo(runner ?? "qaplay")
            {
                Arguments = QaplayRunner.CommandLine(all.ToArray()),
                WorkingDirectory = workingFolder,
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            var run = new RunProcess(new Process { StartInfo = start, EnableRaisingEvents = true });
            Current = run;
            if (runner == null)
            {
                run.Fail("the qaplay runner was not found");
                return run;
            }
            try
            {
                run.m_Process.OutputDataReceived += (_, line) =>
                {
                    if (line.Data == null) run.m_StdoutEnded.Set();
                    else lock (run.m_Stdout) run.m_Stdout.AppendLine(line.Data);
                };
                run.m_Process.ErrorDataReceived += (_, line) =>
                {
                    if (line.Data == null) run.m_StderrEnded.Set();
                    else run.m_Incoming.Enqueue(line.Data);
                };
                run.m_Process.Start();
                run.m_Process.BeginOutputReadLine();
                run.m_Process.BeginErrorReadLine();
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is IOException || e is InvalidOperationException)
            {
                run.Fail("could not start " + runner + ": " + e.Message);
                return run;
            }
            SessionState.SetInt(PidKey, run.m_Process.Id);
            // 도는 동안 스크립트를 다시 읽지 않는다: 다시 읽으면 이 객체와 출력 통로를 잃는다
            EditorApplication.LockReloadAssemblies();
            run.m_Locked = true;
            EditorApplication.update += run.Pump;
            return run;
        }

        void Fail(string why)
        {
            Lines.Add("qaplay: " + why);
            ExitCode = -1;
        }

        /// <summary>멈춘다: 돌던 규칙을 그만두고 끝난 것까지의 결과를 남기라고 러너에 알린다.</summary>
        public void Stop()
        {
            if (!Running || Stopping) return;
            Stopping = true;
            m_StopAt = DateTime.UtcNow.AddSeconds(StopGraceSeconds);
            try
            {
                m_Process.StandardInput.WriteLine("stop");
                m_Process.StandardInput.Flush();
            }
            catch (Exception e) when (e is IOException || e is InvalidOperationException)
            {
                // 러너가 이미 끝나는 중이다
            }
        }

        /// <summary>받은 줄을 넘기고 끝났는지 본다. 에디터가 프레임마다 부른다(테스트는 직접 부른다).</summary>
        public void Pump()
        {
            bool changed = false;
            while (m_Incoming.TryDequeue(out string line))
            {
                Lines.Add(line);
                changed = true;
            }
            if (Running && Stopping && DateTime.UtcNow > m_StopAt && !m_Process.HasExited)
            {
                try { m_Process.Kill(); }
                catch (InvalidOperationException) { }
                Lines.Add("qaplay: the runner did not stop in " + StopGraceSeconds + " seconds and was ended");
                changed = true;
            }
            if (Running && m_Process.HasExited)
            {
                // 남은 출력을 받는다. 러너가 띄운 다른 프로그램이 출력 통로를 쥐고 있으면 끝이 오지 않으니 3초까지만 기다린다
                m_StdoutEnded.Wait(3000);
                m_StderrEnded.Wait(3000);
                while (m_Incoming.TryDequeue(out string line)) Lines.Add(line);
                string output;
                lock (m_Stdout) output = m_Stdout.ToString().Trim();
                if (output.StartsWith("{"))
                {
                    try { Result = Json.Parse(output) as Dictionary<string, object>; }
                    catch (FormatException) { }
                }
                ExitCode = m_Process.ExitCode;
                Finish();
                changed = true;
            }
            if (changed) Changed?.Invoke();
        }

        void Finish()
        {
            EditorApplication.update -= Pump;
            SessionState.EraseInt(PidKey);
            if (m_Locked)
            {
                m_Locked = false;
                EditorApplication.UnlockReloadAssemblies();
            }
            m_Process.Dispose();
        }

        /// <summary>
        /// 스크립트를 다시 읽기 전에 그때 돌던 실행을 놓아준다(잠금을 풀고). 프로세스 번호는 남겨 두어, 다시 읽은 뒤에도 끌 수 있게 한다.
        /// 잠가도 다시 읽는 일(Play로 들어갈 때 등)이 있어 둔다.
        /// </summary>
        [InitializeOnLoadMethod]
        static void ReleaseBeforeReload() => AssemblyReloadEvents.beforeAssemblyReload += () =>
        {
            if (Current == null || !Current.Running || !Current.m_Locked) return;
            Current.m_Locked = false;
            EditorApplication.UnlockReloadAssemblies();
        };

        /// <summary>스크립트를 다시 읽기 전에 시작해 아직 도는 러너(진행은 볼 수 없다). 없으면 null.</summary>
        public static Process Orphan
        {
            get
            {
                if (Current != null) return null;
                int pid = SessionState.GetInt(PidKey, 0);
                if (pid == 0) return null;
                try
                {
                    Process process = Process.GetProcessById(pid);
                    if (!process.HasExited && process.ProcessName.StartsWith("qaplay", StringComparison.OrdinalIgnoreCase)) return process;
                }
                catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
                {
                    // 이미 끝났다
                }
                SessionState.EraseInt(PidKey);
                return null;
            }
        }
    }
}
