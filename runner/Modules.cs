using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace Qaplay.Runner
{
    /// <summary>
    /// 선택 설치 모듈. 러너 옆 modules 폴더의 폴더 하나가 모듈 하나다: modules/xlsx/qaplay.xlsx.dll과 그것이 쓰는 라이브러리들.
    /// 코어(qaplay)는 외부 라이브러리를 쓰지 않는다. 연동(Excel, Google Sheets, Jira, Notion)은 모듈이 공개된 약속(qaplay.contract:
    /// ISheetProvider, IIssueTracker, IModuleCommand, IConnectFlow)을 구현해 더한다. 모듈을 빼면 그 연동만 없어지고 나머지는 그대로 돈다.
    /// 러너와 함께 온 모듈은 modules/bundled.txt에 해시가 있다. 그 밖의 모듈은 "밖에서 온 모듈"로 알린다: 러너의 권한으로 돌아 이 PC의 토큰을 읽을 수 있다.
    /// </summary>
    sealed class Modules
    {
        public sealed class Module
        {
            public string name, folder, file;
            public Assembly assembly;
            /// <summary>읽지 못한 까닭. 읽었으면 null.</summary>
            public string problem;
            /// <summary>러너와 함께 온 모듈인지(bundled.txt에 그 파일의 해시가 있다).</summary>
            public bool bundled;
            /// <summary>그 모듈의 자체 검사(qaplay.NAME.selftest.dll). 자체 검사를 할 때만 읽는다. 없으면 null.</summary>
            public Assembly tests;
        }

        /// <summary>함께 온 모듈들의 해시가 적힌 파일(모듈 폴더 안). 빌드가 적는다.</summary>
        public const string BundledFile = "bundled.txt";
        static readonly Version Contract = typeof(IModuleCommand).Assembly.GetName().Version;

        // 모듈이 쓰는 라이브러리는 그 모듈의 폴더에서 찾는다(모듈마다 따로). 코어, 약속, .NET은 하나만 둔다: 같은 타입이어야 확장 지점이 맞는다
        sealed class ModuleContext : AssemblyLoadContext
        {
            static readonly string Core = typeof(Modules).Assembly.GetName().Name, Shared = typeof(IModuleCommand).Assembly.GetName().Name;
            readonly AssemblyDependencyResolver m_Resolver;

            public ModuleContext(string file) : base(Path.GetFileNameWithoutExtension(file))
            {
                m_Resolver = new AssemblyDependencyResolver(file);
            }

            protected override Assembly Load(AssemblyName name)
            {
                if (name.Name == Core || name.Name == Shared) return null;
                string path = m_Resolver.ResolveAssemblyToPath(name);
                return path == null ? null : LoadFromAssemblyPath(path);
            }

            protected override IntPtr LoadUnmanagedDll(string name)
            {
                string path = m_Resolver.ResolveUnmanagedDllToPath(name);
                return path == null ? IntPtr.Zero : LoadUnmanagedDllFromPath(path);
            }
        }

        readonly List<Module> m_All = new List<Module>();

        /// <summary>모듈을 찾는 폴더. 없을 수도 있다(모듈 없이 코어만).</summary>
        public string Folder { get; }
        public IReadOnlyList<Module> All => m_All;

        public static string DefaultFolder => Path.Combine(AppContext.BaseDirectory, "modules");

        /// <summary>모듈 없이 코어만.</summary>
        public static readonly Modules None = new Modules(null);

        Modules(string folder)
        {
            Folder = folder;
        }

        /// <summary>
        /// 폴더의 모듈들을 읽는다. 읽지 못한 모듈(약속의 버전이 다른 것도)은 까닭(problem)과 함께 남고 나머지는 쓴다.
        /// selfTests면 모듈마다의 자체 검사도 같이 읽는다(qaplay selftest).
        /// </summary>
        public static Modules Load(string folder = null, bool selfTests = false)
        {
            var modules = new Modules(folder ?? DefaultFolder);
            if (!Directory.Exists(modules.Folder)) return modules;
            var bundled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string list = Path.Combine(modules.Folder, BundledFile);
            if (File.Exists(list))
                foreach (string line in File.ReadAllLines(list))
                    if (line.Trim().Length > 0) bundled.Add(line.Trim());
            var folders = new List<string>(Directory.GetDirectories(modules.Folder));
            folders.Sort(StringComparer.Ordinal);
            foreach (string place in folders)
            {
                string name = Path.GetFileName(place);
                var module = new Module { name = name, folder = place, file = Path.Combine(place, "qaplay." + name + ".dll") };
                modules.m_All.Add(module);
                if (!File.Exists(module.file))
                {
                    module.problem = "no " + Path.GetFileName(module.file) + " in " + place;
                    continue;
                }
                module.bundled = bundled.Contains(Hash(module.file) + " " + Path.GetFileName(module.file));
                try
                {
                    var context = new ModuleContext(module.file);
                    module.assembly = context.LoadFromAssemblyPath(module.file);
                    AssemblyName made = Array.Find(module.assembly.GetReferencedAssemblies(), one => one.Name == typeof(IModuleCommand).Assembly.GetName().Name);
                    // 0.x 동안은 약속이 바뀔 수 있다: 앞의 두 자리가 같아야 읽는다
                    if (made != null && (made.Version.Major != Contract.Major || made.Version.Minor != Contract.Minor))
                    {
                        module.problem = "made for the module contract " + made.Version.ToString(2) + ", and this runner has " + Contract.ToString(2) + ": get the module for this runner";
                        module.assembly = null;
                        continue;
                    }
                    string tests = Path.Combine(place, "qaplay." + name + ".selftest.dll");
                    if (selfTests && File.Exists(tests)) module.tests = context.LoadFromAssemblyPath(tests);
                }
                catch (Exception e) when (e is BadImageFormatException || e is FileLoadException || e is IOException)
                {
                    module.problem = "cannot load " + module.file + ": " + e.Message;
                }
            }
            return modules;
        }

        static string Hash(string file)
        {
            using (FileStream stream = File.OpenRead(file))
                return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
        }

        /// <summary>읽은 모듈들의 자체 검사.</summary>
        public List<IModuleSelfTest> SelfTests()
        {
            var made = new List<IModuleSelfTest>();
            foreach (Module module in m_All)
                if (module.tests != null)
                    foreach (Type type in module.tests.GetTypes())
                        if (typeof(IModuleSelfTest).IsAssignableFrom(type) && !type.IsAbstract && !type.IsInterface)
                            made.Add((IModuleSelfTest)Activator.CreateInstance(type));
            return made;
        }

        /// <summary>그 형을 더한 모듈. 코어의 것이면 null.</summary>
        public Module Of(Type type) => m_All.Find(module => module.assembly != null && module.assembly == type.Assembly);

        /// <summary>검사용: 이미 읽은 어셈블리를 모듈 하나로 더한다.</summary>
        internal void Add(string name, Assembly assembly) => m_All.Add(new Module { name = name, folder = "", file = assembly.Location, assembly = assembly });

        /// <summary>
        /// 읽은 모듈들이 구현한 T를 하나씩 만든다(매개변수 없는 생성자). 만들지 못한 모듈은 problem에 까닭이 남고,
        /// 그 모듈은 빼고 돈다: 생성자가 예외를 던진 모듈 하나 때문에 그 종류를 찾는 모든 명령이 실패하지 않게.
        /// </summary>
        public List<T> Create<T>() where T : class
        {
            var made = new List<T>();
            foreach (Module module in m_All)
            {
                if (module.assembly == null) continue;
                Type[] types;
                try
                {
                    types = module.assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException e)
                {
                    // 모듈이 쓰는 라이브러리가 빠졌거나, 다른 버전의 코어에 맞춰 만든 모듈
                    module.problem = "cannot load " + module.file + ": " + (e.LoaderExceptions.Length > 0 ? e.LoaderExceptions[0]?.Message : e.Message);
                    module.assembly = null;
                    continue;
                }
                foreach (Type type in types)
                {
                    if (!typeof(T).IsAssignableFrom(type) || type.IsAbstract || type.IsInterface || type.GetConstructor(Type.EmptyTypes) == null) continue;
                    try
                    {
                        made.Add((T)Activator.CreateInstance(type));
                    }
                    catch (TargetInvocationException e)
                    {
                        module.problem = "cannot start " + type.Name + " of " + module.file + ": " + (e.InnerException ?? e).Message;
                        made.RemoveAll(one => one.GetType().Assembly == module.assembly);
                        module.assembly = null;
                        break;
                    }
                }
            }
            return made;
        }

        /// <summary>qaplay modules: 읽은 모듈과 그 모듈이 더하는 것(시트의 종류, 명령)을 보여 준다. 읽지 못한 모듈이 있으면 종료 코드 1.</summary>
        public static int Command(Args args, Modules modules, SheetProviders sheets)
        {
            var list = new List<object>();
            var types = new List<string>();
            foreach (ISheetProvider provider in sheets.All) types.Add(provider.Type);
            List<ISheetProvider> fromModules = modules.Create<ISheetProvider>();
            List<IModuleCommand> commands = modules.Create<IModuleCommand>();
            List<IIssueTracker> trackers = modules.Create<IIssueTracker>();
            List<IConnectFlow> flows = ConnectCommand.All(modules);
            bool broken = false;
            foreach (Module module in modules.All)
            {
                var provides = new List<string>();
                foreach (ISheetProvider provider in fromModules)
                    if (provider.GetType().Assembly == module.assembly) provides.Add("sheet " + provider.Type);
                foreach (IIssueTracker tracker in trackers)
                    if (tracker.GetType().Assembly == module.assembly) provides.Add("issues " + tracker.Type);
                foreach (IModuleCommand command in commands)
                    if (command.GetType().Assembly == module.assembly) provides.Add("command " + command.Group + " " + command.Name);
                foreach (IConnectFlow flow in flows)
                    if (ConnectCommand.Origin(flow).Assembly == module.assembly) provides.Add("connect " + flow.Type);
                broken |= module.problem != null;
                Console.WriteLine(module.name + ": " + (module.problem ?? string.Join(", ", provides))
                                  + (module.problem == null && !module.bundled ? "  (from outside: it did not come with this runner, and it runs with the runner's rights)" : ""));
                list.Add(new Dictionary<string, object>
                {
                    ["name"] = module.name, ["file"] = module.file, ["provides"] = provides, ["problem"] = module.problem, ["bundled"] = module.bundled,
                });
            }
            Console.WriteLine(modules.All.Count == 0
                ? "no modules in " + modules.Folder + " (the core alone: CSV sheets)"
                : modules.All.Count + " module(s) in " + modules.Folder);
            Console.WriteLine("sheet types: " + string.Join(", ", types));
            List<string> issueTypes = trackers.ConvertAll(tracker => tracker.Type);
            Console.WriteLine("issue trackers: " + (issueTypes.Count == 0 ? "(none: bugs are kept on this PC only)" : string.Join(", ", issueTypes)));
            if (args.Json) JsonOut.Print(new Dictionary<string, object> { ["folder"] = modules.Folder, ["modules"] = list, ["sheets"] = types, ["issues"] = issueTypes, ["connect"] = ConnectCommand.Flows(flows, modules) });
            return broken ? 1 : 0;
        }
    }
}
