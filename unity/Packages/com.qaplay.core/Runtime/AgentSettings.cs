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
        public static readonly string[] Keys = { "bugReport", "ui" };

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
