using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;

// 샘플 상점의 원본은 Assets/Sample이고, 패키지를 설치한 사람이 가져가는 것은 패키지의 Samples~/Shop에 든 사본이다.
// 샘플을 고치고 사본을 맞추지 않으면 설치한 사람은 옛 샘플을 받는다. 그래서 둘이 같은지 본다(맞추기: python scripts/sync_sample.py)
public class SampleCopyTests
{
    static Dictionary<string, string> Files(string folder)
    {
        var files = new Dictionary<string, string>();
        foreach (string path in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            // 줄바꿈은 받는 PC의 설정에 따라 다를 수 있다. 내용만 견준다
            files[path.Substring(folder.Length + 1).Replace('\\', '/')] = File.ReadAllText(path).Replace("\r\n", "\n");
        return files;
    }

    [Test]
    public void TheSampleInThePackage_IsTheSameAsTheSource()
    {
        string source = Path.Combine(Application.dataPath, "Sample");
        string copy = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Packages", "com.qaplay.core", "Samples~", "Shop"));
        Assert.IsTrue(Directory.Exists(copy), "the package has no sample copy: run python scripts/sync_sample.py");
        Dictionary<string, string> expected = Files(source), actual = Files(copy);
        CollectionAssert.AreEquivalent(expected.Keys, actual.Keys, "the sample copy has other files than the source: run python scripts/sync_sample.py");
        foreach (KeyValuePair<string, string> file in expected)
            Assert.AreEqual(file.Value, actual[file.Key], file.Key + " differs from the source: run python scripts/sync_sample.py");
    }
}
