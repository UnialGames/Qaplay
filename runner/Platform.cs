using System;
using System.Collections.Generic;

namespace Qaplay.Runner
{
    /// <summary>
    /// 게임이 도는 곳의 종류(editor, pc, android, ios)마다 하는 일: 설정 파일의 값을 명령의 값으로 옮기기, 대상 만들기,
    /// settings의 점검. 종류의 이름으로 가르는 곳은 여기뿐이다. 종류를 더하면 클래스 하나와 All의 한 줄을 더한다.
    /// 이름의 목록은 Unity와 같이 쓰는 SettingsSchema.TargetKinds이고, 자체 검사가 둘이 같은지 본다.
    /// </summary>
    abstract class Platform
    {
        public static readonly Platform Editor = new EditorPlatform(), Pc = new PcPlatform();
        public static readonly Platform[] All = { Editor, Pc, new AndroidPlatform(), new IosPlatform() };

        public abstract string Name { get; }

        /// <summary>이름으로 찾는다(설정의 target.kind). 없으면 null.</summary>
        public static Platform Named(string name) => Array.Find(All, platform => platform.Name == name);

        /// <summary>기기 쪽 종류(--platform). 기기가 아닌 이름이면 UsageException.</summary>
        public static DevicePlatform Device(string name) =>
            Named(name) as DevicePlatform ?? throw new UsageException("--platform must be " + string.Join(" or ", Array.ConvertAll(Array.FindAll(All, p => p is DevicePlatform), p => p.Name)));

        /// <summary>설정 파일의 target 값을 명령의 값으로 옮긴다(명령줄이 준 값이 이긴다). 명령줄이 다른 종류를 가리키면 옮기지 않는다.</summary>
        public virtual void Fill(Args args, ProjectSettings settings) { }

        /// <summary>명령의 값으로 대상을 만든다. 띄우거나 붙지는 않는다.</summary>
        public abstract GameTarget Target(Args args, GameTarget.Launching launch);

        /// <summary>qaplay settings의 점검: 보여 줄 값을 show(옵션 이름)로 알리고 문제를 더한다. 기기에 닿지 못하면 UsageException이나 IOException.</summary>
        public virtual void Check(Args args, Action<string> show, List<string> problems) { }
    }

    /// <summary>에디터의 Play나 이미 떠 있는 게임: 붙기만 한다.</summary>
    sealed class EditorPlatform : Platform
    {
        public override string Name => "editor";
        public override GameTarget Target(Args args, GameTarget.Launching launch) => new AttachedTarget();
    }

    /// <summary>러너가 띄우는 PC 빌드.</summary>
    sealed class PcPlatform : Platform
    {
        public override string Name => "pc";

        public override void Fill(Args args, ProjectSettings settings)
        {
            if (args.Given("package") || args.Given("device")) return;
            if (settings.TargetValue("app") is string app) args.Fallback("app", settings.PathOf(app));
            if (settings.TargetValue("appArgs") is string appArgs) args.Fallback("app-args", appArgs);
        }

        public override GameTarget Target(Args args, GameTarget.Launching launch) =>
            new PcBuildTarget(args.Get("app", null), args.Get("app-args", ""), launch);

        public override void Check(Args args, Action<string> show, List<string> problems)
        {
            show("app");
            string app = args.Get("app", null);
            if (app == null) problems.Add("the PC build to start is not set (target.app)");
            else if (!System.IO.File.Exists(app)) problems.Add("the PC build is not there: " + app);
        }
    }

    /// <summary>기기 위의 앱(Android, iOS): 앱의 이름과 기기. 기기를 적지 않았으면 연결된 기기 하나를 쓴다.</summary>
    abstract class DevicePlatform : Platform
    {
        /// <summary>앱의 이름을 사람에게 부르는 말: package name, bundle ID.</summary>
        protected abstract string AppName { get; }

        /// <summary>연결된 기기들. 시리얼 자리에 기기의 ID, 쓸 수 있으면 state가 device다(Unity의 설정 화면이 같은 코드로 읽는다).</summary>
        public abstract List<AndroidTools.Device> Devices(Args args);

        protected abstract string OnlyDevice(Args args);
        protected abstract bool Installed(Args args, string device, string package);

        public override void Fill(Args args, ProjectSettings settings)
        {
            // 명령줄에 빌드 파일이나 다른 쪽 기기를 줬으면 이 파일의 기기 값은 쓰지 않는다
            if (args.Given("app") || args.Given("platform") && args.Get("platform", null) != Name) return;
            args.Fallback("platform", Name);
            if (settings.TargetValue("package") is string package) args.Fallback("package", package);
            // 기기를 적지 않았으면 연결된 기기 하나를 쓴다. 기기를 쓰는 명령에서만 찾는다(도구를 부르는 것이 느리다)
            if (settings.TargetValue("device") is string device) args.Fallback("device", device);
            else args.Fallback("device", () => OnlyDevice(args));
        }

        public override void Check(Args args, Action<string> show, List<string> problems)
        {
            show("package");
            string package = args.Get("package", null);
            if (package == null) problems.Add("the app's " + AppName + " is not set (target.package)");
            show("device");
            string device = args.Get("device", null);
            if (device != null && package != null && !Installed(args, device, package)) problems.Add("the app " + package + " is not installed on " + device);
        }
    }

    sealed class AndroidPlatform : DevicePlatform
    {
        public override string Name => "android";
        protected override string AppName => "package name";
        public override List<AndroidTools.Device> Devices(Args args) => AndroidTools.From(args).Devices();
        protected override string OnlyDevice(Args args) => AndroidTools.Only(Devices(args));
        protected override bool Installed(Args args, string device, string package) => AndroidTools.From(args).Installed(device, package);

        public override GameTarget Target(Args args, GameTarget.Launching launch) =>
            new AndroidTarget(AndroidTools.From(args), args.Get("device", null), args.Get("package", null), launch);
    }

    sealed class IosPlatform : DevicePlatform
    {
        public override string Name => "ios";
        protected override string AppName => "bundle ID";

        public override List<AndroidTools.Device> Devices(Args args) =>
            IosTools.From(args).Devices().ConvertAll(d => new AndroidTools.Device { serial = d.udid, state = d.ready ? "device" : d.state, model = d.name });

        protected override string OnlyDevice(Args args) => IosTools.Only(IosTools.From(args).Devices());
        protected override bool Installed(Args args, string device, string package) => IosTools.From(args).Installed(device, package);

        public override GameTarget Target(Args args, GameTarget.Launching launch) =>
            new IosTarget(IosTools.From(args), args.Get("device", null), args.Get("package", null), launch);
    }
}
