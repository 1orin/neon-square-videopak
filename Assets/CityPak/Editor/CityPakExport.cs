// CityPak export: CityPak > Build Pak
// Rebuilds the scene, then packages it exactly like videolab's
// Assets > Build Videopaks window (iOS + Android + Mac asset bundles,
// videopak.json, icon.png, zipped to .zpak) into "OPZ City/Builds".
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class CityPakExport
{
    const string PakName = "Neon Square";
    const string Author = "CityPak";
    const string Bundle = "citypak";
    const string OutDir = "Builds";

    [MenuItem("CityPak/Build Pak (zpak)")]
    public static void BuildPak()
    {
        CityPakBuilder.Build();
        SetGraphicsApis();

        string tmp = Path.Combine(FileUtil.GetUniqueTempPathInProject(), Bundle);
        Directory.CreateDirectory(tmp);

        var manifest = new PakManifest(PakName, Author);
        manifest.version = 1;
        manifest.unityVersion = Application.unityVersion;
        File.WriteAllText(Path.Combine(tmp, "videopak.json"), JsonUtility.ToJson(manifest, true));
        RenderIcon(Path.Combine(tmp, "icon.png"));

        var map = new[] { new AssetBundleBuild {
            assetBundleName = Bundle,
            assetNames = AssetDatabase.GetAssetPathsFromAssetBundle(Bundle) } };

        RuntimePlatform[] platforms = { RuntimePlatform.IPhonePlayer, RuntimePlatform.Android, RuntimePlatform.OSXPlayer };
        BuildTarget[] targets = { BuildTarget.iOS, BuildTarget.Android, BuildTarget.StandaloneOSX };
        for (int i = 0; i < targets.Length; i++)
        {
            string dir = Path.Combine(tmp, VideopakManager.GetPlatformString(platforms[i]));
            Directory.CreateDirectory(dir);
            var result = BuildPipeline.BuildAssetBundles(dir, map, BuildAssetBundleOptions.None, targets[i]);
            if (result == null) throw new System.Exception("[CityPak] Asset bundle build failed for " + targets[i]);
            Debug.Log("[CityPak] Built " + targets[i]);
        }

        Directory.CreateDirectory(OutDir);
        string zpak = Path.GetFullPath(Path.Combine(OutDir, Bundle + ".zpak"));
        VideopakManager.CompressPak(tmp, zpak);
        Debug.Log("[CityPak] Pak written: " + zpak + " (" + new FileInfo(zpak).Length / 1024 + " KB)");
    }

    // Graphics APIs per the videolab wiki, plus the newer API on each
    // platform so the shaders are there whichever one the OP-Z app uses.
    static void SetGraphicsApis()
    {
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.iOS, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.iOS, new[] { GraphicsDeviceType.Metal });
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3, GraphicsDeviceType.OpenGLES2 });
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneOSX, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneOSX, new[] { GraphicsDeviceType.OpenGLCore, GraphicsDeviceType.Metal });
        AssetDatabase.SaveAssets();
    }

    // Pak icon: a square shot from the drone camera.
    static void RenderIcon(string path)
    {
        Camera cam = null;
        foreach (var c in Resources.FindObjectsOfTypeAll<Camera>())
            if (c.transform.parent != null && c.transform.parent.name == "Cam3 Drone") cam = c;
        if (cam == null) return;
        var go = cam.transform.parent.gameObject;
        bool was = go.activeSelf;
        go.SetActive(true);
        var rt = new RenderTexture(256, 256, 24);
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(256, 256, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 256, 256), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        cam.targetTexture = null;
        go.SetActive(was);
        File.WriteAllBytes(path, tex.EncodeToPNG());
    }
}
