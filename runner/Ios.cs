using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Qaplay.Runner
{
    /// <summary>러너가 띄워 두는 도구 하나(포트를 잇는 것, 앱의 콘솔). 닫으면(Dispose) 끝낸다.</summary>
    interface IToolRun : IDisposable
    {
        bool HasExited { get; }
        int? ExitCode { get; }
        /// <summary>도구가 마지막으로 한 말(실패를 알릴 때 싣는다).</summary>
        string Said { get; }
    }

    /// <summary>
    /// iOS 기기를 다루는 도구(전략): 기기 목록, 포트 잇기, 앱 띄우기, 앱이 설치되어 있는지.
    /// 실행 대상(IosTarget)은 도구가 무엇인지 모른다. 도구의 명령줄은 구현 하나에만 있다.
    /// 지금은 Mac의 Xcode 도구(XcodeTools) 하나다. 다른 도구(pymobiledevice3, go-ios: Windows의 러너나 iOS 16 이하)는
    /// 이것을 하나 더 만들어 From에서 고르게 한다.
    /// </summary>
    abstract class IosTools
    {
        public struct Device
        {
            public string udid, state, name;
            /// <summary>쓸 수 있는지(이 Mac과 짝을 맺었고 닿을 수 있다).</summary>
            public bool ready;
        }

        public abstract List<Device> Devices();

        /// <summary>이 PC의 포트를 기기의 포트로 잇는다. 돌려준 것을 닫을 때까지 이어져 있다.</summary>
        public abstract IToolRun Forward(string udid, int localPort, int devicePort);

        /// <summary>
        /// 앱을 (떠 있으면 끝내고) 띄운다. 돌려준 것은 앱이 끝나면 끝나고, 앱이 찍는 말은 logPath에 쌓인다.
        /// </summary>
        public abstract IToolRun Launch(string udid, string bundle, string logPath);

        public abstract bool Installed(string udid, string bundle);

        public static IosTools From(Args args) => new XcodeTools(args.Get("iproxy", null));

        /// <summary>쓸 수 있는 기기가 하나뿐이면 그 UDID. 없거나 여럿이면 무엇을 하면 되는지와 함께 알린다(Adb.Only와 같다).</summary>
        public static string Only(List<Device> devices)
        {
            List<Device> ready = devices.FindAll(d => d.ready);
            if (ready.Count == 1) return ready[0].udid;
            if (ready.Count == 0)
                throw new UsageException("no iOS device is connected" + (devices.Count > 0 ? " (" + devices[0].name + " is " + devices[0].state + ")" : "")
                                         + ": connect one with a cable, unlock it and trust this Mac");
            throw new UsageException(ready.Count + " iOS devices are connected (" + string.Join(", ", ready.ConvertAll(d => d.udid))
                                     + "): pick one in the settings (Unity: Project Settings > qaplay) or give --device UDID");
        }
    }

    /// <summary>
    /// Mac의 Xcode 도구: 기기 목록과 앱 띄우기는 xcrun devicectl(Xcode 16 이상, iOS 17 이상의 기기), 포트 잇기는 iproxy(libusbmuxd).
    /// 2026-11-29: 명령의 형식은 문서와 다른 도구의 소스에서 확인했고, 실제 Mac과 기기에서는 아직 돌려 보지 않았다(docs/ios.md의 확인 순서).
    /// </summary>
    sealed class XcodeTools : IosTools
    {
        readonly string m_Iproxy;

        public XcodeTools(string iproxy)
        {
            m_Iproxy = iproxy;
        }

        // iproxy를 찾는다. 순서: --iproxy로 준 경로, PATH, Homebrew의 폴더.
        // Unity 에디터가 부른 러너는 터미널의 PATH를 물려받지 못해(Finder나 Hub에서 띄운 앱) Homebrew의 폴더를 따로 본다
        string Iproxy()
        {
            if (m_Iproxy != null) return m_Iproxy;
            var folders = new List<string>((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)) { "/opt/homebrew/bin", "/usr/local/bin" };
            foreach (string folder in folders)
                if (folder.Length > 0 && File.Exists(Path.Combine(folder, "iproxy")))
                    return Path.Combine(folder, "iproxy");
            throw new UsageException("iproxy was not found; install it (brew install libimobiledevice) or pass --iproxy PATH");
        }

        // devicectl의 결과(JSON)는 파일로 받는다. 표준 출력에는 사람에게 보여 주는 표가 섞인다
        static Dictionary<string, object> Devicectl(params string[] arguments)
        {
            string file = Path.GetTempFileName();
            try
            {
                var all = new List<string> { "devicectl" };
                all.AddRange(arguments);
                all.AddRange(new[] { "--quiet", "--json-output", file });
                Run("xcrun", all.ToArray());
                var json = Json.Parse(File.ReadAllText(file)) as Dictionary<string, object>;
                return json?.GetValueOrDefault("result") as Dictionary<string, object> ?? new Dictionary<string, object>();
            }
            catch (FormatException e)
            {
                throw new UsageException("cannot read what devicectl " + string.Join(" ", arguments) + " said: " + e.Message);
            }
            finally
            {
                File.Delete(file);
            }
        }

        static string Run(string tool, params string[] arguments)
        {
            var start = new ProcessStartInfo(tool) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            try
            {
                using Process process = Process.Start(start);
                // 두 통로를 함께 읽는다: 하나만 읽으면 다른 쪽이 차서 도구가 멈출 수 있다
                var error = process.StandardError.ReadToEndAsync();
                string output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0)
                    throw new UsageException(tool + " " + string.Join(" ", arguments) + " failed: " + (error.Result + output).Trim());
                return output;
            }
            catch (Win32Exception e)
            {
                throw new UsageException("cannot run " + tool + ": " + e.Message + " (iOS devices need a Mac with Xcode 16 or later)");
            }
        }

        public override List<Device> Devices() => ParseDevices(Devicectl("list", "devices"));

        /// <summary>"devicectl list devices"의 result를 읽는다. UDID가 없는 것(기기가 아닌 것)은 건너뛴다.</summary>
        public static List<Device> ParseDevices(Dictionary<string, object> result)
        {
            var devices = new List<Device>();
            if (!(result.GetValueOrDefault("devices") is List<object> list)) return devices;
            foreach (object entry in list)
            {
                if (!(entry is Dictionary<string, object> device)) continue;
                var hardware = device.GetValueOrDefault("hardwareProperties") as Dictionary<string, object>;
                var properties = device.GetValueOrDefault("deviceProperties") as Dictionary<string, object>;
                var connection = device.GetValueOrDefault("connectionProperties") as Dictionary<string, object>;
                if (!(hardware?.GetValueOrDefault("udid") is string udid)) continue;
                string pairing = connection?.GetValueOrDefault("pairingState") as string ?? "unknown";
                string tunnel = connection?.GetValueOrDefault("tunnelState") as string ?? "unknown";
                devices.Add(new Device
                {
                    udid = udid,
                    name = properties?.GetValueOrDefault("name") as string ?? hardware.GetValueOrDefault("marketingName") as string ?? "",
                    // 케이블로 꽂혀 있어도 쓰기 전에는 tunnelState가 disconnected다. 닿을 수 없는 것은 unavailable로 나온다
                    ready = pairing == "paired" && tunnel != "unavailable",
                    state = pairing == "paired" ? tunnel : pairing,
                });
            }
            return devices;
        }

        public override bool Installed(string udid, string bundle) =>
            Devicectl("device", "info", "apps", "--device", udid, "--bundle-id", bundle).GetValueOrDefault("apps") is List<object> apps && apps.Count > 0;

        public override IToolRun Forward(string udid, int localPort, int devicePort)
        {
            var run = new ToolProcess(Iproxy(), null, "-u", udid, localPort + ":" + devicePort);
            // iproxy가 이 PC의 포트를 열 때까지 기다린다(붙기만 하는 명령은 잇자마자 접속한다)
            long deadline = Environment.TickCount64 + 5000;
            while (true)
            {
                if (run.HasExited)
                {
                    string said = run.Said;
                    run.Dispose();
                    // ponytail: 앞의 러너가 남긴 iproxy가 그 포트를 쥐고 있으면 여기서 멈춘다. 그런 일이 잦으면 남은 것을 찾아 끝낸다
                    throw new UsageException("iproxy could not forward port " + localPort + " to the device " + udid + ": " + said);
                }
                try
                {
                    new TcpClient("127.0.0.1", localPort).Dispose();
                    return run;
                }
                catch (SocketException)
                {
                    if (Environment.TickCount64 > deadline) return run; // 접속은 뒤에서 다시 해 본다
                    Thread.Sleep(50);
                }
            }
        }

        // --console: 앱이 찍는 말을 받아 오고 앱이 끝날 때까지 기다린다. 그래서 이 프로세스가 끝났으면 앱이 끝난 것이다
        // --terminate-existing: 떠 있는 앱은 끝내고 처음 상태에서 띄운다
        public override IToolRun Launch(string udid, string bundle, string logPath) =>
            new ToolProcess("xcrun", logPath, "devicectl", "device", "process", "launch", "--device", udid, "--terminate-existing", "--console", bundle);
    }

    /// <summary>띄워 둔 도구의 프로세스. 한 말은 logPath에 쌓고(있으면), 러너가 끝나면 함께 끝낸다.</summary>
    sealed class ToolProcess : IToolRun
    {
        const int TailChars = 2000;

        readonly Process m_Process;
        readonly StreamWriter m_Log;
        readonly StringBuilder m_Tail = new StringBuilder();
        readonly object m_Gate = new object();
        bool m_Closed;

        public ToolProcess(string tool, string logPath, params string[] arguments)
        {
            var start = new ProcessStartInfo(tool) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            if (logPath != null) m_Log = new StreamWriter(new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false));
            try
            {
                m_Process = Process.Start(start);
            }
            catch (Win32Exception e)
            {
                m_Log?.Dispose();
                throw new UsageException("cannot run " + tool + ": " + e.Message + " (iOS devices need a Mac with Xcode 16 or later)");
            }
            m_Process.OutputDataReceived += (_, line) => Heard(line.Data);
            m_Process.ErrorDataReceived += (_, line) => Heard(line.Data);
            m_Process.BeginOutputReadLine();
            m_Process.BeginErrorReadLine();
            // 러너가 끝나면 남지 않게 한다(붙기만 하는 명령은 따로 끝내 주는 곳이 없다)
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Dispose();
        }

        void Heard(string line)
        {
            if (line == null) return;
            lock (m_Gate)
            {
                if (m_Closed) return;
                m_Log?.WriteLine(line);
                m_Log?.Flush();
                m_Tail.AppendLine(line);
                if (m_Tail.Length > TailChars) m_Tail.Remove(0, m_Tail.Length - TailChars);
            }
        }

        public bool HasExited => m_Process.HasExited;
        public int? ExitCode => m_Process.HasExited ? m_Process.ExitCode : (int?)null;

        public string Said
        {
            get { lock (m_Gate) return m_Tail.ToString().Trim(); }
        }

        public void Dispose()
        {
            lock (m_Gate)
            {
                if (m_Closed) return;
            }
            try
            {
                if (!m_Process.HasExited) m_Process.Kill(true);
                m_Process.WaitForExit(5000);
            }
            catch (Exception e) when (e is InvalidOperationException || e is Win32Exception)
            {
                // 이미 끝난 프로세스
            }
            lock (m_Gate)
            {
                m_Closed = true;
                m_Log?.Dispose();
            }
        }
    }

    /// <summary>
    /// iOS 기기. 번들 ID를 알면 러너가 앱을 띄우고 다시 띄운다. 모르면 기기에서 떠 있는 앱에 붙기만 한다.
    /// 이 PC의 포트를 기기의 에이전트 포트로 이어(USB) 그리로 이야기한다. 게임이 러너에 접속하는 방식이면 잇지 않는다.
    /// Android와 다른 점: OS가 띄우는 창(권한)을 미리 막을 방법이 없고, OS의 지표(CPU, 메모리, 발열, 배터리)를 밖에서 읽지 못한다.
    /// </summary>
    sealed class IosTarget : GameTarget
    {
        readonly IosTools m_Tools;
        readonly string m_Device, m_Bundle;
        readonly Launching m_Launch;
        IToolRun m_Forward, m_App;
        int m_ForwardPort;

        public IosTarget(IosTools tools, string device, string bundle, Launching launch)
        {
            m_Tools = tools;
            m_Device = device;
            m_Bundle = bundle;
            m_Launch = launch;
        }

        public override string Kind => "ios";
        public override bool CanLaunch => m_Bundle != null;
        // 앱의 콘솔을 쥔 도구가 끝났으면 앱이 끝난 것이다
        public override bool HasExited => m_App != null && m_App.HasExited;

        string LogPath => m_Launch.Saved("ios.log");

        // 접속할 때마다 불린다. 이어 둔 것이 살아 있으면 그대로 쓴다
        public override void Prepare(int port)
        {
            if (m_Forward != null && !m_Forward.HasExited && m_ForwardPort == port) return;
            m_Forward?.Dispose();
            m_Forward = m_Tools.Forward(m_Device, port, Defaults.AgentPort);
            m_ForwardPort = port;
        }

        public override void Launch()
        {
            if (m_Bundle == null) return;
            Directory.CreateDirectory(m_Launch.artifacts);
            ExitNote = null;
            m_App?.Dispose();
            // 실행 인자는 주지 않는다(Android와 같다): 기기의 게임은 빌드에 든 설정대로 기다리거나 접속해 온다
            m_App = m_Tools.Launch(m_Device, m_Bundle, LogPath);
            m_Launch.WaitForAgent(() => m_App.HasExited ? Failed() : (int?)null);
        }

        // 띄우지 못했으면(앱이 없다, 기기가 잠겼다) 도구가 한 말을 그대로 알린다
        int Failed()
        {
            string said = m_App.Said;
            if (said.Length > 0) throw new UsageException("the app " + m_Bundle + " did not stay up on " + m_Device + ": " + said);
            return m_App.ExitCode ?? -1;
        }

        public override bool LooksCrashed() => HasExited;

        public override string Stop(string saveLogAs, bool crashed)
        {
            if (m_App == null) return null;
            string saved = m_Launch.Saved(saveLogAs);
            if (crashed)
            {
                // 죽는 중인 앱이 마지막 말을 다 찍을 때까지 잠깐 기다린다
                long deadline = Environment.TickCount64 + 10000;
                while (!m_App.HasExited && Environment.TickCount64 < deadline) Thread.Sleep(100);
            }
            if (m_App.HasExited) ExitNote = "the game exited (devicectl ended with code " + m_App.ExitCode + ")";
            // ponytail: 콘솔을 쥔 도구만 끝낸다. 앱이 기기에 남아 있을 수 있고, 다음에 띄울 때 끝난다(--terminate-existing).
            // 끝까지 끄려면 devicectl device info apps → processes로 pid를 찾아 device process terminate --pid
            m_App.Dispose();
            m_App = null;
            if (saved == null || !File.Exists(LogPath)) return null;
            File.Copy(LogPath, saved, true);
            return saved;
        }
    }
}
