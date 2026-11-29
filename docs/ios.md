# iOS 기기에서 돌리기

iOS 기기에 설치한 QA 빌드를 러너가 띄우고, 같은 규칙 파일을 돌리는 방법이다.

- 상태(2026-11-29): 코드는 작성했고 Windows에서 가짜 도구로 검사했다. **실제 Mac과 기기에서는 아직 한 번도 돌리지 않았다.** 5절의 순서대로 확인한다
- 도구의 명령줄은 `runner/Ios.cs`의 `XcodeTools` 한곳에만 있다. Mac에서 형식이 다르게 나오면 거기만 고친다

## 1. 무엇이 필요한가

| 무엇 | 왜 |
|---|---|
| Mac | 기기를 다루는 도구(`devicectl`)가 Xcode에 들어 있다. Windows의 러너는 iOS 기기를 다루지 못한다 |
| Xcode 16 이상 | `xcrun devicectl`로 기기 목록을 읽고 앱을 띄운다. 앱이 찍는 말을 받아 오는 `--console`이 Xcode 16부터다 |
| iOS 17 이상의 기기 | `devicectl`이 다루는 기기다. 개발자 모드를 켜고, 케이블로 연결해 이 Mac을 신뢰해 둔다 |
| `iproxy` | 이 Mac의 포트를 기기의 에이전트 포트로 잇는다(USB). `brew install libimobiledevice`로 설치한다 |
| .NET 10 SDK | 러너를 빌드한다(`dotnet build runner -c Release`) |
| Unity의 iOS Build Support | QA 빌드를 만든다 |

## 2. 설정

1. Project Settings > qaplay > 1. 게임과 실행에서 QA 빌드의 iOS를 켠다.
2. "게임을 어디서 돌릴지"에서 iOS를 고르고, 번들 ID("이 프로젝트의 것" 버튼)와 기기를 정한다.
3. iOS로 빌드해 Xcode에서 서명하고 기기에 설치한다. 러너는 설치하지 않는다.
4. `qaplay run`을 실행한다.

명령줄로는 `--platform ios --device UDID --package 번들ID`다. 기기의 UDID는 `qaplay devices --platform ios`가 보여 준다.

```json
{ "target": { "kind": "ios", "package": "com.example.game", "device": "" } }
```

기기를 비워 두면 연결된 기기 하나를 쓴다(Android와 같다).

## 3. 어떻게 동작하는가

```
러너(Mac) ──127.0.0.1:27275──► iproxy ──USB──► 기기의 127.0.0.1:27275 (게임 안의 에이전트)
   └ xcrun devicectl device process launch --console ──► 앱을 띄우고, 앱이 찍는 말을 받는다
```

- 포트 잇기: 러너가 `iproxy -u UDID 27275:27275`를 띄워 두고 끝날 때 함께 끝낸다. 접속할 때마다 새로 잇지 않는다.
- 앱 띄우기: `devicectl device process launch --terminate-existing --console`. 떠 있는 앱은 끝내고 처음 상태에서 띄운다. 이 명령은 앱이 끝날 때까지 끝나지 않는다. 그래서 이 명령이 끝났으면 앱이 죽은 것으로 본다(크래시 판별).
- 로그: 앱이 찍는 말은 `qaplay-artifacts/ios.log`에 쌓이고, 크래시나 프리징이 나면 규칙의 이름으로 복사된다.
- 실행 인자는 주지 않는다. 기기의 게임은 빌드에 든 설정대로 기다리거나(기본) 러너에 접속해 온다.

## 4. Android와 다른 점

- **OS가 띄우는 창을 미리 막지 못한다.** Android는 러너가 권한을 미리 주지만(`pm grant`) iOS 기기에는 그런 길이 없다. 권한 창이 뜨는 앱은 처음 한 번 사람이 눌러 둔다(같은 앱은 다시 묻지 않는다. 앱을 지우고 다시 설치하면 다시 묻는다).
- **OS의 지표를 읽지 못한다.** CPU 사용률, PSS, 발열 단계, 배터리는 밖에서 읽을 길이 없어 비어 있다(`assertDevice`와 `qaplay device`는 값이 없다고 알린다). 에이전트가 재는 것(메모리, 프레임 시간)은 플랫폼과 상관없는 코드다.
- **끝난 뒤에 앱이 기기에 남아 있을 수 있다.** 러너는 앱의 콘솔을 쥔 도구만 끝낸다. 남은 앱은 다음에 띄울 때 끝난다.
- **게임이 러너에 접속하는 방식(`connect.from`이 `game`)** 은 Wi-Fi로 이 Mac을 찾아오므로 iOS가 "로컬 네트워크" 허용을 한 번 묻는다. USB로 잇는 기본 방식에서는 묻지 않는다.
- iOS 16 이하의 기기와 Windows의 러너는 다루지 않는다. 다른 도구(pymobiledevice3, go-ios)로 `IosTools`를 하나 더 만들면 된다.

## 5. Mac에서 확인할 순서

하나씩 한다. 앞의 것이 되어야 뒤의 것을 볼 수 있다. 다르게 나오면 그 줄에 적힌 곳을 본다.

| # | 무엇을 | 기대하는 것 | 다르면 볼 곳 |
|---|---|---|---|
| 1 | `dotnet build runner -c Release` 뒤 `runner/bin/Release/net10.0/qaplay selftest` | `selftest ok`. 자체 검사가 macOS에서 도는 것은 처음이다 | 실패한 검사의 이름. iOS와 상관없는 검사가 Windows의 전제에 걸렸을 수 있다 |
| 2 | 기기를 연결하고 `qaplay devices --platform ios` | UDID, `device`, 기기의 이름이 한 줄 | `xcrun devicectl list devices --json-output /tmp/d.json`의 내용과 `XcodeTools.ParseDevices`가 읽는 이름(`hardwareProperties.udid`, `deviceProperties.name`, `connectionProperties.pairingState`와 `tunnelState`) |
| 3 | QA 빌드를 설치하고 설정 화면의 "러너로 설정 확인"(또는 `qaplay settings`) | `settings ok` | `XcodeTools.Installed`(`devicectl device info apps --bundle-id`) |
| 4 | 기기에서 앱을 손으로 띄우고 `qaplay dump --platform ios --device UDID` | 화면의 UI 트리 | `XcodeTools.Forward`. `iproxy -u UDID 27275:27275`를 따로 띄워 보고, 기기 안의 `127.0.0.1`에서만 기다리는 에이전트에 닿는지 본다 |
| 5 | `qaplay run 규칙.yaml --platform ios --device UDID --package 번들ID` | 앱이 다시 뜨고 규칙이 돈다. `qaplay-artifacts/ios.log`에 Unity의 로그가 있다 | `XcodeTools.Launch`. `xcrun devicectl device process launch --device UDID --terminate-existing --console 번들ID`를 따로 실행해 본다 |
| 6 | 크래시를 내는 규칙을 넣어 실행 | 그 규칙이 `crash`로 실패하고, 로그가 남고, 앱이 다시 떠 다음 규칙이 돈다 | 앱이 죽었을 때 `devicectl`이 끝나는지, 얼마나 걸리는지(`IosTarget.LooksCrashed`, `Stop`) |
| 7 | 프리징을 내는 규칙을 넣어 실행 | `freeze`로 실패하고 다시 뜬다 | `--terminate-existing`이 멈춘 앱을 끝내는지 |
| 8 | 실행이 끝난 뒤 | `pgrep iproxy`가 비어 있다. 앱이 기기에 남아 있는지 본다 | `ToolProcess.Dispose`. 러너를 Ctrl+C로 끊었을 때도 본다 |
| 9 | `connect.from`을 `game`으로 빌드해 Wi-Fi로 | "로컬 네트워크" 허용 뒤 같은 결과 | [프로젝트 설정](settings.md) 4절 |
| 10 | `qaplay memory`, `qaplay frames` | 값이 나온다. [작업 계획](plan.md)의 지표 표에 iOS 칸을 채운다 | |

아직 모르는 것(확인되면 이 문서와 코드를 고친다)

- `--console`이 Unity의 로그(Debug.Log)를 받아 오는지
- 앱이 죽었을 때 `devicectl`이 바로 끝나는지, 종료 코드가 무엇인지
- `devicectl`을 끝내면 앱도 끝나는지
- 러너가 강제로 끝났을 때 `iproxy`가 남는지(남으면 다음 실행이 그 포트를 잇지 못한다)
