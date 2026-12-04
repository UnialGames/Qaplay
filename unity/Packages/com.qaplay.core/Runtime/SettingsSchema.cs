using System;
using System.Collections.Generic;

namespace Qaplay
{
    /// <summary>
    /// 프로젝트 설정(qaplay.json)의 선택지, 기본값, 범위. 러너가 같이 컴파일해 설정을 읽을 때 검사하고, 에디터의 설정 화면은 이것으로 그린다.
    /// 러너를 불러 받아 오지 않는 것은 러너가 설치되기 전에도 설정 화면이 그려져야 하기 때문이다. 목록은 첫째가 기본값이다.
    /// </summary>
    public static class SettingsSchema
    {
        /// <summary>정수 하나의 기본값과 범위.</summary>
        public sealed class Whole
        {
            public readonly int Default, Least, Most;

            public Whole(int value, int least, int most = int.MaxValue)
            {
                Default = value;
                Least = least;
                Most = most;
            }

            public int Clamp(int value) => Math.Min(Most, Math.Max(Least, value));

            /// <summary>JSON에서 읽은 값(double)이 이 범위의 정수인지.</summary>
            public bool Holds(object value) => value is double number && number == Math.Floor(number) && number >= Least && number <= Most;

            public string Rule => Most == int.MaxValue ? "a whole number, " + Least + " or greater" : "a whole number from " + Least + " to " + Most;
        }

        /// <summary>게임 안의 에이전트가 기다리는 포트, 게임이 러너에게 붙을 때 러너가 기다리는 포트, 대시보드의 포트.</summary>
        public const int AgentPort = 27275, RunnerPort = 27277, DashboardPort = 27280;

        /// <summary>target.kind: 게임을 어디서 돌리나.</summary>
        public static readonly string[] TargetKinds = { "editor", "pc", "android", "ios" };
        /// <summary>connect.from: 누가 먼저 붙나(runner: 러너가 게임에게, game: 게임이 러너에게).</summary>
        public static readonly string[] ConnectFrom = { "runner", "game" };
        public static readonly Whole ConnectPort = new Whole(RunnerPort, 1, 65535);

        /// <summary>run 아래의 수.</summary>
        public static readonly Dictionary<string, Whole> Run = new Dictionary<string, Whole>
        {
            ["retries"] = new Whole(1, 0), ["freezeSeconds"] = new Whole(10, 0), ["launchSeconds"] = new Whole(60, 0), ["port"] = new Whole(AgentPort, 0, 65535),
        };

        /// <summary>explore.strategy. 기본은 guided다: 샘플 게임에서 심어 둔 문제 셋을 모두 찾기까지 무작위의 절반쯤 눌렀다(docs/plan.md 11단계 조각 3).</summary>
        public static readonly string[] ExploreStrategies = { "guided", "random" };
        /// <summary>explore 아래의 수.</summary>
        public static readonly Dictionary<string, Whole> Explore = new Dictionary<string, Whole>
        {
            ["steps"] = new Whole(200, 1), ["depth"] = new Whole(25, 1), ["replays"] = new Whole(30, 0),
        };
        /// <summary>explore.avoid의 요소 하나를 무엇으로 가리키나.</summary>
        public static readonly string[] AvoidBy = { "id", "name", "text", "type" };

        /// <summary>dashboard.lang: auto는 브라우저를 따른다.</summary>
        public static readonly string[] DashboardLanguages = { "auto", "en", "ko" };
        public static readonly Whole DashboardPortRange = new Whole(DashboardPort, 1, 65535);
        /// <summary>dashboard.trendRuns: 추이에 쓰는 최근 실행의 수.</summary>
        public static readonly Whole TrendRuns = new Whole(50, 1, 100000);

        /// <summary>retention의 기본 기한(날): 실행의 요약, 통과한 규칙의 증거, 실패하거나 불안정한 규칙의 증거.</summary>
        public static readonly Dictionary<string, double> RetentionDays = new Dictionary<string, double> { ["summary"] = 365, ["passed"] = 14, ["failed"] = 90 };
        /// <summary>retention.rules의 when.result와 when.kind에 쓸 수 있는 값.</summary>
        public static readonly string[] RetentionResults = { "passed", "failed", "flaky" };
        public static readonly string[] RetentionKinds = { "summary", "screenshot", "log", "data" };
    }
}
