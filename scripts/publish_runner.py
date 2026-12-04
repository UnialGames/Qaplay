"""배포용 러너 묶음을 만든다: dist/qaplay-runner-<rid>.zip 과 그 체크섬(.sha256).

    python scripts/publish_runner.py win-x64            # win-x64, osx-arm64, osx-x64, linux-x64
    python scripts/publish_runner.py win-x64 --tag v0.3.0

묶음에는 .NET이 들어 있다(받은 사람이 .NET을 설치하지 않아도 된다). 모듈(xlsx, google, jira, notion)도 함께 넣는다.
릴리스 워크플로(.github/workflows/release.yml)와 사람이 같은 스크립트를 쓴다. Unity의 "러너 설치" 버튼이 이 묶음을 받아 푼다.
--tag를 주면 그 태그가 러너와 Unity 패키지의 버전(v + 버전)과 같은지 먼저 본다: 버전이 어긋난 릴리스를 만들지 않는다.
"""
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def versions():
    project = open(os.path.join(ROOT, "runner", "qaplay.csproj"), encoding="utf-8").read()
    runner = re.search(r"<Version>([^<]+)</Version>", project).group(1)
    package = json.load(open(os.path.join(ROOT, "unity", "Packages", "com.qaplay.core", "package.json"), encoding="utf-8"))["version"]
    info = open(os.path.join(ROOT, "unity", "Packages", "com.qaplay.core", "Runtime", "QaplayInfo.cs"), encoding="utf-8").read()
    agent = re.search(r'AgentVersion = "([^"]+)"', info).group(1)
    return runner, package, agent


def main(argv):
    if len(argv) < 2 or argv[1].startswith("-"):
        sys.exit(__doc__)
    rid = argv[1]
    runner, package, agent = versions()
    if not runner == package == agent:
        sys.exit("the runner is %s, the Unity package %s and its agent (QaplayInfo.AgentVersion) %s: they are released together, make them the same"
                 % (runner, package, agent))
    if "--tag" in argv:
        tag = argv[argv.index("--tag") + 1]
        if tag != "v" + runner:
            sys.exit("the tag is %s but the version is %s: the tag must be v%s" % (tag, runner, runner))

    dist = os.path.join(ROOT, "dist")
    stage = os.path.join(dist, "qaplay-runner-" + rid)
    shutil.rmtree(stage, ignore_errors=True)
    os.makedirs(dist, exist_ok=True)
    # 먼저 여느 빌드: 모듈을 만든다(bin/Release/net10.0/modules). 모듈은 어느 OS에서나 같은 파일이다
    subprocess.run(["dotnet", "build", os.path.join(ROOT, "runner"), "-c", "Release"], check=True)
    # 그다음 러너만 .NET을 넣어 낸다. 여기서 모듈까지 만들면 모듈마다 .NET이 한 벌씩 들어간다(그렇게 148 MB가 나왔었다)
    # 폴더째 낸다(파일 하나로 뭉치지 않는다): 모듈을 실행할 때 옆 폴더에서 읽기 때문이다
    subprocess.run(["dotnet", "publish", os.path.join(ROOT, "runner"), "-c", "Release", "-r", rid, "--self-contained", "true",
                    "-p:QaplayModules=false", "-p:DebugType=none", "-o", stage], check=True)
    # 모듈을 러너 옆에 넣는다
    modules = os.path.join(ROOT, "runner", "bin", "Release", "net10.0", "modules")
    shutil.copytree(modules, os.path.join(stage, "modules"), ignore=shutil.ignore_patterns("*.pdb"))

    archive = stage + ".zip"
    with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for folder, _, files in os.walk(stage):
            for name in sorted(files):
                path = os.path.join(folder, name)
                z.write(path, os.path.relpath(path, stage).replace(os.sep, "/"))
    digest = hashlib.sha256(open(archive, "rb").read()).hexdigest()
    with open(archive + ".sha256", "w", encoding="ascii", newline="\n") as f:
        f.write("%s  %s\n" % (digest, os.path.basename(archive)))
    shutil.rmtree(stage)
    print("%s  %.1f MB  sha256 %s" % (archive, os.path.getsize(archive) / 1e6, digest))


if __name__ == "__main__":
    main(sys.argv)
