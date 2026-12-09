#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

// Meta XR SDK v67 rewrites the Android manifest to launch UnityPlayerGameActivity
// on Unity 2023.2+ (OVRManifestPreprocessor), so the GameActivity entry point must
// be enabled or every device build dies at launch with ClassNotFoundException.
// The setting keeps reverting to Activity in this project, so it is corrected on
// every editor load and verified again right before each Android build.
[InitializeOnLoad]
public class ForceGameActivityEntry : IPreprocessBuildWithReport
{
    static ForceGameActivityEntry()
    {
        EditorApplication.delayCall += Apply;
    }

    static void Apply()
    {
        if (PlayerSettings.Android.applicationEntry != AndroidApplicationEntry.GameActivity)
        {
            PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.GameActivity;
            AssetDatabase.SaveAssets();
            UnityEngine.Debug.Log("ForceGameActivityEntry: Application Entry Point was not GameActivity - fixed.");
        }
    }

    public int callbackOrder => -2000;

    public void OnPreprocessBuild(BuildReport report)
    {
        if (report.summary.platform == BuildTarget.Android)
            Apply();
    }
}
#endif
