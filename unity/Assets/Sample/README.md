# qaplay 샘플 상점

qaplay가 무엇을 하는지 바로 해 볼 수 있는 작은 화면이다. 씬 파일 없이, Play를 누르면 코드로 상점 화면을 만든다.

## 해 보기

1. Play를 누른다. 상점 화면이 뜬다(어느 씬에서든 뜬다).
2. 규칙을 돌린다. 이 폴더의 위치는 프로젝트마다 다르다(가져온 샘플은 `Assets/Samples/qaplay Core/버전/Sample shop`).

   ```
   qaplay run "Assets/Samples/qaplay Core/0.4.0/Sample shop/Rules"
   ```

   러너의 위치는 Project Settings > qaplay 맨 위에 나온다.

| 폴더 | 내용 |
|---|---|
| `Rules` | 통과하는 규칙: 구매, 연타, 배치 검사, 가짜 결제, 메모리 |
| `BuggyRules` | 샘플에 일부러 심어 둔 버그를 잡는 규칙. 실패하는 것이 맞다 |

- 화면 아래쪽의 "예외", "크래시", "프리징" 버튼은 qaplay가 그것들을 어떻게 잡는지 보여 주려고 둔 것이다. 에디터에서는 크래시와 프리징 버튼이 아무 일도 하지 않는다.
- `qaplay explore`를 돌리면 이 버튼들을 스스로 찾아낸다.

## 다 해 본 뒤

이 폴더가 프로젝트에 있는 동안에는 Play를 누를 때마다 샘플 화면이 게임 위에 뜬다. 다 해 봤으면 폴더를 지운다(Project Settings > qaplay의 "샘플" 줄에 지우는 버튼이 있다).
