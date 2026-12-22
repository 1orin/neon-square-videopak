using UnityEngine;
using UnityEditor;
using System.IO;
using System.Text;

// Editor-only: dumps model sizes / materials so the scene builder can be tuned.
public static class CityInspect
{
    [MenuItem("CityPak/Inspect Models")]
    public static void Run()
    {
        var sb = new StringBuilder();
        foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { "Assets/City/Models" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var b = new Bounds(); bool first = true; int tris = 0;
            var mats = new System.Collections.Generic.List<string>();
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                var r = mf.GetComponent<Renderer>();
                if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds);
                tris += mf.sharedMesh.triangles.Length / 3;
                foreach (var m in r.sharedMaterials) { var n = m ? m.name : "null"; if (!mats.Contains(n)) mats.Add(n); }
            }
            sb.AppendLine(string.Format("{0}\tsize={1}\tcenter={2}\ttris={3}\tmats={4}",
                Path.GetFileNameWithoutExtension(path), b.size.ToString("F1"), b.center.ToString("F1"), tris, string.Join(",", mats.ToArray())));
        }
        File.WriteAllText("Logs/city_inspect.txt", sb.ToString());
    }
}
