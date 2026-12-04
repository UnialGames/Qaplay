"""구조 문서(docs/architecture.md)의 UML 도식을 SVG로 그린다. 그리는 라이브러리를 쓰지 않는다.

    python scripts/draw_architecture.py            docs/architecture/ 아래의 그림을 다시 만든다
    python scripts/draw_architecture.py --check    저장된 그림이 이 스크립트가 그리는 것과 같은지 본다

도식마다 좌표를 여기서 정한다. 구조가 바뀌면 해당 함수를 고치고 다시 돌린 뒤, 그림을 열어 글자가 넘치거나 겹치지 않는지 본다.
그림의 모양(색, 굵기, 글꼴)은 맨 아래의 STYLE 하나에 있다. 도형에는 class만 붙는다.
"""
import html


def esc(text):
    return html.escape(str(text), quote=False)


def tw(text, size=13.0):
    """글자의 폭을 어림한다(한글은 넓고 영문은 좁다)."""
    width = 0.0
    for c in str(text):
        if ord(c) >= 0x1100:
            width += 0.96
        elif c == " ":
            width += 0.30
        elif c in "ilI.,:;'|!()[]":
            width += 0.33
        elif c.isupper() or c.isdigit() or c in "mwMW_+=<>":
            width += 0.66
        else:
            width += 0.55
    return width * size


class Svg:
    def __init__(self, key, width, height):
        self.key, self.w, self.h, self.items = key, width, height, []

    def marker(self, name):
        return "url(#%s-%s)" % (self.key, name)

    def add(self, text):
        self.items.append(text)

    def rect(self, x, y, w, h, cls="d-box", rx=4):
        self.add('<rect class="%s" x="%.1f" y="%.1f" width="%.1f" height="%.1f" rx="%s"/>' % (cls, x, y, w, h, rx))

    def text(self, x, y, text, cls="d-t", anchor="middle"):
        self.add('<text class="%s" x="%.1f" y="%.1f" text-anchor="%s">%s</text>' % (cls, x, y, anchor, esc(text)))

    def label(self, x, y, text, anchor="middle", cls="d-s"):
        """선 위에 얹는 말. 뒤에 종이색 바탕을 깔아 선과 겹쳐도 읽힌다."""
        width = tw(text, 11.5) + 8
        left = x - width / 2 if anchor == "middle" else x - 4 if anchor == "start" else x - width + 4
        self.add('<rect class="d-bg" x="%.1f" y="%.1f" width="%.1f" height="15" rx="2"/>' % (left, y - 11.5, width))
        self.text(x, y, text, cls, anchor)

    def line(self, points, end=None, start=None, dashed=False):
        cls = "d-line d-dash" if dashed else "d-line"
        extra = (' marker-end="%s"' % self.marker(end) if end else "") + (' marker-start="%s"' % self.marker(start) if start else "")
        self.add('<polyline class="%s" points="%s"%s/>' % (cls, " ".join("%.1f,%.1f" % p for p in points), extra))

    def node(self, x, y, w, h, title, sub=None, cls="d-box d-soft"):
        self.rect(x, y, w, h, cls)
        if sub:
            self.text(x + w / 2, y + h / 2 - 3, title, "d-t d-b")
            self.text(x + w / 2, y + h / 2 + 14, sub, "d-s")
        else:
            self.text(x + w / 2, y + h / 2 + 4.5, title, "d-t d-b")

    def group(self, x, y, w, h, label):
        self.rect(x, y, w, h, "d-group", 6)
        self.text(x + 12, y + 18, label, "d-s d-b", "start")

    def render(self, aria):
        k = self.key
        defs = (
            '<defs>'
            '<marker id="%s-a" viewBox="0 0 10 10" refX="9.5" refY="5" markerWidth="9" markerHeight="9" markerUnits="userSpaceOnUse" orient="auto-start-reverse"><path class="d-fill" d="M0 1 L10 5 L0 9 z"/></marker>'
            '<marker id="%s-o" viewBox="0 0 10 10" refX="9.5" refY="5" markerWidth="10" markerHeight="10" markerUnits="userSpaceOnUse" orient="auto-start-reverse"><path class="d-line" d="M1 1 L9.5 5 L1 9"/></marker>'
            '<marker id="%s-t" viewBox="0 0 14 14" refX="13" refY="7" markerWidth="13" markerHeight="13" markerUnits="userSpaceOnUse" orient="auto-start-reverse"><path class="d-hollow" d="M1 1 L13 7 L1 13 z"/></marker>'
            '<marker id="%s-d" viewBox="0 0 18 10" refX="17" refY="5" markerWidth="17" markerHeight="10" markerUnits="userSpaceOnUse" orient="auto-start-reverse"><path class="d-hollow" d="M1 5 L9 1 L17 5 L9 9 z"/></marker>'
            '</defs>'
        ) % (k, k, k, k)
        return '<svg viewBox="0 0 %d %d" width="%d" height="%d" role="img" aria-label="%s">%s%s</svg>' % (
            self.w, self.h, self.w, self.h, html.escape(aria, quote=True), defs, "".join(self.items))


# ---- 시퀀스 도식 ----

def sequence(key, parts, steps, aria):
    """parts: (키, 이름, 'actor'나 'box'). steps: 메시지와 틀을 차례로 적은 것.

    ("call", 보내는쪽, 받는쪽, 말) 실선과 채운 화살촉 · ("reply", ...) 점선과 열린 화살촉 · ("lost", ...) 닿지 못하고 끊김
    ("self", 누구, 말) · ("note", 누구, [줄들]) · ("frame", 종류, 조건) · ("else", 조건) · ("end",)
    """
    index = {p[0]: n for n, p in enumerate(parts)}
    count = len(parts)
    half = [max(tw(p[1]) / 2 + 14, 34) for p in parts]
    need = [max(half[n] + half[n + 1] + 22, 96) for n in range(count - 1)]
    right = half[-1] + 16
    number = 0
    spans = []
    for step in steps:
        if step[0] in ("call", "reply", "lost"):
            number += 1
            a, b = sorted((index[step[1]], index[step[2]]))
            width = tw("%d  %s" % (number, step[3]), 12.0) + 30
            if b - a == 1:
                need[a] = max(need[a], width)
            else:
                spans.append((a, b, width))
        elif step[0] == "self":
            number += 1
            a = index[step[1]]
            width = tw("%d  %s" % (number, step[2]), 12.0) + 50
            if a < count - 1:
                need[a] = max(need[a], width)
            else:
                right = max(right, width)
        elif step[0] == "note":
            a = index[step[1]]
            width = max(tw(line, 11.5) for line in step[2]) / 2 + 24
            if a < count - 1:
                need[a] = max(need[a], width + half[a + 1] * 0 + 20)
            else:
                right = max(right, width)
    for a, b, width in spans:
        have = sum(need[a:b])
        if have < width:
            need[b - 1] += width - have
    xs = [max(half[0] + 22, 60)]
    for gap in need:
        xs.append(xs[-1] + gap)

    top = 78  # 생명선이 시작되는 높이
    y = top + 4
    rows = []  # 그릴 것을 높이와 함께 모은다
    frames, stack, depth_max = [], [], 0
    number = 0
    for step in steps:
        kind = step[0]
        if kind in ("call", "reply", "lost"):
            number += 1
            y += 36
            rows.append((kind, y, index[step[1]], index[step[2]], step[3], number))
            for f in stack:
                f["lo"], f["hi"] = min(f["lo"], index[step[1]], index[step[2]]), max(f["hi"], index[step[1]], index[step[2]])
        elif kind == "self":
            number += 1
            y += 46
            rows.append((kind, y, index[step[1]], step[2], number))
            for f in stack:
                f["lo"], f["hi"] = min(f["lo"], index[step[1]]), max(f["hi"], index[step[1]])
                f["reach"] = max(f["reach"], xs[index[step[1]]] + tw("%d  %s" % (number, step[2]), 12.0) + 48)
        elif kind == "note":
            height = 14 + 16 * len(step[2])
            y += 14
            rows.append((kind, y, index[step[1]], step[2], height))
            y += height
        elif kind == "frame":
            y += 16
            frame = {"kind": step[1], "label": step[2], "top": y, "lo": count, "hi": -1, "reach": 0, "depth": len(stack), "elses": []}
            stack.append(frame)
            frames.append(frame)
            depth_max = max(depth_max, len(stack))
            y += 22
        elif kind == "else":
            y += 20
            stack[-1]["elses"].append((y, step[1]))
            y += 18
        elif kind == "end":
            y += 18
            frame = stack.pop()
            frame["bottom"] = y
            for outer in stack:
                outer["lo"], outer["hi"], outer["reach"] = min(outer["lo"], frame["lo"]), max(outer["hi"], frame["hi"]), max(outer["reach"], frame["reach"])
    bottom = y + 30
    pad = 10 * depth_max
    shift = pad + 8  # 틀이 왼쪽으로 나가는 만큼 전체를 민다
    xs = [x + shift for x in xs]
    width = xs[-1] + right + pad + 16
    for frame in frames:
        inset = 10 * frame["depth"]
        frame["x1"] = xs[frame["lo"]] - 52 - pad + inset
        frame["x2"] = max(xs[frame["hi"]] + 52, frame["reach"] + shift + 6) + pad - inset
        width = max(width, frame["x2"] + 12)
    svg = Svg(key, int(width), int(bottom))

    for frame in frames:
        svg.rect(frame["x1"], frame["top"], frame["x2"] - frame["x1"], frame["bottom"] - frame["top"], "d-frame", 3)
    for n, (pkey, name, shape) in enumerate(parts):
        svg.line([(xs[n], top), (xs[n], bottom - 12)], dashed=True)
    for frame in frames:
        tab = tw(frame["kind"], 11.5) + 16
        svg.add('<path class="d-tab" d="M%.1f %.1f h%.1f v12 l-6 6 h-%.1f z"/>' % (frame["x1"], frame["top"], tab, tab - 6))
        svg.text(frame["x1"] + 7, frame["top"] + 13, frame["kind"], "d-s d-b", "start")
        if frame["label"]:
            svg.label(frame["x1"] + tab + 10, frame["top"] + 13, "[" + frame["label"] + "]", "start")
        for ey, text in frame["elses"]:
            svg.line([(frame["x1"], ey), (frame["x2"], ey)], dashed=True)
            svg.label(frame["x1"] + 12, ey + 14, "[" + text + "]", "start")
    for n, (pkey, name, shape) in enumerate(parts):
        x = xs[n]
        if shape == "actor":
            svg.add('<circle class="d-box" cx="%.1f" cy="16" r="7"/>' % x)
            svg.line([(x, 23), (x, 42)])
            svg.line([(x - 11, 30), (x + 11, 30)])
            svg.line([(x - 9, 54), (x, 42), (x + 9, 54)])
            svg.text(x, 72, name, "d-t d-b")
        else:
            w = half[n] * 2
            svg.rect(x - w / 2, 40, w, 34, "d-box d-soft")
            svg.text(x, 62, name, "d-t d-b")

    def numbered(n, text):
        return '<tspan class="d-n">%d</tspan><tspan dx="6">%s</tspan>' % (n, esc(text))

    for row in rows:
        kind = row[0]
        if kind in ("call", "reply", "lost"):
            _, ry, a, b, text, n = row
            xa, xb = xs[a], xs[b]
            if kind == "lost":
                end = xb - 16 if xb > xa else xb + 16
                svg.line([(xa, ry), (end, ry)], dashed=True)
                svg.line([(end - 5, ry - 5), (end + 5, ry + 5)])
                svg.line([(end - 5, ry + 5), (end + 5, ry - 5)])
            else:
                svg.line([(xa, ry), (xb, ry)], end="a" if kind == "call" else "o", dashed=kind == "reply")
            mid = (xa + xb) / 2
            label_w = tw("%d  %s" % (n, text), 12.0) + 10
            svg.add('<rect class="d-bg" x="%.1f" y="%.1f" width="%.1f" height="15" rx="2"/>' % (mid - label_w / 2, ry - 19, label_w))
            svg.add('<text class="d-msg" x="%.1f" y="%.1f" text-anchor="middle">%s</text>' % (mid, ry - 7, numbered(n, text)))
        elif kind == "self":
            _, ry, a, text, n = row
            x = xs[a]
            svg.line([(x, ry - 18), (x + 30, ry - 18), (x + 30, ry), (x + 1, ry)], end="a")
            label_w = tw("%d  %s" % (n, text), 12.0) + 10
            svg.add('<rect class="d-bg" x="%.1f" y="%.1f" width="%.1f" height="15" rx="2"/>' % (x + 36, ry - 20, label_w))
            svg.add('<text class="d-msg" x="%.1f" y="%.1f" text-anchor="start">%s</text>' % (x + 40, ry - 8, numbered(n, text)))
        elif kind == "note":
            _, ry, a, lines, height = row
            w = max(tw(line, 11.5) for line in lines) + 24
            x = xs[a]
            svg.rect(x - w / 2, ry, w, height, "d-note", 2)
            for k, line in enumerate(lines):
                svg.text(x, ry + 19 + 16 * k, line, "d-s")
    return svg.render(aria)


# ---- 클래스 도식 ----

def mw(text, size=11.5):
    """고정폭 글자의 폭."""
    return sum(size if ord(c) >= 0x1100 else size * 0.61 for c in str(text))


def class_size(name, stereo=None, members=()):
    width = max(tw(name) + 28, max([mw(m) + 24 for m in members] + [0]), tw("«" + stereo + "»", 11.5) + 22 if stereo else 0, 96)
    height = (18 if stereo else 0) + 26 + (10 + 17 * len(members) if members else 0)
    return width, height


def class_box(svg, x, y, name, stereo=None, members=(), width=None):
    w, h = class_size(name, stereo, members)
    w = width or w
    svg.rect(x, y, w, h, "d-box d-soft" if stereo else "d-box")
    ty = y + 17
    if stereo:
        svg.text(x + w / 2, ty - 2, "«" + stereo + "»", "d-s")
        ty += 18
    svg.text(x + w / 2, ty, name, "d-t d-b")
    if members:
        sep = ty + 9
        svg.line([(x, sep), (x + w, sep)])
        for k, member in enumerate(members):
            svg.text(x + 10, sep + 17 + 17 * k, member, "d-s d-mono", "start")
    return w, h


def family(svg, x, y, parent, children, interface=False):
    """부모 하나와 그것을 잇는 자식들. 부모 위, 자식들은 한 줄. 일반화(실선)나 실현(점선)의 빈 세모 화살표로 잇는다.

    부모와 자식의 자리를 돌려준다: (부모 사각형, {자식 이름: 사각형}), 전체 폭, 전체 높이
    """
    name, stereo, members = parent
    pw, ph = class_size(name, stereo, members)
    sizes = [class_size(c) for c in children]
    gap = 14
    row = sum(s[0] for s in sizes) + gap * (len(children) - 1)
    total = max(pw, row)
    px = x + (total - pw) / 2
    class_box(svg, px, y, name, stereo, members)
    cy = y + ph + 46
    cx = x + (total - row) / 2
    bus = y + ph + 26
    centers, rects = [], {}
    for child, (cw, ch) in zip(children, sizes):
        class_box(svg, cx, cy, child)
        rects[child] = (cx, cy, cw, ch)
        centers.append(cx + cw / 2)
        cx += cw + gap
    dashed = interface
    for c in centers:
        svg.line([(c, cy), (c, bus)], dashed=dashed)
    if len(centers) > 1:
        svg.line([(min(centers), bus), (max(centers), bus)], dashed=dashed)
    trunk = px + pw / 2
    if not (min(centers) <= trunk <= max(centers)):
        trunk = centers[0]
    svg.line([(trunk, bus), (trunk, y + ph)], end="t", dashed=dashed)
    return ((px, y, pw, ph), rects), total, ph + 46 + max(s[1] for s in sizes)


# ---- 도식 열 개 ----

def overview():
    s = Svg("d1", 950, 430)
    s.group(20, 20, 540, 390, "PC")
    s.group(640, 20, 290, 150, "게임 프로세스: 에디터 Play, PC 빌드, 기기의 앱")
    s.group(640, 220, 290, 190, "바깥")
    s.node(40, 60, 160, 54, "Python 스크립트", "선택")
    s.node(320, 60, 200, 54, "러너 qaplay", ".NET 10 명령")
    s.node(250, 170, 130, 54, "리포트, 버그", "폴더")
    s.node(410, 170, 130, 54, "모듈", "xlsx, google, jira")
    s.node(320, 280, 200, 54, "qaplay.json", "설정 파일")
    s.node(40, 280, 160, 54, "Unity 에디터", "설정 화면")
    s.node(660, 60, 120, 54, "에이전트", "QA 빌드에만")
    s.node(800, 60, 110, 54, "게임의 UI", "uGUI, UI Toolkit")
    s.node(660, 260, 250, 46, "Google Sheets, Jira")
    s.node(660, 340, 250, 46, "GitHub 릴리스", "러너 묶음")
    s.line([(200, 87), (320, 87)], end="a")
    s.label(260, 80, "TCP, 같은 프로토콜")
    s.line([(520, 87), (660, 87)], end="a", start="a")
    s.label(590, 80, "TCP: 길이 + JSON")
    s.line([(780, 87), (800, 87)], end="a")
    s.line([(350, 114), (350, 170)], end="a")
    s.label(350, 146, "남김")
    s.line([(480, 114), (480, 170)], end="a")
    s.label(480, 146, "읽어 들임")
    s.line([(395, 114), (395, 280)], end="a")
    s.label(395, 256, "읽음")
    s.line([(200, 307), (320, 307)], end="a")
    s.label(260, 300, "씀")
    s.line([(120, 280), (120, 140), (300, 140), (300, 100), (320, 100)], end="a")
    s.label(190, 134, "명령으로 부름")
    s.line([(540, 197), (600, 197), (600, 283), (660, 283)], end="a")
    s.label(600, 244, "HTTPS")
    s.line([(120, 334), (120, 372), (600, 372), (600, 363), (660, 363)], end="a")
    s.label(330, 366, "러너 묶음 받기")
    return s.render("PC의 러너와 게임 안의 에이전트가 TCP로 이야기하고, 러너는 설정 파일과 모듈과 결과 폴더를 쓰며, 에디터는 설정을 쓰고 러너를 부르고 릴리스에서 러너를 받는다")


def assemblies():
    s = Svg("d2", 900, 470)
    s.group(20, 20, 600, 430, "Unity 패키지 com.qaplay.core")
    s.group(660, 20, 220, 200, "러너: 어셈블리 하나")
    s.group(660, 250, 220, 200, "모듈: 실행할 때 읽음")
    s.node(40, 55, 160, 52, "Qaplay.Editor", "설정 화면, 설치")
    s.node(40, 170, 160, 52, "Qaplay.Agent", "서버, 세션, 제보")
    s.node(225, 170, 160, 52, "Qaplay.UGUI", "uGUI 어댑터")
    s.node(410, 170, 190, 52, "Qaplay.UIToolkit", "UI Toolkit 어댑터")
    s.node(40, 290, 160, 52, "Qaplay.Injection", "가상 터치")
    s.node(300, 290, 190, 52, "Qaplay.Core", "규칙, 요소, JSON")
    s.node(300, 385, 190, 52, "Qaplay.Api", "게임이 부르는 것")
    s.node(680, 55, 180, 52, "Qaplay.Runner", "명령, 실행, 결과")
    s.node(680, 150, 180, 52, "같은 파일 8개", "규칙, 요소 찾기")
    s.node(680, 285, 180, 40, "qaplay.xlsx")
    s.node(680, 340, 180, 40, "qaplay.google")
    s.node(680, 395, 180, 40, "qaplay.jira")
    s.line([(80, 107), (80, 170)], end="o", dashed=True)
    s.line([(160, 107), (160, 138), (305, 138), (305, 170)], end="o", dashed=True)
    s.line([(80, 222), (80, 290)], end="o", dashed=True)
    s.line([(160, 222), (160, 256), (505, 256), (505, 222)], dashed=True)
    s.line([(305, 222), (305, 256)], dashed=True)
    s.line([(395, 256), (395, 290)], end="o", dashed=True)
    s.line([(395, 342), (395, 385)], end="o", dashed=True)
    s.line([(770, 107), (770, 150)], end="o", dashed=True)
    s.line([(680, 176), (640, 176), (640, 316), (490, 316)], end="o", dashed=True)
    s.label(566, 310, "같은 파일")
    s.line([(860, 305), (872, 305), (872, 81), (860, 81)], end="o", dashed=True)
    s.line([(860, 360), (872, 360)], dashed=True)
    s.line([(860, 415), (872, 415), (872, 305)], dashed=True)
    return s.render("패키지의 어셈블리 일곱과 러너와 모듈 셋의 의존. 에이전트는 UI 어댑터를 참조하지 않고, 러너는 패키지의 파일 여덟을 같이 쓰며, 모듈이 러너를 참조한다")


def runner_classes():
    s = Svg("d3", 1010, 780)
    (target, kids), w1, h1 = family(s, 20, 20, ("GameTarget", "abstract", ["Kind, CanLaunch", "Prepare(port)", "Launch()", "LooksCrashed()", "Stop(saveLogAs, crashed)", "ReadOs()", "From(args, link, connect)"]),
                                    ["AttachedTarget", "PcBuildTarget", "AndroidTarget", "IosTarget"])
    ios = kids["IosTarget"]
    tools_x = ios[0] + ios[2] + 80
    tools_w, tools_h = class_size("IosTools", "abstract", ["Devices()", "Forward()", "Launch()"])
    tools_y = ios[1] + ios[3] / 2 - tools_h + 20
    class_box(s, tools_x, tools_y, "IosTools", "abstract", ["Devices()", "Forward()", "Launch()"])
    s.line([(ios[0] + ios[2], ios[1] + ios[3] / 2), (tools_x, ios[1] + ios[3] / 2)], end="o")
    s.label((ios[0] + ios[2] + tools_x) / 2, ios[1] + ios[3] / 2 - 6, "쓴다")
    xw, xh = class_size("XcodeTools")
    xy = tools_y + tools_h + 46
    class_box(s, tools_x + (tools_w - xw) / 2, xy, "XcodeTools")
    s.line([(tools_x + tools_w / 2, xy), (tools_x + tools_w / 2, tools_y + tools_h)], end="t")
    right = tools_x + tools_w

    y2 = max(20 + h1, xy + xh) + 64
    _, w2, h2 = family(s, 20, y2, ("GameLink", "abstract", ["Open(target, waitMs)", "Tell(start)", "From(args)"]), ["ToGameLink", "FromGameLink"])
    _, w3, h3 = family(s, 20 + w2 + 70, y2, ("IRunOutput", "interface", ["Write(run)"]), ["ReportOutput", "SheetOutput", "JunitOutput", "GithubActionsOutput"], True)
    right = max(right, 20 + w2 + 70 + w3)

    y3 = y2 + max(h2, h3) + 64
    _, w4, h4 = family(s, 20, y3, ("IExploreStrategy", "interface", ["Begin()", "Pick(screen, candidates)", "Tapped(screen, line)"]), ["GuidedStrategy", "RandomStrategy"], True)
    _, w5, h5 = family(s, 20 + w4 + 70, y3, ("ISheetProvider", "interface", ["Open(config)"]), ["CsvProvider", "XlsxProvider", "GoogleProvider"], True)
    _, w6, h6 = family(s, 20 + w4 + 70 + w5 + 70, y3, ("IIssueTracker", "interface", []), ["JiraTracker"], True)
    right = max(right, 20 + w4 + 70 + w5 + 70 + w6)
    s.w, s.h = int(right + 20), int(y3 + max(h4, h5, h6) + 24)
    return s.render("러너의 갈아 끼우는 자리 일곱: 실행 대상, iOS 도구, 연결 방향, 결과 출력, 탐색 전략, 시트, 이슈 관리 도구와 그 구현들")


def game_classes():
    s = Svg("d4", 900, 440)
    server = ("AgentServer", None, ["Start(link, ui)", "OnLog(...)"])
    session = ("AgentSession", None, ["Handle(request, respond)"])
    ui = ("UiSystem", None, ["Dump()", "PointOf(dump, selector)", "WaitForPoints(...)"])
    touch = ("TouchInjector", None, ["Tap(points, count, intervalMs)"])
    (aw, ah), (sw, sh), (uw, uh) = class_size(*server), class_size(*session), class_size(*ui)
    width = max(sw, class_size(*touch)[0])
    ax, top = 30, 30
    sx = ax + aw + 130
    ux = sx + width + 130
    class_box(s, ax, top, *server)
    class_box(s, sx, top, *session, width=width)
    class_box(s, ux, top, *ui)
    s.line([(ax + aw, top + 25), (sx, top + 25)], end="o")
    s.label((ax + aw + sx) / 2, top + 19, "연결마다 하나")
    s.line([(sx + width, top + 25), (ux, top + 25)], end="o")
    s.label((sx + width + ux) / 2, top + 19, "요소를 묻는다")
    ty = top + sh + 80
    class_box(s, sx, ty, *touch, width=width)
    s.line([(sx + width / 2, top + sh), (sx + width / 2, ty)], end="o")
    s.label(sx + width / 2, top + sh + 44, "터치를 넣는다")
    ly = top + ah + 90
    (link, _), w1, h1 = family(s, ax, ly, ("IAgentLink", "interface", ["Next()", "Close()"]), ["ListenLink", "DialLink"], True)
    lx = link[0] + link[2] / 2
    s.line([(lx, top + ah), (lx, ly)], end="o")
    s.label(lx + 8, top + ah + 48, "연결을 얻는다", "start")
    uy = top + uh + 90
    (adapter, _), w2, h2 = family(s, ux, uy, ("IUiAdapter", "interface", ["Name", "Dump(dump)", "CheckTappable(...)", "Layout(checks)", "TakeGhosts()", "ListenHistory()"]), ["UguiAdapter", "UitkAdapter"], True)
    mx = adapter[0] + adapter[2] / 2
    s.line([(mx, uy), (mx, top + uh)], end="d")
    s.label(mx + 10, top + uh + 50, "여럿을 가진다", "start")
    s.w, s.h = int(ux + max(uw, w2) + 30), int(max(uy + h2, ly + h1) + 24)
    return s.render("게임 쪽의 갈아 끼우는 자리 둘: 연결을 얻는 방법과 UI 어댑터. 서버는 연결을 얻어 세션을 만들고, 세션은 UI 시스템에 요소를 묻고 터치를 넣는다")


def run_sequence():
    parts = [("U", "사람이나 CI", "actor"), ("P", "Program", "box"), ("T", "GameTarget", "box"), ("C", "AgentClient", "box"), ("R", "RuleRunner", "box"),
             ("S", "AgentServer", "box"), ("A", "AgentSession", "box"), ("X", "UiSystem", "box"), ("I", "TouchInjector", "box")]
    steps = [
        ("call", "U", "P", "qaplay run 규칙.yaml"),
        ("self", "P", "설정을 명령의 값으로"),
        ("call", "P", "T", "Launch()"),
        ("reply", "T", "P", "에이전트가 답함"),
        ("call", "P", "C", "연결 (GameLink.Open)"),
        ("call", "C", "S", "hello"),
        ("reply", "S", "C", "앱, 플랫폼, 명령 목록"),
        ("call", "P", "R", "Run(rule, call)"),
        ("frame", "loop", "규칙의 명령마다"),
        ("call", "R", "C", "tap"),
        ("call", "C", "S", "요청 프레임"),
        ("call", "S", "A", "Handle"),
        ("self", "A", "입력이 닿는 설정인지"),
        ("call", "A", "X", "찾고, 누를 수 있는지"),
        ("reply", "X", "A", "누를 자리"),
        ("call", "A", "I", "터치 누름과 뗌"),
        ("reply", "A", "C", "응답"),
        ("reply", "C", "R", "결과"),
        ("end",),
        ("reply", "R", "P", "RuleResult"),
        ("call", "P", "C", "빈 get: 쌓인 이벤트 받기"),
        ("self", "P", "예외가 왔으면 실패로"),
        ("self", "P", "결과 남기기 (IRunOutput들)"),
        ("reply", "P", "U", "통과와 실패 수, 종료 코드"),
    ]
    return sequence("d5", parts, steps, "qaplay run이 게임을 띄워 붙고, 규칙의 명령마다 에이전트에 요청해 응답을 받고, 끝나면 결과를 남기는 순서")


def tap_activity():
    s = Svg("d6", 760, 820)
    cx = 380

    def diamond(x, y, lines, w=230, h=74):
        s.add('<path class="d-box d-soft" d="M%.1f %.1f L%.1f %.1f L%.1f %.1f L%.1f %.1f z"/>' % (x, y - h / 2, x + w / 2, y, x, y + h / 2, x - w / 2, y))
        for k, line in enumerate(lines):
            s.text(x, y + 4.5 + (k - (len(lines) - 1) / 2) * 16, line, "d-s d-ink")

    def terminal(x, y, text, w=150):
        s.rect(x - w / 2, y - 19, w, 38, "d-box", 19)
        s.text(x, y + 4.5, text, "d-t d-mono")

    s.add('<circle class="d-fill" cx="%d" cy="26" r="8"/>' % cx)
    s.text(cx + 18, 30, "tap 요청", "d-s", "start")
    s.line([(cx, 34), (cx, 73)], end="a")
    diamond(cx, 110, ["새 입력이", "켜진 프로젝트인가"])
    s.line([(cx + 115, 110), (565, 110)], end="a")
    s.label(520, 103, "아니오")
    terminal(640, 110, "no_input")
    s.line([(cx, 147), (cx, 193)], end="a")
    s.label(cx + 8, 166, "예", "start")
    diamond(cx, 230, ["셀렉터에 걸리는", "요소가 하나인가"])
    s.line([(cx + 115, 230), (565, 230)], end="a")
    s.label(520, 223, "여럿")
    terminal(640, 230, "ambiguous")
    s.line([(cx, 267), (cx, 313)], end="a")
    s.label(cx + 8, 290, "하나", "start")
    diamond(cx, 350, ["화면 안이고 보이고", "입력을 받는가"])
    s.line([(cx, 387), (cx, 433)], end="a")
    s.label(cx + 8, 410, "예", "start")
    diamond(cx, 470, ["uGUI이면 EventSystem과", "새 입력 모듈이 있나"], 260)
    s.line([(cx + 130, 470), (565, 470)], end="a")
    s.label(533, 463, "아니오")
    terminal(640, 470, "no_input")
    s.line([(cx, 507), (cx, 553)], end="a")
    s.label(cx + 8, 530, "예", "start")
    diamond(cx, 590, ["그 자리의 맨 위 요소가", "대상인가"], 250)
    s.line([(cx, 627), (cx, 671)], end="a")
    s.label(cx + 8, 648, "예", "start")
    s.rect(cx - 80, 672, 160, 40, "d-box d-soft", 8)
    s.text(cx, 696, "터치를 넣는다", "d-t d-b")
    s.line([(cx, 712), (cx, 757)], end="a")
    s.add('<circle class="d-box" cx="%d" cy="770" r="12"/><circle class="d-fill" cx="%d" cy="770" r="7"/>' % (cx, cx))
    s.text(cx + 22, 774, "응답: 누른 자리", "d-s", "start")

    # 아직 누를 수 없을 때: 제한 시간이 남았으면 다음 프레임에 다시 찾는다
    bx = 120
    s.line([(cx - 115, 230), (bx, 230), (bx, 553)], end="a")
    s.label(200, 223, "없음")
    s.line([(cx - 115, 350), (bx, 350)])
    s.label(200, 343, "아니오")
    diamond(bx, 590, ["제한 시간이", "남았나"], 180)
    s.line([(cx - 125, 590), (bx + 90, 590)], end="a")
    s.label(238, 583, "아니오")
    s.line([(bx - 90, 590), (16, 590), (16, 170), (cx - 1, 170)], end="a")
    s.label(200, 164, "예: 다음 프레임에 다시")
    s.line([(bx, 627), (bx, 671)], end="a")
    s.label(bx + 8, 650, "아니오", "start")
    terminal(bx, 691, "not_found, not_tappable", 216)
    return s.render("tap이 누르기 전에 차례로 보는 것: 새 입력이 켜졌는지, 요소가 하나인지, 보이고 입력을 받는지, uGUI의 입력 모듈이 맞는지, 그 자리의 맨 위가 대상인지. 아직 안 되면 제한 시간까지 프레임마다 다시 본다")


def failure_sequence():
    parts = [("P", "Program", "box"), ("C", "AgentClient", "box"), ("T", "GameTarget", "box"), ("G", "게임과 에이전트", "box"), ("B", "BugStore", "box")]
    steps = [
        ("note", "G", ["생존 신호는 타이머 스레드가 보낸다.", "메인 스레드가 멈추면 프레임 번호만 멈춘다"]),
        ("reply", "G", "C", "evt heartbeat (프레임 번호)"),
        ("frame", "alt", "코드의 예외"),
        ("reply", "G", "C", "evt exception (메시지, 스택)"),
        ("self", "C", "쌓아 둠"),
        ("self", "P", "규칙이 끝난 뒤 실패로"),
        ("else", "크래시"),
        ("lost", "G", "C", "연결이 끊김"),
        ("reply", "C", "P", "AgentLostException(crash)"),
        ("else", "프리징"),
        ("reply", "G", "C", "프레임 번호가 그대로"),
        ("reply", "C", "P", "AgentLostException(freeze)"),
        ("call", "P", "T", "LooksCrashed()"),
        ("reply", "T", "P", "로그에 흔적이 있으면 crash"),
        ("end",),
        ("frame", "opt", "러너가 띄운 게임일 때"),
        ("call", "P", "T", "Stop(로그 이름)"),
        ("reply", "T", "P", "저장한 로그"),
        ("call", "P", "T", "Launch()"),
        ("end",),
        ("call", "P", "B", "RecordAuto(결과)"),
        ("reply", "B", "P", "새 버그, 또는 횟수 +1"),
    ]
    return sequence("d7", parts, steps, "예외는 이벤트로, 크래시는 끊긴 연결로, 프리징은 멈춘 프레임 번호로 알아채고, 러너가 띄운 게임이면 로그를 챙겨 다시 띄운 뒤 버그로 올리는 순서")


def explore_sequence():
    parts = [("E", "Explore", "box"), ("S", "IExploreStrategy", "box"), ("C", "AgentClient", "box"), ("G", "게임과 에이전트", "box"), ("B", "BugStore", "box")]
    steps = [
        ("frame", "loop", "누를 횟수가 남은 동안"),
        ("call", "E", "C", "reset, seed: 처음 상태로"),
        ("call", "C", "G", "요청"),
        ("frame", "loop", "깊이 한도까지"),
        ("call", "E", "C", "dump"),
        ("reply", "C", "E", "화면의 요소"),
        ("self", "E", "후보에서 누르지 않을 요소를 뺌"),
        ("call", "E", "S", "Pick(화면, 후보)"),
        ("reply", "S", "E", "하나"),
        ("call", "E", "C", "tap"),
        ("frame", "alt", "눌리지 않음"),
        ("self", "E", "이 화면에서 다시 고르지 않음"),
        ("else", "눌림"),
        ("call", "E", "S", "Tapped(화면, 요소)"),
        ("end",),
        ("frame", "break", "예외, 크래시, 프리징"),
        ("self", "E", "찾음"),
        ("end",),
        ("end",),
        ("frame", "opt", "찾았으면"),
        ("call", "E", "C", "확인: 처음 상태에서 그대로 다시"),
        ("frame", "loop", "줄이기: 탭을 덩어리로 빼 보며"),
        ("call", "E", "C", "처음 상태에서 다시"),
        ("end",),
        ("self", "E", "경로를 규칙 파일로 저장"),
        ("call", "E", "B", "재현된 것만 RecordAuto"),
        ("end",),
        ("end",),
    ]
    return sequence("d8", parts, steps, "자동 탐색이 처음 상태에서 화면을 읽고 전략이 고른 요소를 누르기를 되풀이하다가, 문제를 찾으면 다시 돌려 확인하고 줄여서 저장하고 버그로 올리는 순서")


def install_sequence():
    parts = [("U", "사용자", "actor"), ("PM", "Package Manager", "box"), ("ED", "설정 화면", "box"), ("IN", "QaplayRunnerInstall", "box"), ("GH", "GitHub 릴리스", "box"), ("R", "러너", "box")]
    steps = [
        ("call", "U", "PM", "Git 주소로 패키지 설치"),
        ("reply", "PM", "U", "패키지와 의존 패키지"),
        ("call", "U", "ED", "Project Settings > qaplay"),
        ("self", "ED", "러너를 찾음"),
        ("call", "U", "ED", "설치"),
        ("call", "ED", "IN", "Install()"),
        ("call", "IN", "GH", "v버전/qaplay-runner-플랫폼.zip"),
        ("reply", "GH", "IN", "묶음"),
        ("call", "IN", "GH", ".sha256"),
        ("self", "IN", "체크섬이 맞으면 사용자 폴더에 풂"),
        ("call", "U", "ED", "입력 켜기 (필요하면)"),
        ("call", "U", "ED", "샘플 가져오기 (선택)"),
        ("call", "ED", "R", "qaplay settings"),
        ("reply", "R", "ED", "지금 쓰이는 값과 문제"),
    ]
    return sequence("d9", parts, steps, "새 프로젝트에서 패키지를 설치하고, 설정 화면의 설치 버튼이 릴리스에서 러너 묶음을 받아 체크섬을 확인해 풀고, 입력을 켜고 샘플을 가져오는 순서")


def bug_states():
    s = Svg("d10", 1020, 340)
    y = 130
    states = [("open", 230), ("resolved", 470), ("verified", 710), ("closed", 930)]
    w, h = 120, 44
    s.add('<circle class="d-fill" cx="36" cy="%d" r="8"/>' % y)
    s.line([(44, y), (230 - w / 2, y)], end="a")
    s.label(104, y - 24, "러너가 올림")
    s.label(104, y - 8, "제보, 탐색")
    for name, x in states:
        s.rect(x - w / 2, y - h / 2, w, h, "d-box d-soft", 14)
        s.text(x, y + 4.5, name, "d-t d-b d-mono")
    s.line([(230 + w / 2, y), (470 - w / 2, y)], end="a")
    s.label(350, y - 8, "고쳤다고 표시")
    s.line([(470 + w / 2, y), (710 - w / 2, y)], end="a")
    s.label(590, y - 8, "회귀 규칙이 통과")
    s.line([(710 + w / 2, y), (930 - w / 2, y)], end="a")
    s.label(820, y - 8, "닫음")
    # 자기 자신으로: 다시 남
    s.add('<path class="d-line" d="M%d %d C %d %d, %d %d, %d %d" marker-end="%s"/>' % (210, y - h / 2, 190, 50, 270, 50, 250, y - h / 2, s.marker("a")))
    s.label(230, 46, "다시 남: 횟수 +1")
    # 되돌아오는 길 셋: 아래로 돌아 open으로
    for x, land, depth, text, tx in ((470, 250, 200, "회귀 규칙이 실패", 360), (710, 230, 250, "다시 남: regression", 500), (930, 210, 300, "다시 남: regression", 640)):
        s.line([(x, y + h / 2), (x, depth), (land, depth), (land, y + h / 2)], end="a")
        s.label(tx, depth - 6, text)
    return s.render("버그의 상태: open에서 고쳤다고 표시하면 resolved, 회귀 규칙이 통과하면 verified, 닫으면 closed. 다시 나면 어느 상태에서든 open으로 돌아오고 verified나 closed였으면 regression으로 표시된다")


DIAGRAMS = [
    (overview, "한눈에 보는 배치. 판정은 러너가, 조작은 에이전트가 한다."),
    (assemblies, "어셈블리와 의존. 점선 화살표는 의존(참조)이다. Editor는 Core도, UGUI와 UIToolkit은 Api도 직접 참조한다(선은 줄였다)."),
    (runner_classes, "러너의 갈아 끼우는 자리. 빈 세모는 상속(실선)과 구현(점선)이다."),
    (game_classes, "게임 쪽의 갈아 끼우는 자리. 빈 마름모는 여럿을 가진다는 뜻이다."),
    (run_sequence, "규칙 하나를 돌리는 순서. 실선은 부름, 점선은 돌아오는 답이다."),
    (tap_activity, "tap이 누르기 전에 보는 것. 둥근 끝은 오류 코드로 끝나는 자리다."),
    (failure_sequence, "예외, 크래시, 프리징을 알아채고 복구하는 순서."),
    (explore_sequence, "자동 탐색의 순서."),
    (install_sequence, "새 프로젝트에 설치하는 순서."),
    (bug_states, "버그의 상태."),
]


# ---- 파일로 ----

STYLE = """
svg { color: #5A6675; font-family: "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans KR", sans-serif; }
.d-line { fill: none; stroke: currentColor; stroke-width: 1.3; }
.d-dash { stroke-dasharray: 5 4; }
.d-box { fill: #FFFFFF; stroke: #5A6675; stroke-width: 1.2; }
.d-soft { fill: #E3EEF4; stroke: #2B6C8C; }
.d-group { fill: #F4F6F8; stroke: #D8DEE6; stroke-width: 1.2; stroke-dasharray: 6 4; }
.d-bg { fill: #FFFFFF; stroke: none; }
.d-fill { fill: currentColor; stroke: none; }
.d-hollow { fill: #FFFFFF; stroke: currentColor; stroke-width: 1.3; }
.d-frame { fill: none; stroke: #5A6675; stroke-width: 1; }
.d-tab { fill: #F4F6F8; stroke: #5A6675; stroke-width: 1; }
.d-note { fill: #F4F6F8; stroke: #D8DEE6; stroke-width: 1; }
.d-t { font-size: 13px; fill: #1B2430; stroke: none; }
.d-b { font-weight: 600; }
.d-s { font-size: 11.5px; fill: #5A6675; stroke: none; }
.d-ink { fill: #1B2430; }
.d-mono { font-family: "Cascadia Mono", Consolas, "D2Coding", monospace; }
.d-msg { font-size: 12px; fill: #1B2430; stroke: none; }
.d-n { fill: #2B6C8C; font-weight: 600; }
.d-warn { fill: #FBE9E4; stroke: #B5482A; }
"""


def standalone(svg):
    """혼자 열리는 파일로: 이름 공간과 모양을 넣고 흰 바탕을 깐다(어두운 화면에서도 같은 모양으로 읽힌다)."""
    head, rest = svg.split(">", 1)
    return (head.replace("<svg ", '<svg xmlns="http://www.w3.org/2000/svg" ', 1) + ">"
            + "<style>" + STYLE + "</style>" + '<rect width="100%" height="100%" fill="#FFFFFF"/>' + rest + "\n")


def files(diagrams=None):
    """(파일 이름, 내용, 설명글)을 문서에 나오는 차례로."""
    return [("%02d-%s.svg" % (n, make.__name__.replace("_", "-")), standalone(make()), caption) for n, (make, caption) in enumerate(diagrams or DIAGRAMS, 1)]


def main(folder="architecture", diagrams=None):
    """docs 아래 그 폴더에 그림을 쓴다. 다른 문서의 그림을 그리는 스크립트도 이것을 부른다."""
    import os
    import sys
    folder = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "docs", folder)
    stale = []
    for name, content, _ in files(diagrams):
        path = os.path.join(folder, name)
        if "--check" in sys.argv:
            if not os.path.exists(path) or open(path, encoding="utf-8").read() != content:
                stale.append(name)
            continue
        os.makedirs(folder, exist_ok=True)
        open(path, "w", encoding="utf-8", newline="\n").write(content)
        print(name)
    if stale:
        sys.exit("다시 만들어야 한다 (python " + sys.argv[0] + "): " + ", ".join(stale))


if __name__ == "__main__":
    main()
