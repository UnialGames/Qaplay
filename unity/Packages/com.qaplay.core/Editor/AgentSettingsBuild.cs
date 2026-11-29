using System;
using System.Collections.Generic;
using System.IO;
using Qaplay.Agent;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace Qaplay.Editor
{
    /// <summary>
    /// QA 빌드에 게임 안의 에이전트가 읽는 설정(테스터가 버그를 제보하는 방법, 쓸 UI 시스템, 러너와 잇는 방향)을 넣는다. 빌드하는 동안만 Assets/QaplayBuild/Resources에
    /// qaplay-agent.json을 두고, 빌드가 끝나면 지운다. 게임이 러너에 접속하는 방식이면 이 PC의 토큰도 여기에 넣는다(설정 파일에는 없다). 에디터의 Play는 qaplay.json을 바로 읽으므로 이것이 필요 없다.
    /// QA 빌드인지는 Player 설정의 QAPLAY 심벌과, 빌드 스크립트가 넘긴 심벌(BuildPlayerOptions.extraScriptingDefines, CI가 흔히 쓴다)로 안다.
    /// </summary>
    public sealed class AgentSettingsBuild : BuildPlayerProcessor, IPostprocessBuildWithReport
    {
        const string Folder = "Assets/QaplayBuild";

        public override int callbackOrder => 1;

        public override void PrepareForBuild(BuildPlayerContext context)
        {
            Remove();
            BuildPlayerOptions options = context.BuildPlayerOptions;
            NamedBuildTarget target = NamedBuildTarget.FromBuildTargetGroup(BuildPipeline.GetBuildTargetGroup(options.target));
            bool qa = QaplaySettingsProvider.QaBuild(target) || options.extraScriptingDefines != null && Array.IndexOf(options.extraScriptingDefines, "QAPLAY") >= 0;
            if (!qa) return; // 출시 빌드에는 에이전트가 없다

            Dictionary<string, object> settings = QaplayUi.ReadSettings(out string error)
                                                  ?? throw new BuildFailedException("[qaplay] " + QaplayUi.SettingsFile + " cannot be read: " + error);
            // 틀린 값은 빌드할 때 알린다. 테스터가 기기에서 제보하지 못하는 것을 늦게 알게 되지 않게
            (string host, int port)? runner;
            try
            {
                BugTrigger.Parse(settings);
                AgentSettings.Ui(settings);
                runner = AgentSettings.Runner(settings);
            }
            catch (FormatException e)
            {
                throw new BuildFailedException("[qaplay] " + QaplayUi.SettingsFile + ": " + e.Message);
            }
            var agent = new Dictionary<string, object>();
            foreach (string key in AgentSettings.Keys)
                if (settings.TryGetValue(key, out object value)) agent[key] = value;
            if (runner != null)
            {
                // 게임이 러너에 접속할 때 내보일 토큰. 설정 파일(저장소)이 아니라 이 PC(사용자 폴더, 또는 CI의 QAPLAY_TOKEN)에서 온다
                string token = AgentSettings.LocalToken();
                var connect = new Dictionary<string, object>((Dictionary<string, object>)settings["connect"]);
                if (token != null) connect["token"] = token;
                else if (runner.Value.host != "127.0.0.1" && runner.Value.host != "localhost")
                    UnityEngine.Debug.LogWarning("[qaplay] this QA build connects to the runner at " + runner.Value.host + " without a token: the runner lets in only a game on its own PC. "
                                                 + "Make a token (Project Settings > qaplay > Game and running > Connection) and build again.");
                agent["connect"] = connect;
            }
            string file = Folder + "/Resources/" + AgentSettings.ResourceName + ".json";
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, Json.Write(agent, true));
            AssetDatabase.ImportAsset(file);
        }

        public void OnPostprocessBuild(BuildReport report) => Remove();

        // 지난 빌드가 도중에 실패해 남은 것도 지운다
        static void Remove()
        {
            if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
        }
    }
}
