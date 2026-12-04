using System.IO;
using UnityEditor;
using UnityEditor.PackageManager.UI;

namespace Qaplay.Editor
{
    /// <summary>
    /// 패키지에 든 샘플 상점을 프로젝트로 가져오고 지운다(설정 화면의 시작하기가 쓴다). Package Manager의 Samples에서 하는 것과 같다.
    /// 샘플은 프로젝트에 있는 동안 Play를 누를 때마다 뜨므로, 다 해 본 뒤에 지우기 쉽게 버튼을 둔다.
    /// </summary>
    public static class QaplaySample
    {
        const string Package = "com.qaplay.core";

        static Sample? Find()
        {
            foreach (Sample sample in Sample.FindByPackage(Package, QaplayRunnerInstall.Version)) return sample;
            return null;
        }

        /// <summary>이 패키지가 샘플을 갖고 있는지(패키지를 설치한 프로젝트면 늘 그렇다).</summary>
        public static bool Available => Find() != null;

        /// <summary>가져온 샘플의 폴더(프로젝트 폴더 기준, 예: Assets/Samples/qaplay Core/0.2.0/Sample shop). 가져오지 않았으면 null.</summary>
        public static string Imported
        {
            get
            {
                Sample? sample = Find();
                if (sample == null || !sample.Value.isImported) return null;
                return Relative(sample.Value.importPath);
            }
        }

        /// <summary>샘플을 프로젝트로 가져온다. 가져온 폴더를 돌려준다.</summary>
        public static string Import()
        {
            Sample? sample = Find();
            if (sample == null) return null;
            sample.Value.Import(Sample.ImportOptions.OverridePreviousImports);
            AssetDatabase.Refresh();
            return Relative(sample.Value.importPath);
        }

        /// <summary>가져온 샘플을 지운다. 그 안에서 고친 것도 함께 지워진다.</summary>
        public static void Remove()
        {
            string folder = Imported;
            if (folder != null) AssetDatabase.DeleteAsset(folder);
        }

        static string Relative(string path)
        {
            string project = Directory.GetCurrentDirectory().Replace('\\', '/').TrimEnd('/') + "/";
            path = path.Replace('\\', '/');
            return path.StartsWith(project) ? path.Substring(project.Length) : path;
        }
    }
}
