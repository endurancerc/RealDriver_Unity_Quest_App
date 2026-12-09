#if UNITY_EDITOR
using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Meta XR SDK ships several .aar plugins that all declare the Android namespace
// "com.oculus.Integration". Gradle 9+ (Unity 6000.3+) rejects duplicate
// namespaces, failing the build at :launcher:processReleaseMainManifest.
// This rewrites each AAR manifest to a unique namespace before every Android
// build, so the fix survives Unity re-extracting Library/PackageCache.
public class FixMetaAarNamespaces : IPreprocessBuildWithReport
{
    const string DuplicatePackage = "package=\"com.oculus.Integration\"";

    public int callbackOrder => -1000;

    public void OnPreprocessBuild(BuildReport report)
    {
        if (report.summary.platform != BuildTarget.Android)
            return;

        string cache = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Library", "PackageCache");
        if (!Directory.Exists(cache))
            return;

        foreach (string aar in Directory.GetFiles(cache, "*.aar", SearchOption.AllDirectories))
        {
            string suffix = SuffixFor(aar);
            if (suffix == null)
                continue;
            try
            {
                Patch(aar, suffix);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"FixMetaAarNamespaces: could not patch {aar}: {e.Message}");
            }
        }
    }

    static string SuffixFor(string path)
    {
        switch (Path.GetFileName(path).ToLowerInvariant())
        {
            case "ovrplugin.aar":
                return path.Replace('\\', '/').Contains("com.unity.xr.oculus") ? "xrovrplugin" : "ovrplugin";
            case "interactionsdk.aar":
                return "interactionsdk";
            case "sdktelemetry.aar":
                return "sdktelemetry";
            default:
                return null;
        }
    }

    // The AAR is fully rebuilt rather than edited in place: the original Meta
    // archives carry zip data-descriptor flags that in-place editors copy stale,
    // yielding entries jetifier/Gradle silently fail to extract.
    static void Patch(string aar, string suffix)
    {
        string manifest;
        using (var zip = ZipFile.OpenRead(aar))
        {
            var entry = zip.GetEntry("AndroidManifest.xml");
            if (entry == null)
                return;
            using (var reader = new StreamReader(entry.Open(), Encoding.UTF8))
                manifest = reader.ReadToEnd();
        }

        if (!manifest.Contains(DuplicatePackage))
            return;

        manifest = manifest.Replace(DuplicatePackage, $"package=\"com.oculus.Integration.{suffix}\"");

        string tmp = aar + ".tmp";
        using (var src = ZipFile.OpenRead(aar))
        using (var dst = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            foreach (var entry in src.Entries)
            {
                bool isDir = entry.FullName.EndsWith("/");
                var newEntry = dst.CreateEntry(entry.FullName,
                    isDir ? System.IO.Compression.CompressionLevel.NoCompression
                          : System.IO.Compression.CompressionLevel.Optimal);
                newEntry.LastWriteTime = entry.LastWriteTime;
                if (isDir)
                    continue;
                using (var output = newEntry.Open())
                {
                    if (entry.FullName == "AndroidManifest.xml")
                    {
                        byte[] bytes = new UTF8Encoding(false).GetBytes(manifest);
                        output.Write(bytes, 0, bytes.Length);
                    }
                    else
                    {
                        using (var input = entry.Open())
                            input.CopyTo(output);
                    }
                }
            }
        }

        File.Delete(aar);
        File.Move(tmp, aar);
        Debug.Log($"FixMetaAarNamespaces: patched {aar} -> com.oculus.Integration.{suffix}");
    }
}
#endif
