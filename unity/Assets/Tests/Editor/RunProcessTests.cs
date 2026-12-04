using System;
using System.IO;
using System.Threading;
using NUnit.Framework;
using Qaplay.Editor;
using UnityEngine;

namespace Qaplay.EditorTests
{
    /// <summary>실행 창이 쓰는 RunProcess와 실행 스크립트. 러너 대신 같은 약속(표준 오류에 진행, 표준 출력에 JSON, 표준 입력의 stop)을 지키는 가짜 .cmd를 띄운다.</summary>
    public class RunProcessTests
    {
        string m_Folder;

        [SetUp]
        public void SetUp()
        {
            if (Application.platform != RuntimePlatform.WindowsEditor) Assert.Ignore("the fake runner is a .cmd file");
            m_Folder = Path.Combine(Path.GetTempPath(), "qaplay-run-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(m_Folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Folder != null && Directory.Exists(m_Folder))
            {
                try { Directory.Delete(m_Folder, true); }
                catch (IOException) { } // 끝낸 가짜 러너의 자식이 아직 쥐고 있으면 남긴다
            }
        }

        string FakeRunner(string body)
        {
            string file = Path.Combine(m_Folder, "fake.cmd");
            File.WriteAllText(file, "@echo off\r\n" + body.Replace("\n", "\r\n"));
            return file;
        }

        static void WaitEnd(RunProcess run, double seconds)
        {
            DateTime until = DateTime.UtcNow.AddSeconds(seconds);
            while (run.Running && DateTime.UtcNow < until)
            {
                run.Pump();
                Thread.Sleep(50);
            }
            Assert.IsFalse(run.Running, "the run did not end in " + seconds + " seconds");
        }

        [Test]
        public void Run_ShowsTheLinesAndReadsTheResult()
        {
            string runner = FakeRunner("echo PASS  a.yaml 1>&2\necho {\"passed\": 1, \"rules\": [{\"name\": \"a\"}]}\nexit /b 0\n");
            RunProcess run = RunProcess.Start(runner, m_Folder, "rules");
            WaitEnd(run, 10);
            Assert.AreEqual(0, run.ExitCode);
            CollectionAssert.Contains(run.Lines, "PASS  a.yaml");
            Assert.IsNotNull(run.Result);
            Assert.AreEqual(1.0, Convert.ToDouble(run.Result["passed"]));
        }

        [Test]
        public void Stop_TellsTheRunnerAndItEndsWithWhatFinished()
        {
            // 가짜 러너는 표준 입력의 한 줄을 기다리고, 받으면 멈춘 결과를 내고 3으로 끝난다
            string runner = FakeRunner("echo PASS  a.yaml 1>&2\nset /p line=\necho STOP  b.yaml 1>&2\necho {\"passed\": 1, \"stopped\": \"%line%\"}\nexit /b 3\n");
            RunProcess run = RunProcess.Start(runner, m_Folder);
            run.Pump();
            Assert.IsTrue(run.Running);
            run.Stop();
            Assert.IsTrue(run.Stopping);
            WaitEnd(run, 10);
            Assert.AreEqual(3, run.ExitCode);
            Assert.AreEqual("stop", run.Result["stopped"]);
            CollectionAssert.Contains(run.Lines, "STOP  b.yaml");
        }

        [Test]
        public void Stop_EndsARunnerThatDoesNotListen()
        {
            string runner = FakeRunner("ping -n 30 127.0.0.1 >nul\nexit /b 0\n");
            RunProcess run = RunProcess.Start(runner, m_Folder);
            run.StopGraceSeconds = 1;
            run.Stop();
            WaitEnd(run, 10);
            Assert.AreNotEqual(0, run.ExitCode);
            Assert.IsTrue(run.Lines.Exists(line => line.Contains("did not stop")));
        }

        [Test]
        public void Start_WithAMissingRunner_EndsAtOnceAndSaysWhy()
        {
            RunProcess run = RunProcess.Start(Path.Combine(m_Folder, "no-such-runner.exe"), m_Folder);
            Assert.AreEqual(-1, run.ExitCode);
            Assert.IsTrue(run.Lines[0].StartsWith("qaplay: could not start"));
        }

        [Test]
        public void Scripts_AreMadeAndToldApartByVersionAndRunner()
        {
            Assert.AreEqual(QaplayScripts.State.Missing, QaplayScripts.Check(m_Folder, @"C:\q\qaplay.exe", "1.0.0"));
            QaplayScripts.Write(m_Folder, @"C:\q\qaplay.exe", "1.0.0");
            Assert.IsTrue(File.Exists(QaplayScripts.Windows(m_Folder)) && File.Exists(QaplayScripts.Unix(m_Folder)));
            Assert.AreEqual(QaplayScripts.State.Current, QaplayScripts.Check(m_Folder, @"C:\q\qaplay.exe", "1.0.0"));
            Assert.AreEqual(QaplayScripts.State.Outdated, QaplayScripts.Check(m_Folder, @"C:\q\qaplay.exe", "1.1.0"));
            Assert.AreEqual(QaplayScripts.State.Outdated, QaplayScripts.Check(m_Folder, @"D:\other\qaplay.exe", "1.0.0"));
        }

        [Test]
        public void Script_RunsTheRunnerWithItsArguments()
        {
            string runner = FakeRunner("echo got %* 1>&2\nexit /b 0\n");
            QaplayScripts.Write(m_Folder, runner, "1.0.0");
            var start = new System.Diagnostics.ProcessStartInfo(QaplayScripts.Windows(m_Folder), "run rules")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            };
            using (var process = System.Diagnostics.Process.Start(start))
            {
                string error = process.StandardError.ReadToEnd();
                process.WaitForExit(10000);
                StringAssert.Contains("got run rules", error);
            }
        }
    }
}
