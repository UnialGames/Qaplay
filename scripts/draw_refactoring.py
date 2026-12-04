"""정리 계획(docs/refactoring.md)의 그림을 SVG로 그린다. 그리는 도우미는 draw_architecture.py의 것을 쓴다.

    python scripts/draw_refactoring.py            docs/refactoring/ 아래의 그림을 다시 만든다
    python scripts/draw_refactoring.py --check    저장된 그림이 이 스크립트가 그리는 것과 같은지 본다

그림마다 왼쪽(또는 위)이 지금, 오른쪽(또는 아래)이 정리 뒤다. 붉은 상자는 지금 걸리는 자리, 푸른 상자는 그대로 두거나 새로 두는 것이다.
"""
from draw_architecture import Svg, class_box, class_size, family, main

WARN = "d-box d-warn"
PLAIN = "d-box"


def panel(s, x, y, w, h, label):
    """구역 하나. 나중에 불러도 다른 것들의 뒤에 깔린다."""
    start = len(s.items)
    s.group(x, y, w, h, label)
    added = s.items[start:]
    del s.items[start:]
    s.items[0:0] = added


def notes(s, x, y, lines):
    for k, line in enumerate(lines):
        s.text(x, y + 18 * k, line, "d-s", "start")


def bus(s, sources, x, targets, end="a"):
    """왼쪽 상자들의 오른쪽 끝에서 세로선 하나로 모아 오른쪽 상자들로 간다. sources와 targets는 (x, y)들."""
    ys = [p[1] for p in sources] + [p[1] for p in targets]
    for sx, sy in sources:
        s.line([(sx, sy), (x, sy)])
    s.line([(x, min(ys)), (x, max(ys))])
    for tx, ty in targets:
        s.line([(x, ty), (tx, ty)], end=end)


def verdicts():
    s = Svg("r1", 800, 344)
    columns = [("S", "단일 책임"), ("O", "개방-폐쇄"), ("L", "리스코프 치환"), ("I", "인터페이스 분리"), ("D", "의존 역전")]
    rows = [("러너: 실행, 연결, 대상", "BMMGB"), ("러너: 탐색, 버그, 시트, 모듈", "MMGGB"), ("패키지: 런타임", "MBMMM"), ("패키지: 에디터, Python", "BMMGB")]
    look = {"G": ("잘 지킴", "d-box d-soft"), "M": ("대체로", PLAIN), "B": ("어긋남", WARN)}
    for c, (letter, name) in enumerate(columns):
        x = 290 + 98 * c + 46
        s.text(x, 36, letter, "d-t d-b")
        s.text(x, 54, name, "d-s")
    for r, (name, marks) in enumerate(rows):
        y = 72 + 52 * r
        s.text(30, y + 26.5, name, "d-t", "start")
        for c, mark in enumerate(marks):
            text, cls = look[mark]
            s.rect(290 + 98 * c, y, 92, 44, cls)
            s.text(290 + 98 * c + 46, y + 26.5, text, "d-t d-b" if mark == "B" else "d-t")
    for k, mark in enumerate("GMB"):
        text, cls = look[mark]
        s.rect(290 + 150 * k, 296, 16, 16, cls, 3)
        s.text(290 + 150 * k + 24, 309, text + (" (전제대로다)" if mark == "G" else " (몇 군데 샌다)" if mark == "M" else " (정리할 자리)"), "d-s", "start")
    return s.render("영역 넷과 원칙 다섯의 판정표. 인터페이스 분리와 리스코프 치환은 대체로 지켜졌고, 의존 역전은 영역 넷 가운데 셋에서 어긋난다")


def assembly():
    s = Svg("r2", 1000, 480)
    panel(s, 20, 20, 470, 440, "지금")
    callers = [("Program.Execute", "run, bugs verify"), ("Program.Device", "device"), ("Program.Serve", "serve"), ("Explore 생성자", "explore, bugs explore")]
    for k, (title, sub) in enumerate(callers):
        s.node(40, 56 + 58 * k, 170, 46, title, sub, WARN)
    made = [("GameLink.From(args)", "부를 때마다 새로"), ("GameTarget.From(...)", "대상 고르기"), ("Program.Connect", "정적, 되부름 5곳")]
    for k, (title, sub) in enumerate(made):
        s.node(300, 76 + 68 * k, 170, 46, title, sub, PLAIN)
    bus(s, [(210, 79 + 58 * k) for k in range(4)], 255, [(300, 99 + 68 * k) for k in range(3)])
    s.label(255, 48, "같은 배선 네 벌")
    notes(s, 40, 312, ["복구도 두 벌이다: Program.Execute와 Explore.Lost가", "프리징을 크래시로 다시 가르고, 로그를 챙기고, 다시 띄운다.",
                       "연결할 때마다 GameLink.From을 다시 불러서", "같은 리스너를 쓰려고 정적 s_Listening을 둔다.",
                       "Explore는 전략과 저장소와 대상을 안에서 만든다:", "전략 인터페이스가 있어도 검사가 전략을 끼울 수 없다."])

    panel(s, 510, 20, 470, 440, "정리 뒤")
    users = [("RuleRun", "Execute에서 나온다"), ("Device, Serve", "명령"), ("Explore", "전략, 저장소도 받는다"), ("dump 같은 명령", "붙기만 한다")]
    for k, (title, sub) in enumerate(users):
        s.node(530, 56 + 58 * k, 170, 46, title, sub)
    s.node(790, 120, 170, 60, "GameSession", "대상, 연결, 복구")
    bus(s, [(700, 79 + 58 * k) for k in range(4)], 745, [(790, 150)])
    s.label(875, 108, "GameSession.From(args)")
    for k, title in enumerate(("GameLink", "GameTarget", "AgentClient")):
        s.rect(790, 214 + 40 * k, 170, 30, PLAIN)
        s.text(875, 234 + 40 * k, title, "d-t")
    s.line([(875, 214), (875, 180)], end="d")
    notes(s, 530, 360, ["조립은 GameSession.From(args) 한 곳이다.", "복구(다시 가르기, 로그, 다시 띄우기)는 GameSession.Lost 하나다.",
                        "연결 방법은 한 번 만들어 계속 쓴다.", "Explore는 세션, 전략, 버그 저장소를 생성자로 받는다:",
                        "검사가 가짜 전략과 가짜 세션을 끼울 수 있다."])
    return s.render("지금은 대상과 연결을 만드는 같은 배선이 네 곳에 있고 복구도 두 벌이다. 정리 뒤에는 GameSession 하나가 대상, 연결, 복구를 맡고 조립은 GameSession.From 한 곳에 있다")


def platforms():
    s = Svg("r3", 1040, 470)
    places = [("Settings.ApplyTo", "설정을 명령의 값으로"), ("Settings.Command", "settings의 점검"), ("GameTarget.From", "대상 고르기"),
              ("Program.Devices", "기기 목록"), ("에디터 설정 화면", "switch와 삼항 17줄")]
    for k, (title, sub) in enumerate(places):
        s.node(40, 56 + 58 * k, 180, 46, title, sub, WARN)
    s.node(290, 100, 150, 46, "Adb", "정적 호출 6곳", WARN)
    s.node(290, 186, 150, 46, "IosTools", "생성자로 받는다")
    bus(s, [(220, 79 + 58 * k) for k in range(4)], 255, [(290, 123), (290, 209)])
    notes(s, 40, 362, ["종류 이름(pc, android, ios)을 비교하는 줄이", "러너 세 파일과 에디터 두 파일에 흩어져 있다.",
                       "Android 대상은 실제 adb 없이는 검사할 수 없다."])

    x0 = 500
    (parent, kids), width, height = family(s, x0, 56, ("Platform", "abstract", ["Name", "Apply(settings, args)", "Target(args, launch)", "Devices(args)", "Check(args)"]),
                                           ["EditorPlatform", "PcPlatform", "AndroidPlatform", "IosPlatform"])
    bottom = 0
    for child, tools, impl in (("AndroidPlatform", "AndroidTools", "AdbTools"), ("IosPlatform", "IosTools", "XcodeTools")):
        cx, cy, cw, ch = kids[child]
        tw_, th_ = class_size(tools, "abstract")
        tx, ty = cx + (cw - tw_) / 2, cy + ch + 40
        class_box(s, tx, ty, tools, "abstract")
        s.line([(cx + cw / 2, cy + ch), (cx + cw / 2, ty)], end="o")
        iw, ih = class_size(impl)
        iy = ty + th_ + 36
        class_box(s, cx + (cw - iw) / 2, iy, impl)
        s.line([(cx + cw / 2, iy), (cx + cw / 2, ty + th_)], end="t")
        bottom = iy + ih
    notes(s, x0, bottom + 30, ["종류마다 클래스 하나가 설정 적용, 대상, 기기 목록, 점검을 맡는다.", "부르는 쪽은 이름으로 찾아 부르기만 한다. 종류를 더하면 클래스 하나를 더한다.",
                               "Android도 도구를 생성자로 받아 가짜 도구로 검사한다."])
    right = x0 + width + 20
    low = bottom + 30 + 18 * 3 + 6
    panel(s, 20, 20, 440, low - 20, "지금")
    panel(s, 480, 20, right - 480, low - 20, "정리 뒤")
    s.w, s.h = int(right + 20), int(low + 20)
    return s.render("지금은 플랫폼 이름을 비교하는 코드가 다섯 군데에 있고 Android만 정적 Adb를 쓴다. 정리 뒤에는 Platform 클래스 넷이 종류마다의 일을 맡고 Android와 iOS가 같은 모양으로 도구를 주입받는다")


def choices():
    s = Svg("r4", 900, 300)
    panel(s, 20, 20, 420, 260, "지금")
    s.node(40, 70, 150, 54, "러너", "종류, 기본값, 범위", PLAIN)
    s.node(270, 70, 150, 54, "에디터 설정 화면", "같은 목록을 다시 적음", WARN)
    s.line([(190, 97), (270, 97)], dashed=True, end="o", start="o")
    s.label(230, 60, "손으로 맞춘다")
    notes(s, 40, 166, ["탐색 방법, 대상 종류, 보관 조건 같은 목록 여섯과", "기본값들을 에디터가 따로 적어 둔다.",
                       "선택지를 더하면 두 곳을 고친다. 추이 실행 수의 상한은", "이미 어긋났다(에디터에는 상한이 없다)."])
    panel(s, 460, 20, 420, 260, "정리 뒤")
    s.node(580, 56, 180, 54, "SettingsSchema.cs", "선택지, 기본값, 범위")
    s.node(480, 160, 150, 46, "러너", "검증에 쓴다", PLAIN)
    s.node(710, 160, 150, 46, "에디터 설정 화면", "그릴 때 쓴다", PLAIN)
    s.line([(555, 160), (555, 136), (640, 136), (640, 110)], end="o", dashed=True)
    s.line([(785, 160), (785, 136), (700, 136), (700, 110)], end="o", dashed=True)
    notes(s, 480, 230, ["패키지의 파일 하나를 러너도 같이 컴파일한다", "(규칙과 요소 찾기 파일들을 지금도 그렇게 쓴다).", "러너가 설치되기 전에도 설정 화면이 같은 목록으로 그려진다."])
    return s.render("지금은 러너가 아는 선택지와 기본값을 에디터가 다시 적어 손으로 맞춘다. 정리 뒤에는 파일 하나를 러너와 에디터가 같이 컴파일한다")


def settings_pages():
    s = Svg("r5", 1100, 420)
    now = ["partial 파일 8개, 1,436줄", "enum Page로 인스턴스 6개", "모든 페이지의 필드를 함께", "그리기 + 판정 + 프로세스 + 파일"]
    w0, h0 = class_box(s, 40, 60, "QaplaySettingsProvider", None, now)
    notes(s, 40, 60 + h0 + 30, ["클래스 하나가 여섯 페이지를 모두 그린다.", "시작하기의 완료 판정이 그리기와 한 메서드라", "화면 없이는 검사할 수 없다.",
                                "Editor를 참조하는 테스트가 없다."])
    left = 40 + max(w0, 270) + 20
    x0 = left + 40
    (parent, kids), width, height = family(s, x0, 56, ("SettingsPage", "abstract", ["Label, Keywords", "Draw(file)"]),
                                           ["StartPage", "GamePage", "SheetPage", "ReportsPage", "BugsPage", "LayoutPage"])
    y = 56 + height + 34
    helpers = [("SettingsFile", "읽기, 바꾸기, 저장"), ("StartChecks", "완료 판정, 순수 함수"), ("DashboardProcess", "띄우기, 끄기"), ("QaBuild", "QAPLAY 심벌")]
    step = (width - 160) / 3
    for k, (title, sub) in enumerate(helpers):
        s.node(x0 + step * k, y, 160, 46, title, sub)
    notes(s, x0, y + 46 + 30, ["페이지마다 클래스 하나가 제 필드만 갖는다. 설정 창에 거는 클래스는 페이지 하나를 그리기만 한다.",
                               "화면이 아닌 일(파일, 판정, 프로세스, 심벌)은 화면 없는 클래스로 나와 테스트가 직접 부른다."])
    low = y + 46 + 30 + 18 * 2 + 6
    panel(s, 20, 20, left - 20, low - 20, "지금")
    panel(s, left + 20, 20, width + 40, low - 20, "정리 뒤")
    s.w, s.h = int(left + 20 + width + 40 + 20), int(low + 20)
    return s.render("지금은 설정 화면 클래스 하나가 여덟 파일에 걸쳐 여섯 페이지를 모두 그린다. 정리 뒤에는 페이지마다 클래스가 있고 파일, 완료 판정, 프로세스, 심벌은 화면 없는 클래스로 나온다")


def commands():
    s = Svg("r6", 1080, 392)
    now = ["Run(request, result)", "switch (cmd): 19갈래", "인자 검증 + 실행 + 결과 조립", "정적 협력자 호출 14곳"]
    w0, h0 = class_box(s, 40, 60, "AgentSession", None, now)
    notes(s, 40, 60 + h0 + 30, ["명령 하나를 더하면 이 파일 두 곳", "(Commands 목록과 switch)과", "테스트의 목록을 고친다."])
    left = 40 + max(w0, 270) + 20
    x0 = left + 40
    groups = [("UiCommands", "dump find tap wait layout"), ("MeasureCommands", "memory frames"), ("GameCommands", "get mock seed reset"), ("ReportCommands", "report reports ...")]
    gw, gap = 176, 14
    width = gw * 4 + gap * 3
    mid = x0 + width / 2
    s.node(mid - 100, 56, 200, 46, "AgentSession", "요청을 받아 표에서 찾는다")
    s.node(mid - 100, 142, 200, 46, "CommandTable", "이름으로 처리 함수를 찾는다")
    s.line([(mid, 102), (mid, 142)], end="o")
    for k, (title, sub) in enumerate(groups):
        gx = x0 + (gw + gap) * k
        s.node(gx, 246, gw, 46, title, sub)
        s.line([(gx + gw / 2, 246), (gx + gw / 2, 218)])
    s.line([(x0 + gw / 2, 218), (x0 + width - gw / 2, 218)])
    s.line([(mid, 218), (mid, 188)], end="a")
    s.label(mid + 44, 208, "등록한다")
    notes(s, x0, 322, ["명령을 더하면 묶음 하나에 함수 하나를 더한다. hello가 알리는 명령 목록은 표의 이름들이다.",
                       "가짜가 필요한 협력자(터치 넣기)는 묶음이 생성자로 받는다."])
    low = 322 + 18 * 2 + 6
    panel(s, 20, 20, left - 20, low - 20, "지금")
    panel(s, left + 20, 20, width + 40, low - 20, "정리 뒤")
    s.w, s.h = int(left + 20 + width + 40 + 20), int(low + 20)
    return s.render("지금은 세션의 switch 하나에 명령 열아홉의 검증과 실행이 들어 있다. 정리 뒤에는 명령 묶음들이 표에 등록하고 세션은 이름으로 찾아 부른다")


def ui_judgments():
    s = Svg("r7", 960, 344)
    panel(s, 20, 20, 450, 304, "지금")
    s.node(40, 60, 190, 54, "UguiAdapter", "겹침, 잔상 판정까지", WARN)
    s.node(260, 60, 190, 54, "UitkAdapter", "같은 판정의 사본", WARN)
    s.line([(230, 87), (260, 87)], dashed=True)
    s.node(150, 160, 190, 54, "Api.ImageLoads", "형마다 훅, = 로 건다", WARN)
    s.line([(135, 114), (135, 136), (215, 136), (215, 160)], end="o")
    s.line([(355, 114), (355, 136), (275, 136), (275, 160)], end="o")
    notes(s, 40, 246, ["겹침의 기준이나 결과의 형식을 바꾸면 두 어댑터를 고친다.", "세 번째 UI 시스템을 더하려면 출시 빌드에도 들어가는",
                       "Api 어셈블리(어셈블리 이름, 형마다 훅)를 고쳐야 한다."])
    panel(s, 490, 20, 450, 304, "정리 뒤")
    s.node(510, 60, 190, 54, "LayoutJudge", "겹침, 넘침 판정 (Core)")
    s.node(730, 60, 190, 54, "GhostCounter", "잔상 세기 (Core)")
    s.node(510, 160, 190, 54, "UguiAdapter", "후보 영역과 그림만 낸다", PLAIN)
    s.node(730, 160, 190, 54, "UitkAdapter", "후보 영역과 그림만 낸다", PLAIN)
    for x in (605, 825):
        s.line([(x, 160), (x, 114)], end="o")
    s.line([(640, 160), (640, 138), (790, 138), (790, 114)], end="o")
    s.line([(790, 160), (790, 146), (660, 146), (660, 114)], end="o")
    notes(s, 510, 246, ["판정은 Core에 한 벌이고 결과는 형(LayoutIssue, GhostImage)으로 약속한다.", "Api의 훅은 object를 받는 목록이라 어댑터가 += 로 건다:",
                        "UI 시스템을 더해도 Api를 고치지 않는다."])
    return s.render("지금은 겹침과 잔상 판정이 두 어댑터에 복사돼 있고 Api의 훅이 형마다 있다. 정리 뒤에는 판정이 Core에 한 벌 있고 어댑터는 후보만 낸다")


def order():
    s = Svg("r8", 1002, 404)
    w, h, gap, x0 = 170, 50, 18, 40
    xs = [x0 + (w + gap) * k for k in range(5)]
    seen = {"0", "4c"}
    panel(s, 20, 20, 962, 96, "먼저: 사용자가 겪는 길")
    panel(s, 20, 136, 962, 96, "그다음: 설정 화면")
    panel(s, 20, 252, 962, 96, "뒤에: 코드의 모양")

    def piece(x, y, key, title, sub):
        s.node(x, y, w, h, key + ". " + title, sub, "d-box d-soft" if key in seen else PLAIN)

    first = [("1", "표와 기본값", "실패 종류, 기본값 한 곳"), ("0", "에디터에서 실행", "실행 창, 샘플, 스크립트"), ("4a", "모듈의 옵션", "하나가 망가져도 돈다"),
             ("4b", "연동 화면의 약속", "Jira 화면을 옮긴다"), ("4c", "약속을 공개", "밖의 모듈 표시, 예제")]
    for k, (key, title, sub) in enumerate(first):
        piece(xs[k], 50, key, title, sub)
        if k:
            s.line([(xs[k - 1] + w, 75), (xs[k], 75)], end="a")
    piece(xs[2], 166, "5", "함께 쓰는 선택지", "SettingsSchema.cs")
    piece(xs[3], 166, "6", "설정 화면", "페이지, 시트 화면")
    s.line([(xs[2] + w, 191), (xs[3], 191)], end="a")
    s.line([(xs[3] + w / 2, 100), (xs[3] + w / 2, 166)], end="a", dashed=True)
    s.label(xs[3] + w / 2 + 8, 150, "시트 화면도 그 약속으로", "start")
    later = [("2", "조립을 한 곳으로", "GameSession"), ("3", "플랫폼", "Platform, AndroidTools"), ("7", "세션의 명령 표", "CommandTable"), ("8", "UI 판정을 Core로", "LayoutJudge, GhostCounter")]
    for k, (key, title, sub) in enumerate(later):
        piece(xs[k + 1], 282, key, title, sub)
    s.line([(xs[1] + w, 307), (xs[2], 307)], end="a")
    s.line([(xs[1] + w / 2, 100), (xs[1] + w / 2, 282)], end="a", dashed=True)
    s.label(xs[1] + w / 2 + 8, 196, "두 곳을 한 벌로", "start")
    s.rect(40, 368, 16, 16, "d-box d-soft", 3)
    s.text(64, 381, "사용자가 보는 것이 바뀐다", "d-s", "start")
    s.rect(260, 368, 16, 16, PLAIN, 3)
    s.text(284, 381, "사용자가 보는 것은 같다 (안이 바뀐다)", "d-s", "start")
    return s.render("정리의 순서. 먼저 표와 기본값, 에디터에서 실행, 모듈의 옵션, 연동 화면의 약속, 약속의 공개를 차례로 하고, 그다음 함께 쓰는 선택지와 설정 화면을 한다. "
                    "조립, 플랫폼, 세션의 명령 표, UI 판정은 뒤에 한다. 사용자가 보는 것이 바뀌는 조각은 에디터에서 실행과 약속의 공개다")


def journey():
    s = Svg("r9", 1076, 426)
    w, h, gap, x0 = 114, 46, 12, 40
    xs = [x0 + (w + gap) * k for k in range(8)]

    def row(y, steps):
        for k, (title, sub, cls) in enumerate(steps):
            s.node(xs[k], y, w, h, "%d. %s" % (k + 1, title), sub, cls)
            if k:
                s.line([(xs[k - 1] + w, y + h / 2), (xs[k], y + h / 2)], end="a")

    soft = "d-box d-soft"
    panel(s, 20, 20, 1036, 176, "지금")
    row(52, [("UPM 설치", "Git 주소 한 줄", PLAIN), ("러너 설치", "버튼", PLAIN), ("입력 켜기", "버튼, 재시작", PLAIN), ("시트 잇기", "설정 화면", PLAIN),
             ("Jira 잇기", "설정 화면", PLAIN), ("규칙 기록", "Rules 창, 영어", WARN), ("실행", "터미널: qaplay run", WARN), ("결과", "대시보드 버튼", PLAIN)])
    notes(s, 40, 126, ["실행만 터미널 명령이다. 설치 버튼은 러너를 사용자 폴더에 풀 뿐 PATH에 넣지 않는다.",
                       "Rules 창의 Run은 게임 안에서 바로 돌려서 리포트, 시트, Jira에 남지 않는다.",
                       "에디터의 Play에 붙어 돌리다 Play를 멈추면 crash로 판정되어 버그와 Jira로 올라간다.",
                       "에디터가 러너를 부르는 통로는 60초를 넘으면 끊는다: 지금의 통로로는 실행을 화면에 올릴 수 없다."])
    panel(s, 20, 212, 1036, 194, "정리 뒤 (조각 0)")
    row(244, [("UPM 설치", "Git 주소 한 줄", PLAIN), ("러너 설치", "버튼", PLAIN), ("입력 켜기", "버튼, 재시작", PLAIN), ("시트 잇기", "설정 화면", PLAIN),
              ("Jira 잇기", "설정 화면", PLAIN), ("규칙 기록", "Rules 창, 한국어", soft), ("실행", "실행 창의 버튼", soft), ("결과", "창, 시트, Jira", soft)])
    notes(s, 40, 318, ["실행 창이 러너를 띄워 줄마다 진행을 보이고 멈출 수 있다. 경고와 닿지 못한 까닭도 창에 보인다.",
                       "Rules 창의 Run은 '빨리 돌려 보기(기록이 남지 않음)'가 된다. 기록이 남는 실행은 실행 창이다.",
                       "Play를 멈추면 stopped, 멈추기를 누르면 남은 규칙은 cancelled다. 버그로 올리지 않는다.",
                       "샘플로 한 번에 해 볼 수 있다: 가져오기, 게임 켜기, 규칙 다섯, 결과.",
                       "터미널은 CI와 스크립트에서 쓴다. 프로젝트 폴더의 실행 스크립트(qaplay.cmd, qaplay)를 버튼으로 만든다."])
    return s.render("설치부터 결과까지의 여덟 걸음. 지금은 실행만 터미널 명령이고 Rules 창의 Run은 연동에 남지 않는다. 정리 뒤에는 실행 창의 버튼으로 돌리고 결과가 창, 시트, Jira에 남는다")


def integration_screens():
    s = Svg("r10", 1100, 430)
    panel(s, 20, 20, 470, 390, "지금")
    s.text(40, 62, "패키지의 Editor 코드", "d-s d-b", "start")
    s.text(330, 62, "러너의 모듈 폴더", "d-s d-b", "start")
    kinds = [("JiraKind", "사이트, 로그인, 프로젝트"), ("GoogleKind", "키 파일, 시트 주소"), ("FileKind", "xlsx, csv 파일")]
    for k, ((title, sub), module) in enumerate(zip(kinds, ("modules/jira", "modules/google", "modules/xlsx"))):
        y = 72 + 62 * k
        s.node(40, y, 170, 46, title, sub, WARN)
        s.node(330, y, 140, 46, module, None)
        s.line([(210, y + 23), (330, y + 23)], end="a")
    s.label(270, 99, "이름으로 부른다")
    notes(s, 40, 272, ["연동 화면이 종류마다 패키지에 코드로 있다.", "모듈을 더해도 화면이 없어 패키지를 고쳐야 한다.",
                       "모듈의 약속은 InternalsVisibleTo 셋으로 닫혀 있다:", "저장소 밖에서는 모듈을 빌드할 수 없다.",
                       "모듈을 읽지 못하면 '이 PC의 러너에는 없습니다'만 보이고", "읽지 못한 까닭은 화면에 나오지 않는다."])

    panel(s, 510, 20, 570, 390, "정리 뒤 (조각 4b, 4c)")
    s.node(530, 56, 160, 54, "연동 화면", "묻고, 답을 그린다")
    s.node(880, 56, 160, 54, "러너", "모듈에 넘긴다")
    s.line([(690, 72), (880, 72)], end="a")
    s.label(785, 68, "다음 단계는?")
    s.line([(880, 96), (690, 96)], end="o", dashed=True)
    s.label(785, 113, "제목, 안내, 입력 칸, 고를 것")
    modules = [("jira", "먼저 옮긴다", "d-box d-soft"), ("google", "조각 6에서", "d-box d-soft"), ("xlsx", "조각 6에서", "d-box d-soft"), ("밖에서 온 모듈", "구분해 표시", PLAIN)]
    centers = []
    for k, (title, sub, cls) in enumerate(modules):
        x = 530 + 136 * k
        s.node(x, 170, 120, 46, title, sub, cls)
        centers.append(x + 60)
        s.line([(x + 60, 142), (x + 60, 170)], end="a")
        s.line([(x + 60, 216), (x + 60, 262)], end="t", dashed=True)
    s.line([(centers[0], 142), (centers[-1], 142)])
    s.line([(960, 110), (960, 142)])
    s.node(530, 262, 528, 46, "모듈의 약속 (공개 어셈블리)", "시트의 종류, 이슈 관리 도구, 모듈의 명령, 연동 화면의 단계")
    notes(s, 530, 338, ["에디터는 종류를 모른다. 러너에게 다음 단계를 묻고 모듈의 답을 그린다.",
                        "비밀(토큰)은 표준 입력으로만 넘기고 어디에도 적지 않는다.",
                        "모듈을 더하면 폴더 하나다. 패키지는 그대로라 설치 주소도 한 줄 그대로다.",
                        "묶음에 든 모듈의 해시를 러너가 안다. 그 밖의 것은 '밖에서 온 모듈'로 표시한다."])
    return s.render("지금은 연동 화면이 종류마다 패키지의 코드로 있고 모듈의 약속이 닫혀 있다. 정리 뒤에는 에디터가 러너에게 다음 단계를 묻고 모듈이 답하며, 모듈은 공개된 약속만으로 만든다")


DIAGRAMS = [
    (verdicts, ""),
    (assembly, ""),
    (platforms, ""),
    (choices, ""),
    (settings_pages, ""),
    (commands, ""),
    (ui_judgments, ""),
    (order, ""),
    (journey, ""),
    (integration_screens, ""),
]

if __name__ == "__main__":
    main("refactoring", DIAGRAMS)
