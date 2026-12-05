using System.Diagnostics;
using System.IO;
using UnityEngine;

namespace Qaplay.Editor
{
    /// <summary>
    /// 프로젝트 폴더에 두는 실행 스크립트(qaplay.cmd, qaplay). 러너를 PATH에 넣지 않아도 이 폴더의 터미널과 CI에서 qaplay를 부를 수 있게 한다.
    /// 이 PC의 경로를 담지 않아 저장소에 넣는다: 어느 PC(빌드 서버 포함)에서든 이 패키지 버전의 러너를 사용자 폴더(.qaplay/runner/버전)에서 부르고,
    /// 없으면 에디터의 설치(QaplayRunnerInstall)와 같은 곳에서 받아 체크섬을 확인하고 그 폴더에 푼다. QAPLAY_RUNNER를 주면 그 러너를 부른다.
    /// 패키지가 읽기 전용(Git으로 받음)이어도 되도록 프로젝트 폴더에 쓴다.
    /// </summary>
    public static class QaplayScripts
    {
        /// <summary>스크립트의 둘째 줄에 적는 표시. 이 패키지 버전으로 다시 만들어야 하는지 가린다.</summary>
        const string Mark = "qaplay-script ";

        const string Note = "Made by Project Settings > qaplay; commit it. On any PC (a build server too) it runs the qaplay runner of this version from the user folder "
                            + "(.qaplay/runner), downloading it there once when it is not there. QAPLAY_RUNNER runs another runner, QAPLAY_RELEASES downloads from another place.";

        public static string Windows(string folder) => Path.Combine(folder, "qaplay.cmd");
        public static string Unix(string folder) => Path.Combine(folder, "qaplay");

        /// <summary>
        /// Windows 스크립트. 받는 일은 Windows에 늘 있는 PowerShell 5.1이 한다. 값은 환경 변수로 넘겨 따옴표가 겹치지 않게 하고,
        /// 레이블(goto)을 쓰지 않는다: 줄 끝이 LF로 받아진 .cmd에서는 레이블이 어긋난다.
        /// </summary>
        public static string WindowsText(string version) =>
            "@echo off\r\n"
            + "rem " + Mark + version + "\r\n"
            + "rem " + Note + "\r\n"
            + "setlocal\r\n"
            + "set \"QAPLAY_DIR=%USERPROFILE%\\.qaplay\"\r\n"
            + "if defined QAPLAY_HOME set \"QAPLAY_DIR=%QAPLAY_HOME%\"\r\n"
            + "set \"QAPLAY_EXE=%QAPLAY_DIR%\\runner\\" + version + "\\qaplay.exe\"\r\n"
            + "if defined QAPLAY_RUNNER set \"QAPLAY_EXE=%QAPLAY_RUNNER%\"\r\n"
            + "set \"QAPLAY_SOURCE=" + QaplayRunnerInstall.DefaultSource + "\"\r\n"
            + "if defined QAPLAY_RELEASES set \"QAPLAY_SOURCE=%QAPLAY_RELEASES%\"\r\n"
            + "if not exist \"%QAPLAY_EXE%\" if not defined QAPLAY_RUNNER powershell -NoProfile -ExecutionPolicy Bypass -Command \""
            + "$ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; [Net.ServicePointManager]::SecurityProtocol=[Net.ServicePointManager]::SecurityProtocol -bor 3072; "
            + "$u=$env:QAPLAY_SOURCE.Trim().TrimEnd('/')+'/v" + version + "/qaplay-runner-win-x64.zip'; $f=Split-Path $env:QAPLAY_EXE; $w=$f+'.installing'; $z=$w+'.zip'; "
            + "try { [Console]::Error.WriteLine('qaplay: downloading the runner " + version + " from '+$u); New-Item -ItemType Directory -Force (Split-Path $f) | Out-Null; "
            + "if (Test-Path $w) { Remove-Item -Recurse -Force $w }; Invoke-WebRequest -UseBasicParsing $u -OutFile $z; Invoke-WebRequest -UseBasicParsing ($u+'.sha256') -OutFile ($z+'.sha256'); "
            + "$e=((Get-Content -Raw ($z+'.sha256')).Trim() -split '\\s+')[0]; $a=(Get-FileHash -Algorithm SHA256 $z).Hash; "
            + "if ($e -ne $a) { throw ('the download does not match its checksum (expected '+$e+', got '+$a+')') }; Expand-Archive $z $w; "
            + "if (-not (Test-Path ($w+'\\qaplay.exe'))) { throw 'the download has no qaplay.exe in it' }; if (Test-Path $f) { Remove-Item -Recurse -Force $f }; Move-Item $w $f "
            + "} catch { [Console]::Error.WriteLine('qaplay: the runner was not installed: '+$_); exit 1 } "
            + "finally { Remove-Item -Force -ErrorAction SilentlyContinue $z, ($z+'.sha256'); if (Test-Path $w) { Remove-Item -Recurse -Force $w } }\" || exit /b 2\r\n"
            + "\"%QAPLAY_EXE%\" %*\r\n";

        /// <summary>Mac과 Linux 스크립트. curl, sha256sum(없으면 shasum), unzip을 쓴다.</summary>
        public static string UnixText(string version) =>
            "#!/bin/sh\n"
            + "# " + Mark + version + "\n"
            + "# " + Note + "\n"
            + "runner=\"$QAPLAY_RUNNER\"\n"
            + "if [ -z \"$runner\" ]; then\n"
            + "  case \"$(uname -s)-$(uname -m)\" in\n"
            + "    Darwin-arm64) platform=osx-arm64 ;;\n"
            + "    Darwin-*) platform=osx-x64 ;;\n"
            + "    *) platform=linux-x64 ;;\n"
            + "  esac\n"
            + "  folder=\"${QAPLAY_HOME:-$HOME/.qaplay}/runner/" + version + "\"\n"
            + "  runner=\"$folder/qaplay\"\n"
            + "  if [ ! -f \"$runner\" ]; then\n"
            + "    source=\"${QAPLAY_RELEASES:-" + QaplayRunnerInstall.DefaultSource + "}\"\n"
            + "    url=\"${source%/}/v" + version + "/qaplay-runner-$platform.zip\"\n"
            + "    work=\"$folder.installing\"\n"
            + "    echo \"qaplay: downloading the runner " + version + " from $url\" >&2\n"
            + "    mkdir -p \"$(dirname \"$folder\")\" && rm -rf \"$work\" \"$work.zip\" &&\n"
            + "      curl -fsSL -o \"$work.zip\" \"$url\" &&\n"
            + "      expected=$(curl -fsSL \"$url.sha256\" | cut -d' ' -f1) &&\n"
            + "      actual=$( (sha256sum \"$work.zip\" 2>/dev/null || shasum -a 256 \"$work.zip\") | cut -d' ' -f1) &&\n"
            + "      { [ -n \"$expected\" ] && [ \"$expected\" = \"$actual\" ] || { echo \"qaplay: the download does not match its checksum\" >&2; false; }; } &&\n"
            + "      unzip -q \"$work.zip\" -d \"$work\" && [ -f \"$work/qaplay\" ] && chmod +x \"$work/qaplay\" && rm -rf \"$folder\" && mv \"$work\" \"$folder\"\n"
            + "    status=$?\n"
            + "    rm -rf \"$work\" \"$work.zip\"\n"
            + "    if [ $status -ne 0 ]; then echo \"qaplay: the runner was not installed\" >&2; exit 2; fi\n"
            + "  fi\n"
            + "fi\n"
            + "exec \"$runner\" \"$@\"\n";

        public enum State { Missing, Current, Outdated }

        /// <summary>프로젝트 폴더의 스크립트가 있는지, 이 버전을 부르는지.</summary>
        public static State Check(string folder, string version)
        {
            string file = Application.platform == RuntimePlatform.WindowsEditor ? Windows(folder) : Unix(folder);
            if (!File.Exists(file)) return State.Missing;
            string[] lines = File.ReadAllLines(file);
            string expected = (Application.platform == RuntimePlatform.WindowsEditor ? "rem " : "# ") + Mark + version;
            return lines.Length > 1 && lines[1] == expected ? State.Current : State.Outdated;
        }

        /// <summary>두 스크립트를 만든다(다시 만들면 덮어쓴다).</summary>
        public static void Write(string folder, string version)
        {
            File.WriteAllText(Windows(folder), WindowsText(version));
            string unix = Unix(folder);
            File.WriteAllText(unix, UnixText(version));
            if (Application.platform != RuntimePlatform.WindowsEditor)
            {
                // 실행할 수 있게 한다. Unity의 .NET에는 파일 권한을 바꾸는 API가 없다
                try
                {
                    using (Process chmod = Process.Start(new ProcessStartInfo("chmod", "+x \"" + unix + "\"") { UseShellExecute = false, CreateNoWindow = true }))
                        chmod?.WaitForExit(5000);
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    // chmod가 없다: sh qaplay로 부르면 된다
                }
            }
        }
    }
}
