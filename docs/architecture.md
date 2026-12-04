# 구조

qaplay가 어떻게 나뉘어 있고, 무엇이 무엇을 부르며, 코드가 어디에 있는지를 적는다. 도식은 UML이다(GitHub가 그려 준다).

- 상태(2026-12-04): `main`(v0.1.0 뒤)의 코드를 읽고 세어서 적었다. 줄 수와 파일 수는 그날의 값이다
- 무엇을 왜 그렇게 정했는지는 [작업 계획](plan.md)에, 메시지의 형식은 [프로토콜](../protocol/README.md)에 있다. 이 문서는 그 결과로 생긴 모양만 적는다

## 1. 한눈에

```mermaid
flowchart LR
  subgraph PC["PC"]
    direction TB
    script["Python 스크립트"]
    runner["러너 qaplay<br/>.NET 10 명령"]
    modules["모듈<br/>xlsx, google, jira"]
    settings[("qaplay.json")]
    store[("리포트, 버그<br/>폴더")]
    editor["Unity 에디터<br/>설정 화면"]
  end
  subgraph GAME["게임 프로세스 (에디터 Play, PC 빌드, 기기의 앱)"]
    agent["에이전트<br/>QA 빌드에만 들어감"]
    ui["게임의 UI<br/>uGUI, UI Toolkit"]
  end
  subgraph OUT["바깥"]
    sheet["Google Sheets"]
    jira["Jira"]
    release["GitHub 릴리스"]
  end
  script -- "TCP, 같은 프로토콜" --> runner
  runner <-- "TCP: 길이 4바이트 + JSON" --> agent
  agent --> ui
  runner --> modules
  modules --> sheet
  modules --> jira
  runner --> settings
  runner --> store
  editor --> settings
  editor -- "명령으로 부름" --> runner
  editor -- "러너 묶음 받기" --> release
```

- 판정은 러너가 하고 조작은 에이전트가 한다. 에이전트는 시키는 일(요소 읽기, 누르기, 기다리기, 재기)만 하고, 무엇이 통과인지 모른다.
- 에디터의 창은 시트나 Jira에 직접 닿지 않는다. 러너를 명령으로 불러 그 결과를 보여 준다. 같은 일을 두 벌로 만들지 않으려는 것이다.
- 러너 본체는 외부 라이브러리를 쓰지 않는다. 라이브러리가 필요한 연동은 모듈로 따로 둔다.

## 2. 어셈블리와 의존

```mermaid
flowchart TB
  subgraph PKG["Unity 패키지 com.qaplay.core"]
    api["Qaplay.Api<br/>게임이 부르는 것<br/>늘 컴파일"]
    core["Qaplay.Core<br/>규칙, 요소, JSON"]
    inj["Qaplay.Injection<br/>가상 터치"]
    ugui["Qaplay.UGUI<br/>uGUI 어댑터"]
    uitk["Qaplay.UIToolkit<br/>UI Toolkit 어댑터"]
    agent["Qaplay.Agent<br/>서버, 세션, 제보, 측정"]
    ed["Qaplay.Editor<br/>설정 화면, 설치"]
  end
  subgraph RUN["러너 (어셈블리 하나: qaplay)"]
    runner["Qaplay.Runner"]
    shared["패키지와 같은 파일 8개<br/>Json, RuleReader, RuleRunner, RuleChecker,<br/>UiNode, UiFinder, RuleRecorder, QaplayException"]
  end
  subgraph MOD["모듈 (실행할 때 읽음)"]
    xlsx["qaplay.xlsx<br/>ClosedXML"]
    google["qaplay.google"]
    jira["qaplay.jira"]
  end
  core --> api
  ugui --> core
  ugui --> api
  uitk --> core
  uitk --> api
  agent --> core
  agent --> inj
  ed --> core
  ed --> ugui
  ed --> agent
  runner --> shared
  shared -. "같은 파일" .-> core
  xlsx --> runner
  google --> runner
  jira --> runner
```

- `Qaplay.Api`만 출시 빌드에도 들어간다. 그 안의 함수는 `[Conditional("QAPLAY")]`라 출시 빌드에서는 호출이 사라진다. 나머지 런타임 어셈블리는 `QAPLAY` 심벌이 있거나 에디터일 때만 컴파일된다.
- 에이전트는 UI 어댑터의 어셈블리를 참조하지 않는다. 어댑터가 읽힐 때 스스로 등록한다(`UiAdapters.Register`). 그래서 UI 시스템을 더해도 에이전트를 고치지 않는다.
- 러너는 패키지의 파일 8개를 경로로 끌어다 같이 컴파일한다(`runner/qaplay.csproj`). 규칙을 읽고 실행하는 코드와 요소를 찾는 코드가 양쪽에서 한 벌이다.
- 모듈은 러너를 참조하고, 러너는 모듈을 참조하지 않는다. 러너가 실행될 때 옆 폴더(`modules/이름`)에서 읽는다(`Modules.cs`).

## 3. 갈아 끼우는 자리

종류가 여럿일 수 있는 것은 인터페이스나 추상 클래스로 빼 두었고, 무엇을 쓸지는 설정에서 고른다. 고르는 조건문은 `From`이나 `For` 한곳에만 있다.

```mermaid
classDiagram
  direction LR
  class GameTarget {
    <<abstract>>
    +Kind
    +CanLaunch
    +Prepare(port)
    +Launch()
    +LooksCrashed()
    +Stop(saveLogAs, crashed)
    +ReadOs()
    +From(args, link, connect)$
  }
  GameTarget <|-- AttachedTarget
  GameTarget <|-- PcBuildTarget
  GameTarget <|-- AndroidTarget
  GameTarget <|-- IosTarget
  class IosTools {
    <<abstract>>
    +Devices()
    +Forward()
    +Launch()
  }
  IosTools <|-- XcodeTools
  IosTarget --> IosTools
  class GameLink {
    <<abstract>>
    +Open(target, waitMs)
    +Tell(start)
    +From(args)$
  }
  GameLink <|-- ToGameLink
  GameLink <|-- FromGameLink
  class IRunOutput {
    <<interface>>
    +Write(run)
  }
  IRunOutput <|.. ReportOutput
  IRunOutput <|.. SheetOutput
  IRunOutput <|.. JunitOutput
  IRunOutput <|.. GithubActionsOutput
  class IExploreStrategy {
    <<interface>>
    +Begin()
    +Pick(screen, candidates)
    +Tapped(screen, line)
  }
  IExploreStrategy <|.. GuidedStrategy
  IExploreStrategy <|.. RandomStrategy
  class ISheetProvider {
    <<interface>>
    +Open(config)
  }
  ISheetProvider <|.. CsvProvider
  ISheetProvider <|.. XlsxProvider
  ISheetProvider <|.. GoogleProvider
  class IIssueTracker {
    <<interface>>
  }
  IIssueTracker <|.. JiraTracker
```

게임 쪽에도 둘이 있다.

```mermaid
classDiagram
  direction LR
  class IUiAdapter {
    <<interface>>
    +Name
    +Dump(dump)
    +CheckTappable(dump, node, point)
    +Layout(checks)
    +TakeGhosts()
    +ListenHistory()
  }
  IUiAdapter <|.. UguiAdapter
  IUiAdapter <|.. UitkAdapter
  class UiSystem {
    +Dump()
    +PointOf(dump, selector)
    +WaitForPoints()
  }
  UiSystem o-- IUiAdapter
  class IAgentLink {
    <<interface>>
    +Next()
    +Close()
  }
  IAgentLink <|.. ListenLink
  IAgentLink <|.. DialLink
  AgentServer --> IAgentLink
  AgentServer --> AgentSession
  AgentSession --> UiSystem
  AgentSession --> TouchInjector
```

| 자리 | 구현 | 고르는 곳 | 파일 |
|---|---|---|---|
| 실행 대상 | 붙기만, PC 빌드, Android, iOS | 설정의 `target`, `--app`, `--device`, `--platform` | `runner/Targets.cs`, `runner/Ios.cs` |
| 연결 방향 | 러너가 접속, 게임이 접속 | 설정의 `connect` | `runner/GameLink.cs`, `Runtime/Agent/AgentLinks.cs` |
| UI 시스템 | uGUI, UI Toolkit | 설정의 `ui` | `Runtime/UGUI`, `Runtime/UIToolkit` |
| 결과 출력 | 리포트, 시트, JUnit, GitHub Actions | 설정과 명령줄 | `runner/Outputs.cs` |
| 탐색 전략 | 덜 눌러 본 것 먼저, 무작위 | 설정의 `explore.strategy` | `runner/Explore.cs` |
| 시트 | CSV, Excel, Google Sheets | 설정의 `sheet.type` | `runner/SheetProviders.cs`, 모듈 |
| 이슈 관리 도구 | Jira | 설정의 `issues.type` | `runner/Issues.cs`, 모듈 |
| iOS 도구 | Xcode의 도구 | (하나뿐) | `runner/Ios.cs` |

## 4. 흐름

### 4.1 규칙 하나를 돌린다 (`qaplay run`)

```mermaid
sequenceDiagram
  autonumber
  actor U as 사람이나 CI
  participant P as Program
  participant T as GameTarget
  participant C as AgentClient
  participant R as RuleRunner
  participant S as AgentServer
  participant A as AgentSession
  participant X as UiSystem과 어댑터
  participant I as TouchInjector
  U->>P: qaplay run 규칙.yaml
  P->>P: 설정을 읽어 명령의 값으로 (ProjectSettings.ApplyTo)
  P->>T: Launch()
  T-->>P: 에이전트가 답할 때까지 기다림
  P->>C: 연결 (GameLink.Open)
  C->>S: hello
  S-->>C: 앱, 플랫폼, 화면, 명령 목록
  P->>R: Run(rule, call)
  loop 규칙의 명령마다
    R->>C: tap (셀렉터, 제한 시간)
    C->>S: 요청 프레임
    S->>A: Handle (메인 스레드, 하나씩)
    A->>A: 입력이 닿는 설정인지 (아니면 no_input)
    A->>X: 요소를 찾고 누를 수 있는지
    X-->>A: 누를 자리
    A->>I: 터치 누름과 뗌 (네 프레임)
    A-->>C: 응답
    C-->>R: 결과
  end
  R-->>P: RuleResult
  P->>C: 빈 get (쌓인 이벤트 받기)
  P->>P: 예외가 왔으면 실패로
  P->>P: 결과 남기기 (IRunOutput들: 리포트, 시트, JUnit, CI)
  P-->>U: 통과와 실패 수, 종료 코드
```

- 규칙 실행기(`RuleRunner`)는 코루틴이다. 러너에서는 끝까지 그냥 돌리고(`while (run.MoveNext())`), 요청은 응답이 올 때까지 막고 기다린다. 에디터의 Rules 창은 같은 코드를 게임 프레임에 맞춰 돌린다.
- 에이전트는 요청을 받는 스레드와 처리하는 스레드가 다르다. 받는 스레드가 프레임을 큐에 넣고, 메인 스레드의 `Update`가 하나씩 꺼내 코루틴으로 처리한다. 탭은 여러 프레임에 걸치기 때문이다.

### 4.2 `tap`이 누르기 전에 보는 것

```mermaid
flowchart TD
  start([tap 요청]) --> input{"새 입력이<br/>켜진 프로젝트인가"}
  input -- 아니오 --> noinput[no_input]
  input -- 예 --> find{"셀렉터에 걸리는<br/>요소가 하나인가"}
  find -- 없음 --> wait{"제한 시간이<br/>남았나"}
  find -- 여럿 --> ambiguous[ambiguous]
  find -- 하나 --> visible{"화면 안이고 보이고<br/>입력을 받는가"}
  visible -- 아니오 --> wait
  visible -- 예 --> module{"uGUI이면 EventSystem과<br/>새 입력 모듈이 있나"}
  module -- 아니오 --> noinput
  module -- 예 --> hit{"그 자리의 맨 위 요소가<br/>대상인가"}
  hit -- 아니오 --> wait
  hit -- 예 --> inject[터치를 넣는다]
  inject --> done([응답: 누른 자리])
  wait -- "예: 다음 프레임에" --> find
  wait -- 아니오 --> fail[not_found 또는 not_tappable]
```

### 4.3 예외, 크래시, 프리징

```mermaid
sequenceDiagram
  autonumber
  participant P as Program
  participant C as AgentClient
  participant T as GameTarget
  participant G as 게임과 에이전트
  participant B as BugStore
  Note over G: 생존 신호는 타이머 스레드가 보낸다.<br/>메인 스레드가 멈춰도 계속 가고 프레임 번호만 멈춘다
  G-->>C: evt heartbeat (프레임 번호)
  alt 코드의 예외
    G-->>C: evt exception (메시지, 스택)
    C->>C: Exceptions에 쌓음
    P->>P: 규칙이 끝난 뒤 실패로 (다시 돌리지 않음)
  else 크래시
    G--xC: 연결이 끊김
    C-->>P: AgentLostException(crash)
  else 프리징
    G-->>C: heartbeat의 프레임 번호가 그대로
    C-->>P: AgentLostException(freeze)
    P->>T: LooksCrashed()
    T-->>P: 로그에 크래시 흔적이 있으면 crash로 바꿈
  end
  opt 러너가 띄운 게임일 때
    P->>T: Stop(로그 이름, 크래시인지)
    T-->>P: 저장한 로그의 경로
    P->>T: Launch()
  end
  P->>B: RecordAuto(결과)
  B-->>P: 새 버그, 또는 같은 버그의 횟수 +1
```

### 4.4 자동 탐색 (`qaplay explore`)

```mermaid
sequenceDiagram
  autonumber
  participant E as Explore
  participant St as IExploreStrategy
  participant C as AgentClient
  participant G as 게임과 에이전트
  participant B as BugStore
  loop 누를 횟수가 남은 동안
    E->>C: reset, seed (처음 상태로)
    loop 깊이 한도까지
      E->>C: dump
      C-->>E: 화면의 요소
      E->>E: 후보 = 보이고 입력을 받는 것 - 누르지 않을 요소
      E->>St: Pick(화면, 후보)
      St-->>E: 하나
      E->>C: tap
      alt 눌리지 않음
        E->>E: 이 화면에서 다시 고르지 않음
      else 눌림
        E->>St: Tapped(화면, 요소)
      end
      break 예외, 크래시, 프리징
        E->>E: 찾음
      end
    end
    opt 찾았으면
      E->>C: 확인: 처음 상태에서 그대로 다시 돌림
      loop 줄이기: 탭을 덩어리로 빼 보며
        E->>C: 처음 상태에서 다시 돌림
      end
      E->>E: 경로를 규칙 파일로 저장
      E->>B: 재현된 것만 RecordAuto
    end
  end
```

- `qaplay bugs explore 번호`는 같은 탐색에 "찾던 것인지" 묻는 함수 하나를 더 준 것이다(`Explore.Look`). 찾던 것을 만나면 멈추고, 그 경로를 그 버그의 재현 스텝으로 둔다.

### 4.5 새 프로젝트에 설치한다

```mermaid
sequenceDiagram
  autonumber
  actor U as 사용자
  participant PM as Package Manager
  participant ED as 설정 화면
  participant IN as QaplayRunnerInstall
  participant GH as GitHub 릴리스
  participant R as 러너
  U->>PM: Git 주소로 패키지 설치
  PM-->>U: 패키지와 의존 패키지
  U->>ED: Project Settings > qaplay
  ED->>ED: 러너를 찾음 (고른 것, 환경 변수, 저장소의 빌드, 설치된 것, PATH)
  U->>ED: 설치
  ED->>IN: Install()
  IN->>GH: v버전/qaplay-runner-플랫폼.zip
  GH-->>IN: 묶음
  IN->>GH: .sha256
  IN->>IN: 체크섬이 맞으면 사용자 폴더에 풂
  U->>ED: 입력 켜기 (필요하면)
  U->>ED: 샘플 가져오기 (선택)
  ED->>R: qaplay settings (러너로 설정 확인)
  R-->>ED: 지금 쓰이는 값과 문제
```

### 4.6 버그의 상태

```mermaid
stateDiagram-v2
  [*] --> open: 러너가 올림(예외, 크래시, 프리징)<br/>테스터의 제보, 탐색이 찾음
  open --> resolved: 고쳤다고 표시 (bugs set)
  resolved --> verified: 회귀 규칙이 통과 (bugs verify)
  resolved --> open: 회귀 규칙이 실패
  verified --> closed: 닫음
  verified --> open: 다시 남 (regression)
  closed --> open: 다시 남 (regression)
  open --> open: 다시 남 (횟수 +1)
```

## 5. 코드가 있는 곳

| 영역 | 위치 | 파일 | 줄 |
|---|---|---|---|
| 러너 | `runner/*.cs` | 28 (자체 검사 7 포함) | 8,378 (자체 검사 1,964) |
| 러너의 모듈 | `runner/modules/` | 7 | 2,047 |
| 패키지: 런타임 | `unity/Packages/com.qaplay.core/Runtime` | 42 | 5,376 |
| 패키지: 에디터 | `unity/Packages/com.qaplay.core/Editor` | 19 | 3,433 |
| Python 클라이언트 | `python/qaplay` | 1 | 224 |
| PlayMode 테스트 | `unity/Assets/Tests` | 26 | 5,604 |
| 샘플 | `unity/Assets/Sample` (사본: 패키지의 `Samples~/Shop`) | | |

### 러너

| 파일 | 맡은 일 |
|---|---|
| `Program.cs` | 시작점. 설정과 모듈을 읽어 명령으로 나눈다. `run`의 실행 루프(`Execute`, `Attempt`, `Recover`), 작은 명령들(`dump`, `values`, `layout`, `memory`, `frames`, `device`, `serve`, `devices`), 인자(`Args`), 결과(`Outcome`), JUnit |
| `Settings.cs` | `qaplay.json`을 읽고 확인해 명령의 값으로 넣는다. `qaplay settings` |
| `AgentClient.cs` | 에이전트와의 연결 하나. 프레임 읽고 쓰기, 요청과 응답, 이벤트로 예외와 프리징 알아채기 |
| `GameLink.cs` | 누가 접속을 거는지. 토큰(`qaplay token`) |
| `Targets.cs`, `Ios.cs`, `Adb.cs` | 실행 대상과 기기 도구 |
| `Device.cs` | OS에서 읽는 지표(CPU, PSS, 발열, 배터리) |
| `Outputs.cs`, `Reports.cs`, `Ci.cs`, `Dashboard.cs` | 실행 결과를 남기는 곳들, 리포트 저장소와 보관 기한, 대시보드 |
| `Bugs.cs`, `Issues.cs` | 버그 저장소와 명령, 이슈 관리 도구와 맞추기 |
| `Sheet.cs`, `SheetProviders.cs`, `SheetSetup.cs` | TC 시트 |
| `Explore.cs` | 자동 탐색과 전략 |
| `Exceptions.cs` | 배치 문제의 예외 목록 |
| `Relay.cs` | Python 스크립트의 접속을 게임으로 옮긴다(`qaplay serve`) |
| `Modules.cs` | 모듈 읽기 |
| `SelfTest*.cs` | 자체 검사(`qaplay selftest`). 가짜 게임, 가짜 도구 |

### 패키지: 런타임

| 어셈블리 | 폴더 | 맡은 일 |
|---|---|---|
| `Qaplay.Api` | `Runtime/Api` | 게임 코드가 부르는 것: `GameValues`, `GameReset`, `Mocks`, `PluginCalls`, `ImageLoads`, `QaplayId`, `QaplayElement` |
| `Qaplay.Core` | `Runtime` | 규칙(`RuleReader`, `RuleRunner`, `RuleChecker`, `RuleRecorder`), 요소(`UiNode`, `UiFinder`, `UiWait`), UI 어댑터의 인터페이스와 `UiSystem`, `Json`, 에이전트가 읽는 설정(`AgentSettings`) |
| `Qaplay.Injection` | `Runtime/Injection` | `TouchInjector`: 가상 터치스크린에 터치를 넣는다 |
| `Qaplay.UGUI` | `Runtime/UGUI` | uGUI: 요소 읽기, 가려짐 검사, 배치 검사, 잔상, 조작 기록 |
| `Qaplay.UIToolkit` | `Runtime/UIToolkit` | UI Toolkit: 같은 일 |
| `Qaplay.Agent` | `Runtime/Agent` | `AgentServer`(연결, 스레드, 생존 신호), `AgentSession`(명령 19개), `AgentLinks`, `BugReporter`와 `BugTrigger`, `FrameMeter`, `MemoryReader` |

### 패키지: 에디터

| 파일 | 맡은 일 |
|---|---|
| `QaplaySettingsProvider.cs`와 `QaplaySettings*.cs` 7개 | Project Settings > qaplay. 클래스 하나를 페이지별 파일로 나눴다(`partial`). `QaplaySettingsIssues.cs`만 따로 된 클래스다 |
| `QaplayRunner.cs`, `QaplayRunnerInstall.cs` | 러너를 찾아 부르기, 릴리스에서 받아 설치하기 |
| `QaplayInput.cs`, `QaplaySample.cs` | 입력 설정 보고 고치기, 샘플 가져오고 지우기 |
| `SheetSetupView.cs` | TC 시트를 잇는 화면 |
| `RulesWindow.cs`, `DumpMenu.cs` | 규칙 기록과 실행 창, UI 트리 찍기 |
| `AgentSettingsBuild.cs`, `ReleaseBuildCheck.cs` | QA 빌드에 설정 넣기, 출시 빌드에 에이전트가 들어갔는지 확인 |

## 6. 구조에서 본 것

코드를 읽으며 본, 다듬을 때 먼저 볼 만한 곳이다. 지금 고친 것은 없다.

| 본 것 | 근거 | 왜 문제인가 |
|---|---|---|
| `Program.cs`에 일이 너무 많다 | 909줄에 타입 넷(`Program`, `Args`, `Outcome`, `Junit`)과 명령 열 개 남짓 | 실행 루프를 고치려면 인자 처리와 작은 명령들이 든 파일을 연다 |
| 러너의 파일들이 `Program`을 되부른다 | `Explore` 5곳, `Reports` 4곳, `Exceptions` 3곳 등 12개 파일이 `Program.Connect`, `Program.PrintJson`, `Program.Recover`를 쓴다 | `Program`이 그것들을 부르고 그것들이 `Program`을 부른다(서로 물림). 연결과 출력을 맡는 것이 따로 없다 |
| 한 파일에 여러 일이 들어 있다 | `Sheet.cs`(설정, 저장소, CSV, 표, 명령), `Ios.cs`(도구, 프로세스, 대상), `Explore.cs`(전략과 탐색), `Bugs.cs`(저장소와 명령) | 파일 이름으로 찾기 어렵다 |
| `AgentSession`이 명령 19개를 `switch` 하나로 처리한다 | 400줄 | 명령을 더할 때마다 같은 메서드가 길어진다 |
| 전역 상태가 많다 | `UiAdapters`, `UiRecording`, `GameValues`, `FrameMeter` 등 정적 클래스 | 게임 하나에 에이전트 하나라 동작에는 문제가 없지만, 테스트끼리 상태가 이어진다 |
| 자체 검사가 러너 본체에 들어 있다 | `SelfTest*.cs` 1,964줄이 배포되는 실행 파일에 포함된다 | 배포물에 검사 코드가 든다. 대신 설치된 러너로 `qaplay selftest`를 돌려 볼 수 있다 |
| 러너에 `IUiAdapter`의 빈 껍데기가 있다 | `runner/Explore.cs` 맨 위 | 함께 쓰는 `UiNode`가 어댑터 형식을 알고 있어서 생겼다. `UiNode`에서 어댑터를 떼면 없어진다 |
| 설정 화면이 클래스 하나다 | `partial` 파일 8개, 합쳐 1,436줄 | 페이지끼리 필드를 함께 쓴다 |

잘 지켜진 것

- 고르는 조건문이 한곳에만 있다: 실행 대상은 `GameTarget.From`, 연결은 `GameLink.From`, 출력은 `RunOutputs.For`, 전략은 `ExploreStrategies.From`.
- 규칙과 요소를 다루는 코드가 러너와 게임에서 한 벌이다.
- 러너 본체에 외부 라이브러리가 없다. 라이브러리는 모듈 안에만 있다.
- 에디터의 창이 러너의 일을 다시 만들지 않는다.
