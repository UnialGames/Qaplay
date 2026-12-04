# 구조

qaplay가 어떻게 나뉘어 있고, 무엇이 무엇을 부르며, 코드가 어디에 있는지를 적는다. 도식은 UML이다. 그림은 `scripts/draw_architecture.py`가 그린다(구조가 바뀌면 그 스크립트를 고치고 다시 돌린다).

- 상태(2026-12-04): `main`(v0.1.0 뒤)의 코드를 읽고 세어서 적었다. 줄 수와 파일 수는 그날의 값이다
- 무엇을 왜 그렇게 정했는지는 [작업 계획](plan.md)에, 메시지의 형식은 [프로토콜](../protocol/README.md)에 있다. 이 문서는 그 결과로 생긴 모양만 적는다

## 1. 한눈에

![PC의 러너와 게임 안의 에이전트가 TCP로 이야기하고, 러너는 설정 파일과 모듈과 결과 폴더를 쓰며, 에디터는 설정을 쓰고 러너를 부르고 릴리스에서 러너를 받는다](architecture/01-overview.svg)

- 판정은 러너가 하고 조작은 에이전트가 한다. 에이전트는 시키는 일(요소 읽기, 누르기, 기다리기, 재기)만 하고, 무엇이 통과인지 모른다.
- 에디터의 창은 시트나 Jira에 직접 닿지 않는다. 러너를 명령으로 불러 그 결과를 보여 준다. 같은 일을 두 벌로 만들지 않으려는 것이다.
- 러너 본체는 외부 라이브러리를 쓰지 않는다. 라이브러리가 필요한 연동은 모듈로 따로 둔다.

## 2. 어셈블리와 의존

![패키지의 어셈블리 일곱과 러너, 모듈의 약속, 모듈 셋의 의존. 에이전트는 UI 어댑터를 참조하지 않고, 러너는 패키지의 파일 아홉을 같이 쓰며, 모듈은 공개된 약속만 참조한다](architecture/02-assemblies.svg)

어셈블리와 의존. 점선 화살표는 의존(참조)이다. Editor는 Core도, UGUI와 UIToolkit은 Api도 직접 참조한다(선은 줄였다).

- `Qaplay.Api`만 출시 빌드에도 들어간다. 그 안의 함수는 `[Conditional("QAPLAY")]`라 출시 빌드에서는 호출이 사라진다. 나머지 런타임 어셈블리는 `QAPLAY` 심벌이 있거나 에디터일 때만 컴파일된다.
- 에이전트는 UI 어댑터의 어셈블리를 참조하지 않는다. 어댑터가 읽힐 때 스스로 등록한다(`UiAdapters.Register`). 그래서 UI 시스템을 더해도 에이전트를 고치지 않는다.
- 러너는 패키지의 파일 9개를 경로로 끌어다 같이 컴파일한다(`runner/qaplay.csproj`, `Json.cs`는 `runner/contract`). 규칙을 읽고 실행하는 코드, 요소를 찾는 코드, 설정의 선택지와 기본값과 범위(`SettingsSchema.cs`)가 양쪽에서 한 벌이다. 에디터의 설정 화면은 러너를 부르지 않고 이 파일로 그린다: 러너가 설치되기 전에도 그려져야 하기 때문이다.
- 모듈은 공개된 약속(`qaplay.contract`)만 참조하고, 러너는 모듈을 참조하지 않는다. 러너가 실행될 때 옆 폴더(`modules/이름`)에서 읽는다(`Modules.cs`). 약속과 모듈을 만드는 법은 [모듈 만들기](modules.md)에 있다.
- 모듈의 자체 검사(`modules/이름/selftest`)만 러너의 안을 본다(`InternalsVisibleTo`). 코어와 모듈을 함께 거치는 검사이기 때문이다.

## 3. 갈아 끼우는 자리

종류가 여럿일 수 있는 것은 인터페이스나 추상 클래스로 빼 두었고, 무엇을 쓸지는 설정에서 고른다. 고르는 조건문은 `From`이나 `For` 한곳에만 있다.

![러너의 갈아 끼우는 자리 일곱: 실행 대상, iOS 도구, 연결 방향, 결과 출력, 탐색 전략, 시트, 이슈 관리 도구와 그 구현들](architecture/03-runner-classes.svg)

러너의 갈아 끼우는 자리. 빈 세모는 상속(실선)과 구현(점선)이다.

게임 쪽에도 둘이 있다.

![게임 쪽의 갈아 끼우는 자리 둘: 연결을 얻는 방법과 UI 어댑터. 서버는 연결을 얻어 세션을 만들고, 세션은 UI 시스템에 요소를 묻고 터치를 넣는다](architecture/04-game-classes.svg)

게임 쪽의 갈아 끼우는 자리. 빈 마름모는 여럿을 가진다는 뜻이다.

| 자리 | 구현 | 고르는 곳 | 파일 |
|---|---|---|---|
| 실행 대상 | 붙기만, PC 빌드, Android, iOS | 설정의 `target`, `--app`, `--device`, `--platform` | `runner/Platform.cs`(종류마다 하나), `runner/Targets.cs`, `runner/Ios.cs`. 에디터의 짝은 `Editor/TargetKind.cs` |
| 연결 방향 | 러너가 접속, 게임이 접속 | 설정의 `connect` | `runner/GameLink.cs`, `Runtime/Agent/AgentLinks.cs` |
| UI 시스템 | uGUI, UI Toolkit | 설정의 `ui` | `Runtime/UGUI`, `Runtime/UIToolkit` |
| 결과 출력 | 리포트, 시트, JUnit, GitHub Actions | 설정과 명령줄 | `runner/Outputs.cs` |
| 탐색 전략 | 덜 눌러 본 것 먼저, 무작위 | 설정의 `explore.strategy` | `runner/Explore.cs` |
| 시트 | CSV, Excel, Google Sheets | 설정의 `sheet.type` | `runner/SheetProviders.cs`, 모듈 |
| 이슈 관리 도구 | Jira | 설정의 `issues.type` | `runner/Issues.cs`, 모듈 |
| iOS 도구 | Xcode의 도구 | (하나뿐) | `runner/Ios.cs` |

## 4. 흐름

### 4.1 규칙 하나를 돌린다 (`qaplay run`)

![qaplay run이 게임을 띄워 붙고, 규칙의 명령마다 에이전트에 요청해 응답을 받고, 끝나면 결과를 남기는 순서](architecture/05-run-sequence.svg)

규칙 하나를 돌리는 순서. 실선은 부름, 점선은 돌아오는 답이다.

- 규칙 실행기(`RuleRunner`)는 코루틴이다. 러너에서는 끝까지 그냥 돌리고(`while (run.MoveNext())`), 요청은 응답이 올 때까지 막고 기다린다. 에디터의 Rules 창은 같은 코드를 게임 프레임에 맞춰 돌린다.
- 에이전트는 요청을 받는 스레드와 처리하는 스레드가 다르다. 받는 스레드가 프레임을 큐에 넣고, 메인 스레드의 `Update`가 하나씩 꺼내 코루틴으로 처리한다. 탭은 여러 프레임에 걸치기 때문이다.

### 4.2 `tap`이 누르기 전에 보는 것

![tap이 누르기 전에 차례로 보는 것: 새 입력이 켜졌는지, 요소가 하나인지, 보이고 입력을 받는지, uGUI의 입력 모듈이 맞는지, 그 자리의 맨 위가 대상인지. 아직 안 되면 제한 시간까지 프레임마다 다시 본다](architecture/06-tap-activity.svg)

tap이 누르기 전에 보는 것. 둥근 끝은 오류 코드로 끝나는 자리다.

### 4.3 예외, 크래시, 프리징

![예외는 이벤트로, 크래시는 끊긴 연결로, 프리징은 멈춘 프레임 번호로 알아채고, 러너가 띄운 게임이면 로그를 챙겨 다시 띄운 뒤 버그로 올리는 순서](architecture/07-failure-sequence.svg)

### 4.4 자동 탐색 (`qaplay explore`)

![자동 탐색이 처음 상태에서 화면을 읽고 전략이 고른 요소를 누르기를 되풀이하다가, 문제를 찾으면 다시 돌려 확인하고 줄여서 저장하고 버그로 올리는 순서](architecture/08-explore-sequence.svg)

- `qaplay bugs explore 번호`는 같은 탐색에 "찾던 것인지" 묻는 함수 하나를 더 준 것이다(`Explore.Look`). 찾던 것을 만나면 멈추고, 그 경로를 그 버그의 재현 스텝으로 둔다.

### 4.5 새 프로젝트에 설치한다

![새 프로젝트에서 패키지를 설치하고, 설정 화면의 설치 버튼이 릴리스에서 러너 묶음을 받아 체크섬을 확인해 풀고, 입력을 켜고 샘플을 가져오는 순서](architecture/09-install-sequence.svg)

### 4.6 버그의 상태

![버그의 상태: open에서 고쳤다고 표시하면 resolved, 회귀 규칙이 통과하면 verified, 닫으면 closed. 다시 나면 어느 상태에서든 open으로 돌아오고 verified나 closed였으면 regression으로 표시된다](architecture/10-bug-states.svg)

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
| `Program.cs` | 시작점. 설정과 모듈을 읽어 명령으로 나눈다. `run`의 규칙 목록 돌리기(`Execute`), 작은 명령들(`dump`, `values`, `layout`, `memory`, `frames`, `device`, `serve`, `devices`), 인자(`Args`), 결과(`Outcome`), JUnit |
| `GameSession.cs` | 게임 하나와의 세션: 대상, 지금의 연결, 잃었을 때의 복구(`Lost`). 명령의 값에서 만드는 곳은 `GameSession.From` 하나다. `run`과 탐색이 같이 쓴다 |
| `RuleRun.cs` | 규칙 파일 하나를 다시 돌리기까지 돌린다: 시도, 예외 모으기, 실패한 화면, 복구 |
| `Settings.cs` | `qaplay.json`을 읽고 확인해 명령의 값으로 넣는다. `qaplay settings` |
| `AgentClient.cs` | 에이전트와의 연결 하나. 프레임 읽고 쓰기, 요청과 응답, 이벤트로 예외와 프리징 알아채기 |
| `GameLink.cs` | 누가 접속을 거는지. 토큰(`qaplay token`) |
| `Platform.cs` | 대상의 종류(editor, pc, android, ios)마다 하는 일: 설정을 명령의 값으로 옮기기, 대상 만들기, 기기 목록, `settings`의 점검. 종류의 이름으로 가르는 곳은 여기뿐이다. 이름 목록은 `SettingsSchema.TargetKinds`와 같다(자체 검사) |
| `Targets.cs`, `Ios.cs`, `AndroidTools.cs` | 실행 대상과 기기 도구. Android와 iOS 모두 도구(`AndroidTools`, `IosTools`)를 생성자로 받아, 자체 검사는 가짜 도구로 띄우기와 크래시 판정을 본다 |
| `Device.cs` | OS에서 읽는 지표(CPU, PSS, 발열, 배터리) |
| `Outputs.cs`, `Reports.cs`, `Ci.cs`, `Dashboard.cs` | 실행 결과를 남기는 곳들, 리포트 저장소와 보관 기한, 대시보드 |
| `Bugs.cs`, `Issues.cs` | 버그 저장소와 명령, 이슈 관리 도구와 맞추기 |
| `Sheet.cs`, `SheetProviders.cs`, `SheetSetup.cs` | TC 시트 |
| `Explore.cs` | 자동 탐색과 전략. 세션, 전략, 버그 저장소를 생성자로 받는다(조립은 `Explore.Run`) |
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
| `SettingsPage.cs`와 `*Page.cs` 6개 | Project Settings > qaplay. 페이지마다 `SettingsPage`를 이은 클래스 하나(시작하기, 게임과 실행, TC 시트, 결과와 리포트, 버그, 배치 검사 예외) |
| `TargetKind.cs` | 실행 대상의 종류마다 화면에 보이는 말과 Unity의 빌드 대상. 화면에서 종류의 이름으로 가르는 곳은 여기뿐이다(러너의 `Platform.cs`의 짝) |
| `SettingsData.cs`, `StartChecklist.cs`, `DashboardProcess.cs` | 설정 화면에서 화면이 아닌 일: 설정 파일 읽고 쓰기, QA 빌드 심벌, 러너 응답 읽기, 시작하기의 판정, 대시보드 프로세스. 테스트(`Assets/Tests/Editor`)가 직접 부른다 |
| `ConnectSection.cs`, `QaplayConnect.cs` | 연동 화면(TC 시트, 버그를 올릴 곳): 러너에게 다음 단계를 묻고(`qaplay connect`) 받은 대로 그린다 |
| `QaplayRunner.cs`, `QaplayRunnerInstall.cs` | 러너를 찾아 부르기, 릴리스에서 받아 설치하기 |
| `QaplayInput.cs`, `QaplaySample.cs` | 입력 설정 보고 고치기, 샘플 가져오고 지우기 |
| `RulesWindow.cs`, `DumpMenu.cs` | 규칙 기록과 실행 창, UI 트리 찍기 |
| `AgentSettingsBuild.cs`, `ReleaseBuildCheck.cs` | QA 빌드에 설정 넣기, 출시 빌드에 에이전트가 들어갔는지 확인 |

## 6. 구조에서 본 것

코드를 읽으며 본, 다듬을 때 먼저 볼 만한 곳이다. 지금 고친 것은 없다. 그 뒤에 코드 전체를 SOLID 기준으로 읽은 결과와 정리하는 순서는 [정리 계획](refactoring.md)에 있다.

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
