"""샘플 상점을 Unity 패키지의 Samples~ 폴더로 복사한다.

    python scripts/sync_sample.py          # 복사한다
    python scripts/sync_sample.py --check  # 같은지만 본다(다르면 종료 코드 1)

원본은 unity/Assets/Sample 이다(저장소의 프로젝트와 테스트가 그것을 쓴다). 패키지를 설치한 사람은
Package Manager나 설정 화면의 "샘플 가져오기"로 사본(Samples~/Shop)을 자기 프로젝트에 가져온다.
샘플을 고쳤으면 이 스크립트를 돌려 사본을 맞춘다. 맞추지 않으면 PlayMode 테스트(SampleCopyTests)가 알린다.
"""
import filecmp
import os
import shutil
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SOURCE = os.path.join(ROOT, "unity", "Assets", "Sample")
COPY = os.path.join(ROOT, "unity", "Packages", "com.qaplay.core", "Samples~", "Shop")


def files(folder):
    found = set()
    for where, _, names in os.walk(folder):
        for name in names:
            found.add(os.path.relpath(os.path.join(where, name), folder).replace(os.sep, "/"))
    return found


def differences():
    source, copy = files(SOURCE), files(COPY) if os.path.isdir(COPY) else set()
    different = sorted(source ^ copy)
    different += sorted(name for name in source & copy
                        if not filecmp.cmp(os.path.join(SOURCE, name), os.path.join(COPY, name), shallow=False))
    return different


def main(argv):
    if "--check" in argv:
        different = differences()
        for name in different:
            print("differs: " + name)
        print("the sample copy in the package is %s" % ("out of date: run python scripts/sync_sample.py" if different else "up to date"))
        sys.exit(1 if different else 0)
    shutil.rmtree(COPY, ignore_errors=True)
    shutil.copytree(SOURCE, COPY)
    print("copied %d files to %s" % (len(files(COPY)), os.path.relpath(COPY, ROOT)))


if __name__ == "__main__":
    main(sys.argv)
