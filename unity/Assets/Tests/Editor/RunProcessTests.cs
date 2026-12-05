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
            string runner = FakeRunner("1>&2 echo PASS  a.yaml\necho {\"passed\": 1, \"rules\": [{\"name\": \"a\"}]}\nexit /b 0\n");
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
            string runner = FakeRunner("1>&2 echo PASS  a.yaml\nset /p line=\n1>&2 echo STOP  b.yaml\necho {\"passed\": 1, \"stopped\": \"%line%\"}\nexit /b 3\n");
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
        public void Connect_SendsTheAnswersOnStdinAndForgetsTheSecret()
        {
            // 가짜 러너: 표준 입력의 한 줄과 명령줄을 적어 두고, 미리 둔 화면을 낸다
            File.WriteAllText(Path.Combine(m_Folder, "page.json"),
                "{\"done\": \"ok\", \"steps\": [{\"title\": \"2. Log in\", \"button\": \"login\", \"buttonLabel\": \"Log in\", "
                + "\"fields\": [{\"key\": \"email\", \"value\": \"qa@example.com\"}, {\"key\": \"token\", \"secret\": true, \"value\": null}]}]}");
            string runner = FakeRunner("set /p line=\n>\"%~dp0input.txt\" echo %line%\n>\"%~dp0args.txt\" echo %*\ntype \"%~dp0page.json\"\nexit /b 0\n");
            string chosen = QaplayRunner.Chosen;
            try
            {
                QaplayRunner.Chosen = runner;
                var view = new ConnectView("fake");
                view.Ask("", "qaplay.json");
                Assert.AreEqual("qa@example.com", view.Answer("email"), "the field values come from the runner");
                view.SetAnswer("token", "secret-123");
                view.Ask("login", "qaplay.json");
                string input = File.ReadAllText(Path.Combine(m_Folder, "input.txt")), args = File.ReadAllText(Path.Combine(m_Folder, "args.txt"));
                StringAssert.Contains("login", input);
                StringAssert.Contains("secret-123", input);
                StringAssert.Contains("connect fake --settings qaplay.json", args);
                StringAssert.DoesNotContain("secret-123", args, "the secret never goes on the command line");
                Assert.IsNull(view.Answer("token"), "the secret is forgotten once sent");
                Assert.AreEqual("ok", view.Done);
            }
            finally
            {
                QaplayRunner.Chosen = chosen;
            }
        }

        [Test]
        public void Scripts_AreMadeAndToldApartByVersion_AndHoldNoPathOfThisPc()
        {
            Assert.AreEqual(QaplayScripts.State.Missing, QaplayScripts.Check(m_Folder, "1.0.0"));
            QaplayScripts.Write(m_Folder, "1.0.0");
            Assert.IsTrue(File.Exists(QaplayScripts.Windows(m_Folder)) && File.Exists(QaplayScripts.Unix(m_Folder)));
            Assert.AreEqual(QaplayScripts.State.Current, QaplayScripts.Check(m_Folder, "1.0.0"));
            Assert.AreEqual(QaplayScripts.State.Outdated, QaplayScripts.Check(m_Folder, "1.1.0"));
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (string file in new[] { QaplayScripts.Windows(m_Folder), QaplayScripts.Unix(m_Folder) })
                StringAssert.DoesNotContain(home, File.ReadAllText(file), "committed to the repository: no folder of this PC");
        }

        // 스크립트를 띄운다. 환경 변수는 null이면 지운다
        (int code, string output) Script(string arguments, params (string name, string value)[] environment)
        {
            var start = new System.Diagnostics.ProcessStartInfo(QaplayScripts.Windows(m_Folder), arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
            };
            foreach (string name in new[] { "QAPLAY_RUNNER", "QAPLAY_HOME", "QAPLAY_RELEASES" }) start.EnvironmentVariables.Remove(name);
            foreach ((string name, string value) in environment) start.EnvironmentVariables[name] = value;
            using (var process = System.Diagnostics.Process.Start(start))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                string error = process.StandardError.ReadToEnd();
                Assert.IsTrue(process.WaitForExit(60000), "the script ended");
                return (process.ExitCode, output.Result + error);
            }
        }

        [Test]
        public void Script_RunsTheRunnerWithItsArguments()
        {
            if (Application.platform != RuntimePlatform.WindowsEditor) Assert.Ignore("the .cmd script");
            QaplayScripts.Write(m_Folder, "1.0.0");
            (int code, string output) = Script("run rules", ("QAPLAY_RUNNER", FakeRunner("1>&2 echo got %*\nexit /b 4\n")));
            StringAssert.Contains("got run rules", output);
            Assert.AreEqual(4, code, "the runner's exit code is the script's");
        }

        [Test]
        public void Script_DownloadsTheRunnerOfItsVersionOnce_AndRefusesABadChecksum()
        {
            if (Application.platform != RuntimePlatform.WindowsEditor) Assert.Ignore("the .cmd script");
            // 가짜 릴리스: 러너 대신 Windows의 where.exe를 담은 묶음과 그 체크섬
            string releases = Path.Combine(m_Folder, "releases"), zip = Path.Combine(releases, "v1.0.0", "qaplay-runner-win-x64.zip");
            Directory.CreateDirectory(Path.GetDirectoryName(zip));
            string runner = Path.Combine(m_Folder, "pack", "qaplay.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(runner));
            File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), runner);
            System.IO.Compression.ZipFile.CreateFromDirectory(Path.GetDirectoryName(runner), zip);
            string Hash(string file)
            {
                using (var sha = System.Security.Cryptography.SHA256.Create())
                using (FileStream stream = File.OpenRead(file))
                    return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            }
            File.WriteAllText(zip + ".sha256", Hash(zip) + "  qaplay-runner-win-x64.zip\n");

            QaplayScripts.Write(m_Folder, "1.0.0");
            string home = Path.Combine(m_Folder, "home"), installed = Path.Combine(home, "runner", "1.0.0", "qaplay.exe");
            var where = ("QAPLAY_RELEASES", new Uri(releases).AbsoluteUri);
            (int code, string output) = Script("cmd.exe", ("QAPLAY_HOME", home), where);
            StringAssert.Contains("downloading the runner 1.0.0", output);
            Assert.AreEqual(Hash(runner), File.Exists(installed) ? Hash(installed) : "not installed");
            StringAssert.Contains("cmd.exe", output, "then it ran with the arguments");
            Assert.AreEqual(0, code);

            (code, output) = Script("cmd.exe", ("QAPLAY_HOME", home), ("QAPLAY_RELEASES", "file:///nowhere"));
            StringAssert.DoesNotContain("downloading", output, "once there, it is not downloaded again");
            Assert.AreEqual(0, code);

            File.WriteAllText(zip + ".sha256", new string('0', 64) + "  qaplay-runner-win-x64.zip\n");
            string other = Path.Combine(m_Folder, "other");
            (code, output) = Script("cmd.exe", ("QAPLAY_HOME", other), where);
            StringAssert.Contains("does not match its checksum", output);
            Assert.AreEqual(2, code);
            Assert.IsFalse(File.Exists(Path.Combine(other, "runner", "1.0.0", "qaplay.exe")), "a bad download is not installed");
        }
    }
}
