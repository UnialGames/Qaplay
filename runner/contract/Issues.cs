using System;
using System.Collections.Generic;
using System.IO;

namespace Qaplay.Runner
{
    /// <summary>
    /// 버그를 올리는 이슈 관리 도구 하나(전략). 모듈이 더한다(Jira 모듈의 jira, Notion 모듈의 notion).
    /// 버그 리포트는 늘 이 PC의 폴더(qaplay-bugs)에 있고, 도구를 이으면 거기에도 올라간다. 무엇을 쓸지는 설정의 issues.type이다.
    /// </summary>
    public interface IIssueTracker
    {
        /// <summary>설정 파일의 issues.type에 적는 이름.</summary>
        string Type { get; }
        /// <summary>사람에게 보여 주는 이름.</summary>
        string Name { get; }
        /// <summary>설정의 issues 부분이 이 도구에 맞는지. 모자라면 FormatException.</summary>
        void Check(Dictionary<string, object> config);
        /// <summary>그 도구와 이야기하는 것. 이 PC에 로그인 정보가 없으면 UsageException(무엇을 하면 되는지와 함께).</summary>
        IIssueConnection Open(Dictionary<string, object> config);
    }

    /// <summary>요구사항의 연동 모듈 공통 인터페이스: 등록, 첨부 업로드, 상태 조회. 그리고 다시 났을 때 알리기.</summary>
    public interface IIssueConnection
    {
        /// <summary>등록: 버그 하나를 이슈로 만든다.</summary>
        IssueRef Create(BugDraft bug);
        /// <summary>첨부 업로드: 화면, 로그, 재현 스텝.</summary>
        void Attach(string key, string file);
        /// <summary>상태 조회.</summary>
        IssueState State(string key);
        /// <summary>다시 났다고 덧글을 단다. reopen이면 닫힌 이슈를 다시 연다(회귀). 다시 열지 못했으면(워크플로에 길이 없다) false.</summary>
        bool Seen(string key, string note, bool reopen);
    }

    public sealed class IssueRef
    {
        public string key, url;
    }

    public sealed class IssueState
    {
        /// <summary>도구에 보이는 상태의 이름(할 일, 진행 중, 완료 등).</summary>
        public string name;
        /// <summary>끝난 상태인지(고쳤거나 닫았다).</summary>
        public bool done;
    }

    /// <summary>이슈로 올릴 버그의 내용. 도구는 이것을 자기 형식으로 적는다.</summary>
    public sealed class BugDraft
    {
        public string id, title, kind, severity;
        /// <summary>설명과 정보(종류, 횟수, 빌드, 기기 등) 줄들.</summary>
        public readonly List<string> lines = new List<string>();
        /// <summary>재현 스텝(규칙 파일). 없으면 null.</summary>
        public string steps;
    }
}
