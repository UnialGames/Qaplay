using System;
using System.Diagnostics;
using System.Net.Sockets;
using UnityEditor;

namespace Qaplay.Editor
{
    /// <summary>
    /// 대시보드: 러너(qaplay dashboard)가 띄우는 이 PC의 작은 웹 서버. 이 에디터가 띄운 것을 기억하고(스크립트를 다시 읽어도), 에디터를 닫으면 함께 멈춘다.
    /// </summary>
    public static class DashboardProcess
    {
        const string Pid = "qaplay.dashboard.pid";

        [InitializeOnLoadMethod]
        static void StopOnQuit() => EditorApplication.quitting += Stop;

        /// <summary>이 에디터가 띄운 대시보드. 없거나 끝났으면 null.</summary>
        public static Process Started()
        {
            int pid = SessionState.GetInt(Pid, 0);
            if (pid == 0) return null;
            try
            {
                Process process = Process.GetProcessById(pid);
                return process.HasExited || !process.ProcessName.StartsWith("qaplay", StringComparison.OrdinalIgnoreCase) ? null : process;
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
            {
                return null;
            }
        }

        public static void Stop()
        {
            try { Started()?.Kill(); }
            catch (InvalidOperationException) { }
            SessionState.EraseInt(Pid);
        }

        /// <summary>그 포트에 무엇이 답하는지.</summary>
        public static bool Answers(int port)
        {
            try
            {
                using var client = new TcpClient();
                return client.ConnectAsync("127.0.0.1", port).Wait(300) && client.Connected;
            }
            catch (Exception e) when (e is SocketException || e is AggregateException)
            {
                return false;
            }
        }

        public enum Outcome { Answering, CouldNotStart, StoppedAtOnce, TimedOut }

        /// <summary>그 포트에 대시보드가 답하게 한다: 이미 답하면 그대로, 아니면 러너를 띄우고 답할 때까지(8초) 기다린다. CouldNotStart면 problem에 까닭이 있다.</summary>
        public static Outcome Ensure(string runner, string folder, int port, out string problem)
        {
            problem = null;
            if (Answers(port)) return Outcome.Answering;
            var start = new ProcessStartInfo(runner, "dashboard") { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true };
            try
            {
                SessionState.SetInt(Pid, Process.Start(start).Id);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException)
            {
                problem = e.Message;
                return Outcome.CouldNotStart;
            }
            var waited = Stopwatch.StartNew();
            while (waited.ElapsedMilliseconds < 8000)
            {
                if (Answers(port)) return Outcome.Answering;
                if (Started() == null) return Outcome.StoppedAtOnce;
                System.Threading.Thread.Sleep(200);
            }
            // ponytail: 8초 안에 답하지 않아도 브라우저는 연다(전처럼). 느린 PC면 새로고침으로 된다
            return Outcome.TimedOut;
        }
    }
}
