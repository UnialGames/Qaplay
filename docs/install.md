# 설치와 배포

새 Unity 프로젝트에 qaplay를 넣어 쓰는 방법과, 그러려면 저장소 쪽에서 무엇을 내야 하는지를 적는다.

- 상태(2026-12-05): 릴리스는 `v0.1.0`(2026-12-02, 첫 릴리스)과 `v0.2.0`(2026-12-04, [정리 계획](refactoring.md)을 마친 main), `v0.3.0`(2026-12-05, [Notion](bugs.md#10-notion) 모듈), `v0.4.0`(2026-12-05, 시작하기의 진단 복사, 러너를 스스로 받는 실행 스크립트)이다(Windows, Linux, Mac 두 가지). 빈 프로젝트에 아래 주소로 설치해 러너 받기, 입력 켜기, 샘플 실행까지 Windows에서 확인했다([작업 계획](plan.md) 12단계)
- 아직 확인하지 못한 것은 4절에 있다(Mac과 Linux에서의 실행, 사람이 버튼을 눌렀을 때의 화면)

## 1. 새 프로젝트에 설치하기

1. Unity의 Package Manager에서 "Install package from git URL"에 다음을 넣는다.

   ```
   https://github.com/UnialGames/Qaplay.git?path=unity/Packages/com.qaplay.core#v0.4.0
   ```

   Input System과 uGUI 패키지, 필요한 Unity 모듈은 함께 받아진다. Unity 6.3(6000.3) 이상이어야 한다.
   이 PC에 Git이 깔려 있어야 한다(Unity가 Git으로 받는다). 없으면 Package Manager가 Git을 찾지 못했다고 하고 멈춘다: Git을 깔고 Unity를 다시 연다.
   끝의 `#v0.4.0`은 릴리스의 버전이다. 빼면 개발 중인 main을 받는데, 그 버전의 러너가 아직 릴리스되지 않았을 수 있다.
   패키지를 넣으면 Unity가 먼저 "Input System native platform backend not enabled" 창을 띄울 수 있다(Unity의 창이다). "Don't Enable"을 누르고 아래 3의 "켜기"로 켠다: "켜기"는 옛 입력도 함께 두는 Both로 바꾸고, Unity의 "Enable Restart"는 새 입력만 남긴다.
   Git으로 받은 패키지는 읽기 전용이다. qaplay가 만드는 것(설정, 결과, 실행 스크립트)은 모두 프로젝트 폴더에 쓴다.

2. Project Settings > qaplay를 연다. 맨 위 "qaplay 러너" 줄의 **설치**를 누른다.

   - 이 패키지와 같은 버전의 러너(약 40 MB)를 받아 사용자 폴더에 푼다. 받는 동안 진행을 보여 주고, 그만둘 수 있다.
   - .NET이 묶음에 들어 있어 따로 설치할 것이 없다. 시트, Jira, Notion 모듈도 함께 들어 있다.
   - 한 번 받으면 이 PC의 다른 프로젝트도 같은 버전은 그대로 쓴다.

3. 그 아래 "입력" 줄이 "할 일"이면 버튼을 누른다(아래).

4. 자기 게임에 붙이기 전에 먼저 해 보려면 "샘플" 줄의 **해 보기**를 누른다(아래).

5. 같은 화면의 목록을 위에서부터 따라간다(게임을 어디서 돌릴지, 규칙 폴더 등). 규칙은 qaplay > Run(실행 창)에서 돌린다.

6. 터미널이나 CI에서 부르려면 "터미널과 CI" 줄의 **만들기**를 누른다. 프로젝트 폴더에 `qaplay.cmd`와 `qaplay`가 생겨, 그 폴더에서 PATH 없이 `qaplay run`을 쓸 수 있다. 스크립트에는 패키지 버전만 들어 있고 이 PC의 경로는 없어 저장소에 넣는다. 그 버전의 러너를 사용자 폴더(`.qaplay/runner/버전`)에서 부르고, 없으면(빌드 서버처럼) 처음 한 번 릴리스에서 받아 체크섬을 확인하고 그곳에 푼다. Windows는 PowerShell로, Mac과 Linux는 `curl`과 `unzip`으로 받는다. 다른 러너를 쓰려면 환경 변수 `QAPLAY_RUNNER`, 다른 곳에서 받으려면 `QAPLAY_RELEASES`([CI](ci.md) 2절). 패키지를 올리면 시작하기가 "다시 만들기"를 할 일로 보인다.

샘플로 먼저 해 보기

패키지에 작은 상점 화면과 규칙이 들어 있다. "해 보기"를 누르면 `Assets/Samples/qaplay Core/버전/Sample shop`에 복사하고(Package Manager의 Samples에서 가져오는 것과 같다), Play를 켜고, 실행 창에서 그 규칙 다섯을 돌린다. 다섯 개가 통과한다.

- 샘플 실행은 시트와 이슈 관리 도구에 남기지 않는다(팀의 시트를 샘플 결과로 채우지 않게). 결과는 실행 창과 리포트 폴더에만 남는다.
- 실행 창의 **멈추기**는 돌던 규칙을 그만두고 끝난 것까지의 결과를 남긴다. Play를 꺼도 버그로 남지 않는다(게임이 꺼진 것으로 본다).
- 터미널로도 같다: `qaplay run "Assets/Samples/qaplay Core/0.4.0/Sample shop/Rules"`.
- `BuggyRules`는 샘플에 일부러 심어 둔 버그를 잡는 규칙이다. 여덟 개가 실패하는 것이 맞다.

- 샘플이 프로젝트에 있는 동안에는 Play를 누를 때마다 상점 화면이 게임 위에 뜬다. 다 해 봤으면 같은 줄의 "지우기"를 누른다. 그 안에서 고친 것도 함께 지워진다.
- TextMesh Pro의 기본 자료를 가져오지 않은 프로젝트에서도 그대로 돈다(그때는 샘플이 옛 Text로 글자를 낸다).

입력 설정

qaplay는 Input System의 가상 터치스크린에 터치를 넣는다. 게임이 그것을 읽지 않는 설정이면 넣어도 아무 일도 일어나지 않는다. 그런 상태를 시작하기의 "입력" 줄이 알려 주고 버튼으로 고친다.

| 상태 | 버튼이 하는 일 |
|---|---|
| 프로젝트의 새 입력이 꺼져 있다(Project Settings > Player > Active Input Handling이 옛 Input Manager뿐) | "켜기": Both로 바꾸고 에디터를 다시 시작한다. 옛 입력을 쓰는 코드는 그대로 돈다 |
| 설정은 바꿨는데 에디터를 다시 시작하지 않았다 | "다시 시작" |
| 열린 씬의 EventSystem이 새 입력을 읽지 않는 입력 모듈을 쓴다(`StandaloneInputModule`) | "바꾸기": `InputSystemUIInputModule`로 바꾼다. 바꾼 뒤 씬을 저장한다 |

- 화면이 보는 것은 열려 있는 씬뿐이다. 다른 씬은 열었을 때 확인한다.
- 화면을 보지 않고 실행해도 통과로 넘어가지 않는다. 탭이 전달되지 않는 상태면 에이전트가 누르지 않고 `no_input`으로 답해 그 규칙이 까닭과 함께 실패한다([프로토콜](../protocol/README.md)의 tap). 씬에 EventSystem이 없을 때도 같다.
- 빌드는 빌드할 때의 입력 설정을 따른다. 설정을 바꿨으면 다시 빌드한다.

## 2. 러너가 놓이는 곳

| 무엇 | 어디 |
|---|---|
| 설치된 러너 | 사용자 폴더의 `.qaplay/runner/버전/qaplay`(Windows는 `qaplay.exe`). 환경 변수 `QAPLAY_HOME`으로 `.qaplay`의 위치를 바꾼다 |
| 받아 오는 주소 | `https://github.com/UnialGames/Qaplay/releases/download/v버전/qaplay-runner-플랫폼.zip`과 그 옆의 `.sha256` |
| 플랫폼 | `win-x64`, `osx-arm64`, `osx-x64`, `linux-x64` |

- 에디터가 러너를 찾는 순서: Preferences > qaplay에서 직접 고른 것, 환경 변수 `QAPLAY_RUNNER`, 이 프로젝트 위쪽 폴더의 러너 빌드(qaplay 저장소 안에서 쓸 때), 설치된 러너, `PATH`.
- 받은 묶음은 체크섬(SHA-256)이 맞을 때만 설치한다. 체크섬 파일이 없거나 다르면 설치하지 않고 까닭을 알린다.
- 회사 안의 미러에서 받으려면 환경 변수 `QAPLAY_RELEASES`에 `.../releases/download`에 해당하는 주소를 준다.
- 다시 받으려면 Preferences > qaplay의 "다시 설치"를 누른다.
- 그 버전의 릴리스가 없으면 그렇다고 알린다. 브랜치에서 설치한 패키지는 릴리스보다 앞서 있을 수 있다. 그때는 저장소를 받아 러너를 빌드한다(`dotnet build runner -c Release`, .NET 10 SDK).

## 3. 릴리스 만들기(저장소를 관리하는 쪽)

러너와 Unity 패키지는 같은 버전으로 함께 낸다.

1. 버전을 올린다: `runner/qaplay.csproj`의 `Version`과 `unity/Packages/com.qaplay.core/package.json`의 `version`. 둘이 다르면 묶음을 만드는 스크립트가 멈춘다.
2. 그 버전의 태그를 올린다(`v0.4.0`). `.github/workflows/release.yml`이 OS마다 러너를 만들어 그 태그의 릴리스에 올린다.
3. 사용자는 패키지를 그 태그로 설치한다: 위 주소 끝에 `#v0.4.0`.

- 묶음은 `scripts/publish_runner.py 플랫폼`이 만든다(`dist/qaplay-runner-플랫폼.zip`, `.sha256`). 워크플로와 사람이 같은 스크립트를 쓴다.
- Mac용은 Mac에서 만든다. 실행 파일의 서명을 SDK가 Mac에서만 넣고, 서명이 없으면 Apple Silicon에서 실행되지 않는다.
- GitHub가 Mac 러너를 제때 배정하지 못해 작업 하나가 실패할 수 있다(첫 릴리스에서 Intel Mac용이 15분을 기다리다 실패했다). 그 작업만 다시 돌리면 된다: Actions의 그 실행에서 "Re-run failed jobs". 같은 태그로 다시 돌려도 올라간 파일은 그대로 덮어쓴다.
- 빌드 서버는 러너를 빌드하는 대신 릴리스의 묶음을 받아 풀어 써도 된다.

- 샘플을 고쳤으면 `python scripts/sync_sample.py`로 패키지 안의 사본을 맞춘다. 원본은 `unity/Assets/Sample`이고, 설치한 사람이 받는 것은 패키지의 `Samples~/Shop`이다. 맞추지 않으면 PlayMode 테스트가 알린다.

## 4. 확인한 것과 아직인 것

- 확인(Windows): 묶음 만들기(38.6 MB), 묶음을 푼 러너가 혼자 도는지(`selftest ok`, 모듈 셋), 빈 프로젝트에 Git 주소로 설치, 가짜 릴리스 서버로 설치 버튼의 함수(되는 경우와 안 되는 경우 넷), 설치된 러너로 버튼 누르기
- 확인(Windows, 빈 프로젝트): 샘플을 가져와 그 규칙을 설치된 러너로 돌리기(통과 5, 버그를 잡는 8은 실패), Unity 모듈을 하나도 적지 않은 프로젝트에서의 컴파일, Unity 6000.6.7f1에서의 설치와 탭
- 확인(Windows, 빈 프로젝트): 옛 입력뿐일 때, 옛 입력 모듈일 때, EventSystem이 없을 때 규칙이 `no_input`으로 실패하는지. "켜기"의 함수로 입력 설정이 바뀌는지
- 확인(실제 릴리스 `v0.1.0`, Windows): 워크플로가 네 플랫폼의 묶음을 올렸다. 빈 프로젝트에 GitHub 주소(`#v0.1.0`)로 설치하고, 설치 버튼의 함수로 GitHub에서 러너를 받고(36 MB, 6.4초), 입력을 켜고, 샘플을 가져와 그 규칙을 돌렸다(통과 5, 버그를 잡는 8은 실패)
- 확인(실제 릴리스 `v0.2.0`, Windows, 2026-12-04): 같은 길을 `#v0.2.0`으로 다시 돌렸다. 러너 받기 6.2초, 그 러너가 `0.2.0`을 알렸고, 연동 화면이 묻는 `connect`가 네 종류(csv, xlsx, google, jira) 모두 첫 화면을 냈다. 샘플은 `0.2.0` 폴더로 들어와 통과 5, 버그를 잡는 8은 실패
- 확인(실제 릴리스 `v0.3.0`, Windows, 2026-12-05): 같은 길을 `#v0.3.0`으로. 러너 받기 6.9초, 그 러너가 `0.3.0`과 모듈 `notion`을 알렸고, 연동 화면의 `connect`가 다섯 종류(csv, xlsx, google, jira, notion) 모두 첫 화면을 냈다. 샘플은 `0.3.0` 폴더로 들어와 통과 5, 버그를 잡는 8은 실패. Notion으로 버그를 보내고, 완료를 읽고, 다시 열기까지는 실제 Notion 워크스페이스로 따로 확인했다([버그 §10](bugs.md#10-notion))
- 확인(실제 릴리스 `v0.4.0`, Windows, 2026-12-05): 같은 길을 `#v0.4.0`으로. 러너 받기 5.4초, 러너 `0.4.0`과 모듈 넷, `connect` 다섯 종류, 샘플 통과 5와 실패 8은 0.3.0과 같다. "터미널과 CI"의 만들기가 `qaplay.cmd`를 만들었고(둘째 줄 `rem qaplay-script 0.4.0`), 진단 글에 버전과 모듈이 나오고 사용자 폴더는 `~`로 줄었다. 그 프로젝트에서 러너가 없는 사용자 폴더(`QAPLAY_HOME`)로 `.\qaplay.cmd version`을 부르자 GitHub 릴리스에서 받아 체크섬을 확인하고 `0.4.0`을 답했다(2.8초, 다음 부름은 받지 않고 0.4초). Mac과 Linux의 `qaplay`는 Git Bash에서 가짜 릴리스로만 확인했다
- 아직: Mac과 Linux에서 받은 묶음이 실행되는지(올라가기만 했다), 버튼을 사람이 눌렀을 때의 진행 창, .NET이 없는 PC에서의 실행, 시작하기의 "입력"과 "샘플" 줄이 그려진 모습과 에디터를 다시 시작하는 것, 옛 입력뿐인 설정으로 만든 빌드
