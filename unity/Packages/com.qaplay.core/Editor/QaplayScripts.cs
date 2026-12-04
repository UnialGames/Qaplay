using System.Diagnostics;
using System.IO;
using UnityEngine;

namespace Qaplay.Editor
{
    /// <summary>
    /// 프로젝트 폴더에 두는 실행 스크립트(qaplay.cmd, qaplay). 러너를 PATH에 넣지 않아도 이 폴더의 터미널과 CI에서 qaplay를 부를 수 있게 한다.
    /// 이 PC의 러너 경로가 들어 있어 PC마다 만든다. 패키지가 읽기 전용(Git으로 받음)이어도 되도록 프로젝트 폴더에 쓴다.
    /// </summary>
    public static class QaplayScripts
    {
        /// <summary>스크립트의 둘째 줄에 적는 표시. 이 패키지 버전과 러너 경로로 다시 만들어야 하는지 가린다.</summary>
        const string Mark = "qaplay-script ";

        public static string Windows(string folder) => Path.Combine(folder, "qaplay.cmd");
        public static string Unix(string folder) => Path.Combine(folder, "qaplay");

        /// <summary>스크립트의 내용. runner는 이 PC의 러너, version은 이 패키지의 버전이다.</summary>
        public static string WindowsText(string runner, string version) =>
            "@echo off\r\n"
            + "rem " + Mark + version + " " + runner + "\r\n"
            + "rem Made by Project Settings > qaplay. It runs the qaplay runner of this PC; make it again there after updating the package.\r\n"
            + "\"" + runner + "\" %*\r\n";

        public static string UnixText(string runner, string version) =>
            "#!/bin/sh\n"
            + "# " + Mark + version + " " + runner.Replace('\\', '/') + "\n"
            + "# Made by Project Settings > qaplay. It runs the qaplay runner of this PC; make it again there after updating the package.\n"
            + "exec \"" + runner.Replace('\\', '/') + "\" \"$@\"\n";

        public enum State { Missing, Current, Outdated }

        /// <summary>프로젝트 폴더의 스크립트가 있는지, 이 버전과 그 러너를 가리키는지.</summary>
        public static State Check(string folder, string runner, string version)
        {
            string file = Application.platform == RuntimePlatform.WindowsEditor ? Windows(folder) : Unix(folder);
            if (!File.Exists(file)) return State.Missing;
            string[] lines = File.ReadAllLines(file);
            if (lines.Length < 2) return State.Outdated;
            string expected = Application.platform == RuntimePlatform.WindowsEditor ? "rem " + Mark + version + " " + runner : "# " + Mark + version + " " + runner?.Replace('\\', '/');
            return lines[1] == expected ? State.Current : State.Outdated;
        }

        /// <summary>두 스크립트를 만든다(다시 만들면 덮어쓴다).</summary>
        public static void Write(string folder, string runner, string version)
        {
            File.WriteAllText(Windows(folder), WindowsText(runner, version));
            string unix = Unix(folder);
            File.WriteAllText(unix, UnixText(runner, version));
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
