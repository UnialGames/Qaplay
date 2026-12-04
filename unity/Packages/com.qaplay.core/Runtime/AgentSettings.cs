using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Qaplay
{
    /// <summary>
    /// 게임 안의 에이전트가 읽는 설정: 프로젝트 설정(qaplay.json) 가운데 게임이 알아야 하는 부분(Keys).
    /// 에디터의 Play는 프로젝트의 qaplay.json을 바로 읽고, QA 빌드는 빌드할 때 넣은 Resources의 qaplay-agent를 읽는다.
    /// 값은 Unity의 Project Settings > qaplay에서 정한다.
    /// </summary>
    public static class AgentSettings
    {
        /// <summary>QA 빌드에 들어가는 설정의 Resources 이름.</summary>
        public const string ResourceName = "qaplay-agent";

        /// <summary>에이전트가 읽는 부분. 빌드에는 이것만 들어간다(시트의 주소 같은 나머지는 게임에 넣지 않는다).</summary>
        public static readonly string[] Keys = { "bugReport", "ui", "connect" };

        /// <summary>게임이 러너에 접속하는 방식에서 러너가 기다리는 포트의 기본값.</summary>
        public const int RunnerPort = SettingsSchema.RunnerPort;

        static Dictionary<string, object> s_Json;
        static bool s_Read;

        /// <summary>설정의 내용. 없거나 읽을 수 없으면 빈 것이다(모두 기본값). Play마다 다시 읽는다.</summary>
        public static Dictionary<string, object> Json
        {
            get
            {
                if (s_Read) return s_Json;
                s_Read = true;
                s_Json = new Dictionary<string, object>();
                string text = null;
#if UNITY_EDITOR
                string file = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "qaplay.json");
                if (File.Exists(file)) text = File.ReadAllText(file);
#else
                TextAsset asset = Resources.Load<TextAsset>(ResourceName);
                if (asset != null) text = asset.text;
#endif
                try
                {
                    if (text != null && Qaplay.Json.Parse(text) is Dictionary<string, object> json) s_Json = json;
                }
                catch (FormatException e)
                {
                    // 설정을 읽지 못해도 게임은 테스트할 수 있어야 한다: 모두 기본값으로 둔다
                    Debug.LogWarning("[qaplay] the settings cannot be read, defaults are used: " + e.Message);
                }
                return s_Json;
            }
        }

        /// <summary>테스트가 다른 설정을 넣는다. null이면 다음에 물을 때 다시 읽는다.</summary>
        public static void Use(Dictionary<string, object> json)
        {
            s_Json = json;
            s_Read = json != null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Forget() => Use(null);

        /// <summary>
        /// 설정의 connect: 게임이 러너에 접속하는 방식(from이 game)이면 러너의 주소. 러너가 게임에 접속하는 방식(적지 않았거나 runner)이면 null.
        /// 틀리면 FormatException.
        /// </summary>
        public static (string host, int port)? Runner(Dictionary<string, object> settings)
        {
            if (settings == null || !settings.TryGetValue("connect", out object value)) return null;
            var connect = value as Dictionary<string, object> ?? throw new FormatException("connect must be an object");
            object from = connect.TryGetValue("from", out object f) ? f : "runner";
            if (!"runner".Equals(from) && !"game".Equals(from)) throw new FormatException("connect.from must be runner or game");
            string host = "127.0.0.1";
            if (connect.TryGetValue("host", out object h))
                host = h is string text && text.Trim().Length > 0 ? text.Trim() : throw new FormatException("connect.host must be an address (the PC of the runner, as the game reaches it)");
            int port = RunnerPort;
            if (connect.TryGetValue("port", out object p))
                port = p is double number && number == Math.Floor(number) && number >= 1 && number <= 65535 ? (int)number : throw new FormatException("connect.port must be from 1 to 65535");
            return "game".Equals(from) ? (host, port) : ((string, int)?)null;
        }

        /// <summary>
        /// 이 PC의 접속 토큰을 두는 파일: 사용자 폴더의 .qaplay/token (환경 변수 QAPLAY_HOME으로 폴더를 바꾼다). 러너가 만든다(qaplay token new).
        /// 설정 파일(저장소)에는 넣지 않는다.
        /// </summary>
        public static string TokenFile
        {
            get
            {
                string home = Environment.GetEnvironmentVariable("QAPLAY_HOME");
                if (string.IsNullOrEmpty(home)) home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".qaplay");
                return Path.Combine(home, "token");
            }
        }

        /// <summary>이 PC가 아는 토큰: 환경 변수 QAPLAY_TOKEN(CI), 그다음 TokenFile. 없으면 null. 에디터(Play와 빌드)가 쓴다.</summary>
        public static string LocalToken()
        {
            string token = Environment.GetEnvironmentVariable("QAPLAY_TOKEN");
            if (string.IsNullOrWhiteSpace(token) && File.Exists(TokenFile)) token = File.ReadAllText(TokenFile);
            return string.IsNullOrWhiteSpace(token) ? null : token.Trim();
        }

        /// <summary>
        /// 게임이 러너에 접속할 때 내보일 토큰. 없으면 null. 환경 변수 QAPLAY_TOKEN(러너가 띄운 PC 빌드), 에디터에서는 이 PC의 토큰 파일,
        /// QA 빌드에서는 빌드할 때 넣은 것(connect.token).
        /// </summary>
        public static string Token
        {
            get
            {
#if UNITY_EDITOR
                return LocalToken();
#else
                string token = Environment.GetEnvironmentVariable("QAPLAY_TOKEN");
                if (string.IsNullOrWhiteSpace(token) && Json.TryGetValue("connect", out object connect) && connect is Dictionary<string, object> map
                    && map.TryGetValue("token", out object baked)) token = baked as string;
                return string.IsNullOrWhiteSpace(token) ? null : token.Trim();
#endif
            }
        }

        /// <summary>
        /// 설정의 ui: 쓸 UI 어댑터의 이름들(ugui, uitk). 적지 않았으면 null(등록된 것 모두). 틀리면 FormatException.
        /// </summary>
        public static List<string> Ui(Dictionary<string, object> settings)
        {
            if (settings == null || !settings.TryGetValue("ui", out object value)) return null;
            var names = new List<string>();
            foreach (object name in value as List<object> ?? throw new FormatException("ui must be a list of UI systems: [\"ugui\", \"uitk\"]"))
                names.Add(name as string ?? throw new FormatException("ui must be a list of UI system names"));
            if (names.Count == 0) throw new FormatException("ui is empty: list at least one UI system (ugui, uitk), or remove it to use all");
            return names;
        }
    }
}
