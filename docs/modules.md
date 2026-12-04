# 모듈 만들기

러너가 모르는 시트, 이슈 관리 도구, 명령은 모듈로 더한다. 묶음에 든 Excel, Google Sheets, Jira, Notion도 모두 모듈이다. 모듈은 러너의 공개된 약속(`qaplay.contract.dll`)만 참조한다. 러너 본체는 고치지 않는다.

## 1. 약속

`qaplay.contract.dll`은 러너 폴더에 있다. 그 안의 형(네임스페이스 `Qaplay.Runner`):

| 형 | 무엇을 더하나 |
|---|---|
| `IModuleCommand` | 명령 하나(`qaplay 무리 이름`). `Options`로 받는 옵션의 이름을 내놓는다. 내놓지 않은 옵션은 러너가 거절한다 |
| `ISheetProvider` | 시트의 종류(설정의 `sheet.type`). 종류 전용 설정은 `SheetConfig.Value(이름)`으로 읽는다 |
| `IIssueTracker` | 이슈 관리 도구(설정의 `issues.type`) |
| `IConnectFlow` | 에디터의 연동 화면. 에디터가 다음 단계를 물으면(`ConnectRequest`) 단계와 입력 칸을 답한다(`ConnectPage`). 에디터는 받은 대로 그리기만 한다 |
| `IModuleSelfTest` | `qaplay selftest`가 부르는 검사(모듈 폴더의 `qaplay.이름.selftest.dll`에 둔다) |

함께 쓰는 것: `Args`(옵션), `SettingsFile`(프로젝트의 `qaplay.json`), `QaplayHome`(이 PC의 사용자 폴더, 로그인과 키를 둔다), `JsonOut.Print`(`--json`의 답), `UsageException`(잘못 부른 것을 알린다), `Json`.

러너는 모듈의 dll에서 위의 인터페이스를 구현한 형을 찾아 매개변수 없는 생성자로 만든다. 생성자가 예외를 던지면 그 모듈만 빠지고 까닭이 `qaplay modules`에 보인다.

## 2. 만들고 끼우기

예제가 `samples/module`에 있다(`qaplay bugs hello`).

```powershell
dotnet build samples/module -p:QaplayRunner=러너폴더
```

- `러너폴더`는 `qaplay` 실행 파일과 `qaplay.contract.dll`이 있는 폴더다. 에디터가 설치한 러너는 `~/.qaplay/runner/버전`에 있다.
- 만들어진 `qaplay.hello.dll`을 `러너폴더/modules/hello/`에 둔다. 폴더 하나가 모듈 하나다. 모듈이 쓰는 라이브러리도 같은 폴더에 둔다(모듈마다 따로 읽는다).
- 약속은 참조만 하고 모듈 폴더에 복사하지 않는다(`Private=false`). 러너가 이미 읽어 둔 것을 써야 형이 맞는다.
- `qaplay modules`로 읽혔는지 본다.

## 3. 버전

- 약속의 버전은 러너의 버전과 따로 간다. 지금은 0.1이다.
- 0.x 동안은 약속이 바뀔 수 있다. 러너는 모듈이 만들어질 때의 약속과 앞의 두 자리(0.1)가 같아야 읽는다. 다르면 읽지 않고 까닭을 알린다: `made for the module contract 0.2, and this runner has 0.1: get the module for this runner`.

## 4. 밖에서 온 모듈

모듈은 러너의 권한으로 돈다. 이 PC에 저장된 로그인과 키(`~/.qaplay`)를 읽을 수 있다.

- 러너의 빌드는 함께 만든 모듈의 해시를 `modules/bundled.txt`에 적는다. 거기에 없는 모듈은 "밖에서 온 모듈"이다.
- `qaplay modules`는 그 줄 끝에 `(from outside: ...)`를 붙이고, `--json`에는 `"bundled": false`가 있다. 에디터의 연동 화면은 그 모듈에서 온 화면 위에 경고를 보인다.
- 승인 목록은 두지 않는다. 표시만 한다. 어디서 왔는지 아는 모듈만 끼운다.
- 모듈이 연동 화면에 내놓은 링크는 주소를 그대로 보인다.
