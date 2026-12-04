using System;
using System.Collections.Generic;
using System.IO;

namespace Qaplay.Runner
{
    /// <summary>
    /// 연동 화면의 한 종류(모듈이 더한다: Jira 모듈의 jira). Unity의 설정 화면이 qaplay connect TYPE으로 다음 단계를 묻고 이것이 답한다.
    /// 에디터는 받은 화면을 그리기만 하고 종류를 모른다. 상태가 없다: 매번 지금까지의 답과 누른 버튼을 받아 화면 전체를 돌려준다.
    /// </summary>
    public interface IConnectFlow
    {
        /// <summary>어느 연동인지: issues(버그를 올릴 곳), sheet(TC 시트).</summary>
        string Group { get; }
        /// <summary>설정에 적는 종류의 이름.</summary>
        string Type { get; }
        /// <summary>사람에게 보여 주는 이름.</summary>
        string Name { get; }
        ConnectPage Next(ConnectRequest request);
    }

    /// <summary>에디터가 묻는 것: 칸마다의 답(비밀 포함, 표준 입력으로만 온다), 누른 버튼, 프로젝트 설정, 말.</summary>
    public sealed class ConnectRequest
    {
        public readonly Dictionary<string, string> answers = new Dictionary<string, string>();
        /// <summary>누른 버튼의 이름. 칸이 바뀌어 다시 묻거나 처음 열 때는 "".</summary>
        public string action = "";
        public SettingsFile settings;
        public bool korean;

        /// <summary>그 칸의 답. 비었으면 null.</summary>
        public string Answer(string key) => answers.TryGetValue(key, out string value) && value != null && value.Trim().Length > 0 ? value.Trim() : null;

        public string T(string en, string ko) => korean ? ko : en;
    }

    /// <summary>에디터에 보이는 화면 하나: 안내, 위에서 아래로 따라가는 단계들, 잘못된 것, 끝난 것.</summary>
    public sealed class ConnectPage
    {
        public string intro, problem, done;
        /// <summary>이번 답으로 연결을 설정에 적었다(화면은 "이어진 상태"로 돌아간다).</summary>
        public bool finished;
        /// <summary>이어져 있을 때의 한 줄과 그 도구에서 여는 주소. 이어져 있지 않으면 null.</summary>
        public string connected, url;
        public readonly List<ConnectStep> steps = new List<ConnectStep>();

        public ConnectStep Step(string title)
        {
            var step = new ConnectStep { title = title };
            steps.Add(step);
            return step;
        }

        public Dictionary<string, object> Data() => new Dictionary<string, object>
        {
            ["intro"] = intro, ["problem"] = problem, ["done"] = done, ["finished"] = finished, ["connected"] = connected, ["url"] = url,
            ["steps"] = steps.ConvertAll(step => (object)step.Data()),
        };
    }

    /// <summary>단계 하나: 제목, 설명, 여는 링크, 칸들, 버튼 하나, 작은 안내.</summary>
    public sealed class ConnectStep
    {
        public string title, text, hint, linkLabel, link;
        /// <summary>버튼을 누르면 그 이름(action)으로 다시 묻는다. 없으면 null.</summary>
        public string button, buttonLabel;
        public readonly List<ConnectField> fields = new List<ConnectField>();

        public ConnectField Field(string key, string label, string value)
        {
            var field = new ConnectField { key = key, label = label, value = value };
            fields.Add(field);
            return field;
        }

        public Dictionary<string, object> Data() => new Dictionary<string, object>
        {
            ["title"] = title, ["text"] = text, ["hint"] = hint, ["linkLabel"] = linkLabel, ["link"] = link, ["button"] = button, ["buttonLabel"] = buttonLabel,
            ["fields"] = fields.ConvertAll(field => (object)field.Data()),
        };
    }

    /// <summary>칸 하나. choices가 있으면 그 가운데 고른다.</summary>
    public sealed class ConnectField
    {
        public string key, label, value;
        /// <summary>비밀(토큰): 가려 보이고, 표준 입력으로만 넘기고, 보낸 뒤 에디터가 지운다. 값을 돌려주지 않는다.</summary>
        public bool secret;
        /// <summary>바뀌면 바로 다시 묻는다(그 값에 따라 아래 단계가 달라진다).</summary>
        public bool ask;
        /// <summary>고를 것: 값과 보이는 이름. 없으면 null(적는 칸).</summary>
        public List<(string value, string label)> choices;
        /// <summary>
        /// 파일을 고르는 버튼을 붙인다: open은 있는 파일만, new는 새 파일도. extension은 확장자(점 없이). 고른 경로는 프로젝트 폴더 기준으로 들어온다.
        /// 없으면 null.
        /// </summary>
        public string pick, extension;
        /// <summary>적는 칸이 아니라 복사해 쓰는 값(시트를 공유할 계정 등).</summary>
        public bool copy;

        public Dictionary<string, object> Data() => new Dictionary<string, object>
        {
            ["key"] = key, ["label"] = label, ["value"] = secret ? null : value, ["secret"] = secret, ["ask"] = ask,
            ["choices"] = choices?.ConvertAll(choice => (object)new Dictionary<string, object> { ["value"] = choice.value, ["label"] = choice.label }),
            ["pick"] = pick, ["extension"] = extension, ["copy"] = copy,
        };
    }
}
