using System;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Qaplay.Editor
{
    /// <summary>
    /// 러너를 받아서 설치한다. 이 패키지와 같은 버전의 러너를 GitHub 릴리스에서 받아 이 PC의 사용자 폴더에 푼다:
    /// 사용자 폴더/.qaplay/runner/버전/qaplay(.exe). 프로젝트가 달라도 같은 버전이면 한 번만 받는다.
    /// 받은 묶음에는 .NET이 들어 있어 따로 설치할 것이 없다. 묶음은 scripts/publish_runner.py가 만든다.
    /// </summary>
    public static class QaplayRunnerInstall
    {
        /// <summary>릴리스가 있는 곳. 환경 변수 QAPLAY_RELEASES로 바꾼다(사내 미러, 확인용 서버).</summary>
        public const string DefaultSource = "https://github.com/UnialGames/Qaplay/releases/download";

        /// <summary>받을 러너의 버전: 이 패키지의 버전과 같다.</summary>
        public static string Version =>
            UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(QaplayRunnerInstall).Assembly)?.version ?? "0.0.0";

        /// <summary>이 PC에 맞는 묶음의 이름에 들어가는 값: win-x64, osx-arm64, osx-x64, linux-x64.</summary>
        public static string Platform
        {
            get
            {
                switch (Application.platform)
                {
                    case RuntimePlatform.WindowsEditor: return "win-x64";
                    case RuntimePlatform.OSXEditor: return RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "osx-arm64" : "osx-x64";
                    default: return "linux-x64";
                }
            }
        }

        static string FileName => Application.platform == RuntimePlatform.WindowsEditor ? "qaplay.exe" : "qaplay";

        /// <summary>이 버전의 러너를 두는 폴더. 토큰과 같은 사용자 폴더 아래다(QAPLAY_HOME으로 바꾼다).</summary>
        public static string Folder => Path.Combine(Path.GetDirectoryName(AgentSettings.TokenFile), "runner", Version);

        /// <summary>설치된 이 버전의 러너. 없으면 null.</summary>
        public static string Installed
        {
            get
            {
                string file = Path.Combine(Folder, FileName);
                return File.Exists(file) ? file : null;
            }
        }

        public static string Url
        {
            get
            {
                string source = Environment.GetEnvironmentVariable("QAPLAY_RELEASES");
                if (string.IsNullOrWhiteSpace(source)) source = DefaultSource;
                return source.Trim().TrimEnd('/') + "/v" + Version + "/qaplay-runner-" + Platform + ".zip";
            }
        }

        /// <summary>
        /// 받아서 푼다. 잘됐으면 null, 아니면 사람에게 보여 줄 까닭.
        /// progress는 얼마나 됐는지(0~1)와 무엇을 하는 중인지를 받고, 그만두라면 true를 돌려준다.
        /// </summary>
        public static string Install(Func<float, string, bool> progress)
        {
            // 패키지의 버전과 플랫폼은 이 스레드(메인)에서만 읽을 수 있다. 받는 스레드에는 값으로 넘긴다
            string url = Url, folder = Folder, version = Version, platform = Platform;
            string work = folder + ".installing";
            string zip = work + ".zip";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(folder));
                if (Directory.Exists(work)) Directory.Delete(work, true);

                // 받는 일은 다른 스레드에서 한다. 이 스레드는 진행을 보여 주고 그만두기를 받는다
                using var cancel = new CancellationTokenSource();
                long got = 0, total = 0;
                Task<string> download = Task.Run(() => Download(url, zip, version, platform, cancel.Token, (done, all) =>
                {
                    Interlocked.Exchange(ref got, done);
                    Interlocked.Exchange(ref total, all);
                }));
                while (!download.IsCompleted)
                {
                    long all = Interlocked.Read(ref total), done = Interlocked.Read(ref got);
                    string text = "Downloading the runner " + version + " (" + platform + ")"
                                  + (all > 0 ? ": " + done / 1048576 + " of " + all / 1048576 + " MB" : "...");
                    if (progress(all > 0 ? 0.9f * done / all : 0f, text)) cancel.Cancel();
                    Thread.Sleep(50);
                }
                if (cancel.IsCancellationRequested) return "cancelled";
                string problem = download.Result;
                if (problem != null) return problem;

                progress(0.92f, "Checking the download...");
                string expected = Checksum(url);
                if (expected == null) return "the checksum of the download is not there (" + url + ".sha256): it was not installed";
                string actual = Sha256(zip);
                if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                    return "the download does not match its checksum: it was not installed (expected " + expected + ", got " + actual + ")";

                progress(0.95f, "Unpacking...");
                Unpack(zip, work);
                if (!File.Exists(Path.Combine(work, FileName))) return "the download has no " + FileName + " in it: it was not installed";
                if (Application.platform != RuntimePlatform.WindowsEditor) MakeRunnable(Path.Combine(work, FileName));
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
                Directory.Move(work, folder);
                return null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException || e is AggregateException)
            {
                return "could not install into " + folder + ": " + (e.InnerException ?? e).Message;
            }
            finally
            {
                try
                {
                    if (File.Exists(zip)) File.Delete(zip);
                    if (Directory.Exists(work)) Directory.Delete(work, true);
                }
                catch (IOException)
                {
                    // 다음에 설치할 때 치운다
                }
            }
        }

        // 묶음을 파일로 받는다. 잘됐으면 null, 아니면 까닭
        static string Download(string url, string file, string version, string platform, CancellationToken cancel, Action<long, long> progress)
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
                using HttpResponseMessage response = http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel).GetAwaiter().GetResult();
                if ((int)response.StatusCode == 404)
                    return "no runner has been released for version " + version + " on " + platform + " (" + url + "). "
                           + "A package installed from a branch can be ahead of the releases: install a released version, or build the runner from the repository";
                if (!response.IsSuccessStatusCode) return "the download failed: " + (int)response.StatusCode + " " + response.ReasonPhrase + " (" + url + ")";
                long all = response.Content.Headers.ContentLength ?? 0, done = 0;
                using Stream from = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult();
                using var to = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None);
                var buffer = new byte[81920];
                int read;
                while ((read = from.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    to.Write(buffer, 0, read);
                    progress(done += read, all);
                }
                return null;
            }
            catch (OperationCanceledException)
            {
                return "cancelled";
            }
            catch (Exception e) when (e is HttpRequestException || e is IOException)
            {
                return "the download failed: " + (e.InnerException ?? e).Message + " (" + url + ")";
            }
        }

        // 묶음 옆의 체크섬 파일("해시  파일 이름")에서 해시를 읽는다. 없으면 null
        static string Checksum(string url)
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(1) };
                using HttpResponseMessage response = http.GetAsync(url + ".sha256").GetAwaiter().GetResult();
                if (!response.IsSuccessStatusCode) return null;
                string[] parts = response.Content.ReadAsStringAsync().GetAwaiter().GetResult().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                return parts.Length > 0 && parts[0].Length == 64 ? parts[0] : null;
            }
            catch (Exception e) when (e is HttpRequestException || e is IOException || e is TaskCanceledException)
            {
                return null;
            }
        }

        static string Sha256(string file)
        {
            using var sha = SHA256.Create();
            using FileStream stream = File.OpenRead(file);
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        // 묶음을 푼다. 묶음 안의 경로가 그 폴더 밖을 가리키면 풀지 않는다
        static void Unpack(string zip, string folder)
        {
            string root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
            Directory.CreateDirectory(folder);
            using ZipArchive archive = ZipFile.OpenRead(zip);
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string path = Path.GetFullPath(Path.Combine(folder, entry.FullName));
                if (!path.StartsWith(root, StringComparison.Ordinal)) throw new InvalidDataException("the download has a path that leaves its folder: " + entry.FullName);
                if (entry.FullName.EndsWith("/", StringComparison.Ordinal))
                {
                    Directory.CreateDirectory(path);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                entry.ExtractToFile(path, true);
            }
        }

        // Mac과 Linux: 푼 파일에는 실행 권한이 없다
        static void MakeRunnable(string file)
        {
            using var chmod = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("chmod", "+x \"" + file + "\"") { UseShellExecute = false, CreateNoWindow = true });
            chmod?.WaitForExit(10000);
        }
    }
}
