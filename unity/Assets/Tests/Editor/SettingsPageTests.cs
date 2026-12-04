using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Qaplay.Editor;

namespace Qaplay.EditorTests
{
    /// <summary>설정 화면에서 떼어 낸 화면 없는 일: 설정 파일, QA 빌드 심벌, 시작하기의 판정, 러너 응답 읽기.</summary>
    public class SettingsPageTests
    {
        string m_Folder;

        [SetUp]
        public void SetUp()
        {
            m_Folder = Path.Combine(Path.GetTempPath(), "qaplay-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(m_Folder);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(m_Folder, true);

        [Test]
        public void SettingsFile_ChangeKeepsWhatWasWrittenMeanwhile_AndRefusesABrokenFile()
        {
            string file = Path.Combine(m_Folder, "qaplay.json");
            Assert.That(SettingsFileIO.Read(file, out string error), Is.Empty, "no file is empty settings");
            Assert.That(error, Is.Null);

            Assert.That(SettingsFileIO.Change(file, json => SettingsFileIO.Section(json, "run")["retries"] = 2), Is.True);
            // 러너가 그 사이에 시트를 적었다: 다음 바꾸기가 지우지 않는다
            File.WriteAllText(file, "{\"run\":{\"retries\":2},\"sheet\":{\"type\":\"csv\"}}");
            Assert.That(SettingsFileIO.Change(file, json => SettingsFileIO.Section(json, "run")["port"] = 1), Is.True);
            Dictionary<string, object> now = SettingsFileIO.Read(file, out _);
            Assert.That(SettingsFileIO.Text(SettingsFileIO.Part(now, "sheet"), "type"), Is.EqualTo("csv"));
            Assert.That(SettingsFileIO.Number(SettingsFileIO.Part(now, "run"), "port", 0), Is.EqualTo(1));
            Assert.That(SettingsFileIO.Number(SettingsFileIO.Part(now, "run"), "retries", 0), Is.EqualTo(2));

            File.WriteAllText(file, "{ not json");
            Assert.That(SettingsFileIO.Read(file, out error), Is.Null);
            Assert.That(error, Is.Not.Null);
            Assert.That(SettingsFileIO.Change(file, json => json["x"] = 1), Is.False);
            Assert.That(File.ReadAllText(file), Is.EqualTo("{ not json"), "a broken file is left as it is");
        }

        [Test]
        public void QaBuildSymbol_TouchesOnlyItsOwnSymbol()
        {
            Assert.That(QaBuildSymbol.With("A;B", true), Is.EqualTo("A;B;QAPLAY"));
            Assert.That(QaBuildSymbol.With("A;QAPLAY;B", false), Is.EqualTo("A;B"));
            Assert.That(QaBuildSymbol.With("A;QAPLAY", true), Is.EqualTo("A;QAPLAY"), "on twice is still once");
            Assert.That(QaBuildSymbol.With("", true), Is.EqualTo("QAPLAY"));
            Assert.That(QaBuildSymbol.Has("X;QAPLAY"), Is.True);
            Assert.That(QaBuildSymbol.Has("QAPLAYER"), Is.False);
        }

        [Test]
        public void TargetKinds_AreTheSchemaKinds_InOrder()
        {
            Assert.That(Array.ConvertAll(TargetKind.All, kind => kind.Name), Is.EqualTo(Qaplay.SettingsSchema.TargetKinds));
            Assert.That(TargetKind.Of(""), Is.SameAs(TargetKind.Editor), "not written is the editor");
            Assert.That(TargetKind.Of("ios").IsDevice && TargetKind.Of("android").IsDevice && !TargetKind.Pc.IsDevice, Is.True);
        }

        static StartChecklist.Item Find(List<StartChecklist.Item> items, QaplayPage page, int nth = 0) => items.FindAll(item => item.page == page)[nth];

        [Test]
        public void StartChecklist_MarksWhatIsLeft()
        {
            List<StartChecklist.Item> empty = StartChecklist.Items(new Dictionary<string, object>(), m_Folder, kind => false);
            Assert.That(Find(empty, QaplayPage.Game).mark, Is.EqualTo(StartChecklist.Mark.Done), "the editor needs nothing");
            Assert.That(Find(empty, QaplayPage.Game, 1).mark, Is.EqualTo(StartChecklist.Mark.Todo), "no rules folder yet");
            Assert.That(Find(empty, QaplayPage.Sheet).mark, Is.EqualTo(StartChecklist.Mark.Optional));
            Assert.That(Find(empty, QaplayPage.Bugs).mark, Is.EqualTo(StartChecklist.Mark.Optional));
            Assert.That(Find(empty, QaplayPage.Reports).mark, Is.EqualTo(StartChecklist.Mark.Done));

            Directory.CreateDirectory(Path.Combine(m_Folder, "rules"));
            var android = new Dictionary<string, object>
            {
                ["target"] = new Dictionary<string, object> { ["kind"] = "android", ["package"] = "com.a.b" },
                ["rules"] = new List<object> { "rules" },
                ["sheet"] = new Dictionary<string, object> { ["type"] = "xlsx" },
            };
            List<StartChecklist.Item> off = StartChecklist.Items(android, m_Folder, kind => false);
            Assert.That(Find(off, QaplayPage.Game).mark, Is.EqualTo(StartChecklist.Mark.Done), "the package is given");
            Assert.That(Find(off, QaplayPage.Game, 1).mark, Is.EqualTo(StartChecklist.Mark.Todo), "the QA build is off");
            Assert.That(Find(off, QaplayPage.Game, 2).mark, Is.EqualTo(StartChecklist.Mark.Done), "the rules folder is there");
            Assert.That(Find(off, QaplayPage.Sheet).mark, Is.EqualTo(StartChecklist.Mark.Done));
            string asked = null;
            List<StartChecklist.Item> on = StartChecklist.Items(android, m_Folder, kind => (asked = kind) == "android");
            Assert.That(asked, Is.EqualTo("android"));
            Assert.That(Find(on, QaplayPage.Game, 1).mark, Is.EqualTo(StartChecklist.Mark.Done));

            var pc = new Dictionary<string, object> { ["target"] = new Dictionary<string, object> { ["kind"] = "pc", ["app"] = "Builds/game.exe" } };
            Assert.That(Find(StartChecklist.Items(pc, m_Folder, kind => true), QaplayPage.Game).mark, Is.EqualTo(StartChecklist.Mark.Todo), "the PC build is not there");
        }

        [Test]
        public void Diagnostics_TellTheVersionsAndTheShape_NeverAddressesIdsOrTokens()
        {
            const string home = @"C:\Users\someone";
            var settings = new Dictionary<string, object>
            {
                ["target"] = new Dictionary<string, object> { ["kind"] = "android", ["package"] = "com.secret.game" },
                ["rules"] = new List<object> { "rules", "more" },
                ["sheet"] = new Dictionary<string, object> { ["type"] = "google", ["sheet"] = "https://docs.google.com/spreadsheets/d/SECRET-SHEET" },
                ["issues"] = new Dictionary<string, object> { ["type"] = "jira", ["site"] = "https://secret.atlassian.net", ["project"] = "SECRET" },
            };
            var modules = (Dictionary<string, object>)Json.Parse("{\"modules\":[{\"name\":\"jira\",\"provides\":[\"issues jira\"],\"bundled\":true},"
                                                                 + "{\"name\":\"odd\",\"problem\":\"cannot read C:\\\\Users\\\\someone\\\\x.dll\",\"bundled\":false}]}");
            string text = Diagnostics.Text(new Diagnostics.Facts
            {
                package = "0.3.0", unity = "6000.3.29f1", os = "Windows 11", platform = "win-x64", runner = home + @"\.qaplay\runner\0.3.0\qaplay.exe", runnerVersion = "0.2.0",
                home = home, modules = modules, settings = settings, checklist = StartChecklist.Items(settings, m_Folder, kind => false),
            });

            foreach (string expected in new[] { "package: 0.3.0", "unity: 6000.3.29f1", @"runner: ~\.qaplay\runner\0.3.0\qaplay.exe (version 0.2.0)", "runner mismatch",
                         "module jira: issues jira", @"module odd: problem: cannot read ~\x.dll (not bundled)", "target: android", "rules folders: 2", "sheet: google", "issues: jira" })
                Assert.That(text, Does.Contain(expected));
            foreach (string secret in new[] { "SECRET", "secret", "someone", "https://" })
                Assert.That(text, Does.Not.Contain(secret), "never " + secret);
        }

        static QaplayRunner.Result Answer(string json, string error = "") =>
            new QaplayRunner.Result { json = json == null ? null : (Dictionary<string, object>)Json.Parse(json), error = error };

        [Test]
        public void RunnerAnswers_ReadEachCommand_AndNullWhenTheRunnerDidNotAnswer()
        {
            Assert.That(RunnerAnswers.Problems(Answer("{\"problems\":[\"no rules\"]}")), Is.EqualTo(new[] { "no rules" }));
            Assert.That(RunnerAnswers.Problems(Answer(null, "runner failed")), Is.EqualTo(new[] { "runner failed" }));

            List<RunnerAnswers.Device> devices = RunnerAnswers.Devices(Answer("{\"devices\":[{\"serial\":\"emu-1\",\"state\":\"device\"},{\"serial\":\"x\",\"state\":\"unauthorized\"}]}"));
            Assert.That(devices.ConvertAll(device => device.serial), Is.EqualTo(new[] { "emu-1", "x" }));
            Assert.That(devices[0].Ready && !devices[1].Ready, Is.True);
            Assert.That(RunnerAnswers.Devices(Answer(null)), Is.Null);

            List<(string tc, string rule)> cases = RunnerAnswers.Cases(Answer("{\"cases\":[{\"tc\":\"TC-1\",\"rule\":\"buy.yaml\"}]}"));
            Assert.That(cases.Count, Is.EqualTo(1));
            Assert.That(cases[0].tc + " " + cases[0].rule, Is.EqualTo("TC-1 buy.yaml"));

            List<RunnerAnswers.LayoutIssue> issues = RunnerAnswers.Layout(Answer("{\"issues\":[{\"kind\":\"overlap\",\"path\":\"A\",\"otherPath\":\"B\"}],\"ignored\":2}"), out int ignored);
            Assert.That(ignored, Is.EqualTo(2));
            Assert.That(issues[0].Key, Is.EqualTo("overlap\nA\nB"));
            List<RunnerAnswers.LayoutIssue> kept = RunnerAnswers.Exceptions(Answer("{\"file\":\"ex.json\",\"exceptions\":[{\"kind\":\"overflow\",\"path\":\"T\",\"reason\":\"on purpose\"}]}"), out string file);
            Assert.That(file, Is.EqualTo("ex.json"));
            Assert.That(kept[0].otherPath, Is.Null);
            Assert.That(kept[0].reason, Is.EqualTo("on purpose"));
        }
    }
}
