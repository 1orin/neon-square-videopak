// CityPak scene builder (editor only, never included in the videopak).
// Menu: CityPak > Build Scene     regenerates Assets/CityPak/Scenes/CityPak.unity
//       CityPak > Render Previews renders each camera to Logs/preview_*.png
//
// Everything that runs on the phone is plain videolab content:
// meshes, the CityPak/City shader, Klak Wiring patches and Klak Motion scripts.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using Klak.Wiring;
using Klak.Midi;
using Klak.Motion;

public static class CityPakBuilder
{
    // ---------------------------------------------------------------- config

    const string ModelDir = "Assets/City/Models/";
    const string TexDir = "Assets/City/Textures/";
    const string MatDir = "Assets/CityPak/Materials/";
    const string ScenePath = "Assets/CityPak/Scenes/CityPak.unity";
    const string BundleName = "citypak";

    // Model "front" correction (degrees). The builder assumes each model's
    // front faces local -Z; change this if previews show buildings backwards.
    const float FrontYaw = 0f;

    const float LotPitch = 50f;   // lot + street
    const float LotSize = 38f;    // usable building footprint
    const float Avenue = 12f;     // half width of the two avenues
    const int OuterRings = 8;     // how far the skyline goes

    // Wet-street reflections (mirrored city under a see-through ground).
    // Off: no mirrored copies are built and the ground is drawn solid.
    static readonly bool Reflections = false;

    static readonly Color FogColor = new Color(0.055f, 0.055f, 0.065f, 1f);

    // Light groups = OP-Z tracks (MIDI channel). Small buildings: hats/perc,
    // big buildings: kick/bass, distant skyline: chords, street lamps: lead.
    public enum Group { None, Kick, Snare, Perc, Bass, Lead, Chord }

    static readonly Dictionary<Group, int> GroupChannel = new Dictionary<Group, int> {
        { Group.Kick, 1 }, { Group.Snare, 2 }, { Group.Perc, 3 },
        { Group.Bass, 5 }, { Group.Lead, 6 }, { Group.Chord, 8 },
    };

    // How fast each group's lights fall back after a note (Exponential speed).
    static readonly Dictionary<Group, float> GroupDecay = new Dictionary<Group, float> {
        { Group.Kick, 14 }, { Group.Snare, 18 }, { Group.Perc, 30 },
        { Group.Bass, 10 }, { Group.Lead, 8 }, { Group.Chord, 4 },
    };

    // OP-Z motion track (track 16, MIDI ch 16), following the built-in paks:
    //   black keys = cameras + content toggles, white keys = effects (held).
    // Mapped by exact note number over the two-octave keyboard (F to E).
    // KeyBase = MIDI note of the leftmost white key (F) at the default octave.
    // If the OP-Z's octave is off by one, every key lands one octave wrong:
    // change KeyBase by 12 (or shift the octave on the OP-Z).
    //   black 1 top fisheye, 2 low square, 3 drone, 4 rooftop, 5 street/kaiju,
    //         6 window orbit, 7 kaiju's eye, 8 street cruise, 9 security cam, 10 sky drop
    //   white 1 rainbow, 2 dream, 3 night, 4 VCR, 5 kaleidoscope, 6 trails, 7 split,
    //         8 digital glitch, 9 1-bit dither, 10 hologram, 11 thermal, 12 strobe,
    //         13 kaiju on/off
    const int KeyBase = 53; // F3
    static readonly int[] BlackOffsets = { 1, 3, 5, 8, 10, 13, 15, 17, 20, 22 };
    static readonly int[] WhiteOffsets = { 0, 2, 4, 6, 7, 9, 11, 12, 14, 16, 18, 19, 21, 23 };
    static int Black(int k) { return KeyBase + BlackOffsets[k - 1]; }
    static int White(int k) { return KeyBase + WhiteOffsets[k - 1]; }
    const int CameraChannel = 16;

    // ---------------------------------------------------------------- state

    static System.Random rng;
    static Dictionary<string, Material> mats;
    static Dictionary<Group, List<Material>> groupMats;
    static Transform root;
    static Renderer skyRenderer;
    static GameObject kaijuRoot;
    static Transform kaijuBody;
    // Re-triggerable camera moves: camera index -> (rig, from, to, seconds, easeInOut)
    class CamMove { public int index; public Transform rig; public Vector3 from, to; public float seconds; public bool ease; }
    static List<CamMove> camMoves = new List<CamMove>();
    static int kaijuEyeIndex = -1;

    // ---------------------------------------------------------------- menu

    [MenuItem("CityPak/Build Scene")]
    public static void Build()
    {
        rng = new System.Random(20261221);
        Directory.CreateDirectory(MatDir);
        Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));

        ConfigureTextures();
        CreateMaterials();

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        RenderSettings.skybox = null;
        RenderSettings.fog = false;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = Color.gray;

        root = new GameObject("City").transform;
        BuildGround();
        BuildPlaza();
        BuildLots();
        if (Reflections) BuildReflections();
        BuildSky();
        var monsters = BuildMonsters();
        var cams = BuildCameras();
        BuildLightPatch();
        BuildMonsterPatch(monsters);
        BuildCameraPatch(cams);
        BuildEffectsPatch(cams);

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetImporter.GetAtPath(ScenePath).assetBundleName = BundleName;
        AssetDatabase.SaveAssets();
        Debug.Log("[CityPak] Scene built: " + ScenePath + "  triangles=" + CountTris());
    }

    // ---------------------------------------------------------------- textures / materials

    static void ConfigureTextures()
    {
        foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { TexDir.TrimEnd('/') }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) continue;
            int size = path.Contains("highrise_facades") ? 1024 : 512;
            if (ti.maxTextureSize != size || !ti.mipmapEnabled)
            {
                ti.maxTextureSize = size;
                ti.mipmapEnabled = true;
                ti.SaveAndReimport();
            }
        }
    }

    static Texture2D Tex(string name)
    {
        return AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + name + ".png");
    }

    static Material MakeMat(string name, string tex, float gray = 1f, Vector2? tiling = null)
    {
        var path = MatDir + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        var shader = Shader.Find("CityPak/City");
        if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
        m.shader = shader;
        m.SetTexture("_MainTex", tex != null ? Tex(tex) : null);
        m.SetTextureScale("_MainTex", tiling ?? Vector2.one);
        m.SetFloat("_Gray", gray);
        m.SetColor("_FogColor", FogColor);
        m.SetFloat("_UseGlow", 0); m.DisableKeyword("CITY_GLOW");
        m.SetFloat("_UseCutout", 0); m.DisableKeyword("CITY_CUTOUT");
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material WetMat(string name, string tex, float gray, float texScale)
    {
        var path = MatDir + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        var shader = Shader.Find("CityPak/WetGround");
        if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
        m.shader = shader;
        m.SetTexture("_MainTex", Tex(tex));
        m.SetFloat("_TexScale", texScale);
        m.SetFloat("_Reflect", Reflections ? 0.12f : 0f);  // faint when looking down
        m.SetFloat("_Grazing", Reflections ? 0.35f : 0f);  // stronger at shallow angles, still hazy
        m.SetFloat("_Gray", gray);
        m.SetColor("_FogColor", FogColor);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material MakeGlowMat(string name, string tex, Group g, Texture mask, float cell, float albedoInGlow, float gray)
    {
        var m = MakeMat(name, tex, gray);
        m.SetFloat("_UseGlow", 1); m.EnableKeyword("CITY_GLOW");
        m.SetTexture("_GlowMask", mask);
        m.SetFloat("_CellSize", cell);
        m.SetFloat("_AlbedoInGlow", albedoInGlow);
        m.SetFloat("_Glow", 0);
        m.SetFloat("_Base", g == Group.Chord || g == Group.Lead ? 0.18f : 0.1f);
        m.SetFloat("_Scatter", 1f);
        m.SetFloat("_Glow2", 0f);
        m.SetColor("_GlowColor", new Color(1f, 0.96f, 0.88f));
        if (!groupMats.ContainsKey(g)) groupMats[g] = new List<Material>();
        groupMats[g].Add(m);
        return m;
    }

    static void CreateMaterials()
    {
        mats = new Dictionary<string, Material>();
        groupMats = new Dictionary<Group, List<Material>>();

        mats["building_bases"] = MakeMat("Gray_Bases", "building_bases", 0.8f);
        mats["building_facades"] = MakeMat("Gray_Facades", "building_facades", 0.75f);
        mats["sideway_tile"] = MakeMat("Gray_Sidewalk", "sideway_tile", 0.8f);
        mats["props_main"] = MakeMat("Gray_Props", "props_main");
        mats["highway_wall_txt"] = MakeMat("Gray_Metal", "highway_wall", 0.7f);
        mats["vegetation_main"] = MakeMat("Gray_Foliage", "vegetation_main", 0.6f);
        mats["vegetation_main"].SetFloat("_UseCutout", 1); mats["vegetation_main"].EnableKeyword("CITY_CUTOUT");
        mats["vegetation_non_tp"] = MakeMat("Gray_Trunk", "vegetation_non_tp", 0.6f);
        mats["ground"] = WetMat("Wet_Road", "asphalt_2_tracks", 0.45f, 1f / 20f);
        mats["plaza"] = WetMat("Wet_Plaza", "sideway_tile", 0.5f, 1f / 12f);

        var white = Texture2D.whiteTexture;
        var em = Tex("highrise_facades_em");
        foreach (Group g in Enum.GetValues(typeof(Group)))
        {
            if (g == Group.None) continue;
            string n = g.ToString();
            mats["building_windows|" + n] = MakeGlowMat("Win_Glass_" + n, "building_windows_wet", g, white, 2.5f, 0.2f, 0.5f);
            mats["building_interior|" + n] = MakeGlowMat("Win_Interior_" + n, "building_interior", g, white, 2.5f, 0.7f, 0.6f);
            mats["highrise_facades|" + n] = MakeGlowMat("Win_Highrise_" + n, "highrise_facades", g, em, 2.0f, 0.3f, 0.9f);
        }
        // Lamp heads: the whole lamp lights up, one cell per lamp.
        // Street lamps: kick. All lamps fade together (_Scatter 0).
        mats["lamp"] = MakeGlowMat("Lamp_Kick", null, Group.Kick, white, 6f, 0f, 0.3f);
        mats["lamp"].SetFloat("_Base", 0f);
        mats["lamp"].SetFloat("_Scatter", 0f);
        mats["lamp"].SetFloat("_GlowBoost", 4f);
        mats["lamp"].SetColor("_GlowColor", new Color(1f, 0.98f, 0.95f));
        // Pools of light on the ground under the lamps: kick (visible from above).
        var poolPath = MatDir + "LightPool_Kick.mat";
        var pool = AssetDatabase.LoadAssetAtPath<Material>(poolPath);
        if (pool == null) { pool = new Material(Shader.Find("CityPak/LightPool")); AssetDatabase.CreateAsset(pool, poolPath); }
        pool.shader = Shader.Find("CityPak/LightPool");
        pool.SetFloat("_Glow", 0);
        pool.SetFloat("_Intensity", 0.8f);
        EditorUtility.SetDirty(pool);
        mats["pool"] = pool;
        groupMats[Group.Kick].Add(pool);
        AssetDatabase.SaveAssets();
    }

    static Material MatFor(string original, Group g)
    {
        string key = original.Replace(" (Instance)", "");
        if (key.EndsWith("_light_mat") || key.EndsWith("_light")) return mats["lamp"];
        if (key == "building_windows" || key == "building_interior" || key == "highrise_facades")
        {
            var gg = g == Group.None ? Group.Chord : g;
            return mats[key + "|" + gg];
        }
        Material m;
        return mats.TryGetValue(key, out m) ? m : mats["building_bases"];
    }

    // ---------------------------------------------------------------- placement helpers

    static GameObject Spawn(string model, float yaw, float scale, float heightScale, Group g, Transform parent)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelDir + model + ".fbx");
        if (prefab == null) { Debug.LogError("[CityPak] Missing model " + model); return null; }
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        go.transform.SetParent(parent, false);
        go.transform.localRotation = Quaternion.Euler(0, yaw + FrontYaw, 0);
        go.transform.localScale = new Vector3(scale, scale * heightScale, scale);
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            var src = r.sharedMaterials;
            var dst = new Material[src.Length];
            for (int i = 0; i < src.Length; i++) dst[i] = MatFor(src[i] != null ? src[i].name : "", g);
            r.sharedMaterials = dst;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        }
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
            GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic);
        return go;
    }

    static Bounds WorldBounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        var b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    // Moves go so its footprint centre sits at xz and its base on the ground.
    static Bounds PlaceAt(GameObject go, Vector3 xz)
    {
        var b = WorldBounds(go);
        go.transform.position += new Vector3(xz.x - b.center.x, -b.min.y, xz.z - b.center.z);
        return WorldBounds(go);
    }

    // Spawn, shrink to fit a footprint, place.
    static GameObject Put(string model, Vector3 xz, float yaw, Group g, Transform parent, float maxFoot, float heightScale = 1f)
    {
        var go = Spawn(model, yaw, 1f, heightScale, g, parent);
        if (go == null) return null;
        var b = WorldBounds(go);
        float foot = Mathf.Max(b.size.x, b.size.z);
        if (foot > maxFoot)
        {
            float s = maxFoot / foot;
            go.transform.localScale = new Vector3(s, s * heightScale, s);
        }
        PlaceAt(go, xz);
        return go;
    }

    static float YawFacing(Vector3 dir)
    {
        // Front is local -Z, so local +Z must point away from dir.
        return Mathf.Atan2(-dir.x, -dir.z) * Mathf.Rad2Deg;
    }

    static float Rand(float a, float b) { return a + (float)rng.NextDouble() * (b - a); }
    static T Pick<T>(T[] arr) { return arr[rng.Next(arr.Length)]; }

    // ---------------------------------------------------------------- city

    // Sky dome that flashes with kick (subtle) and snare (stronger).
    static void BuildSky()
    {
        var path = MatDir + "Sky.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        var shader = Shader.Find("CityPak/Sky");
        if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
        m.shader = shader;
        m.SetColor("_BaseColor", FogColor);
        m.SetFloat("_KickAmount", 0.12f);
        m.SetFloat("_SnareAmount", 0.4f);
        m.SetFloat("_Kick", 0); m.SetFloat("_Snare", 0);
        EditorUtility.SetDirty(m);

        var sky = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sky.name = "Sky Dome";
        UnityEngine.Object.DestroyImmediate(sky.GetComponent<Collider>());
        sky.transform.SetParent(root, false);
        sky.transform.localScale = Vector3.one * 1400f; // radius 700, inside the cameras' far clip
        skyRenderer = sky.GetComponent<Renderer>();
        skyRenderer.sharedMaterial = m;
        skyRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        skyRenderer.receiveShadows = false;
    }

    static void BuildGround()
    {
        // Four strips around the square (the plaza has its own floor), so the
        // two semi-transparent wet surfaces never overlap.
        float half = LotCoord(0) + LotSize * 0.5f, far = 600f;
        var strips = new[] {
            new Rect(-far, half, far * 2, far - half),      // north
            new Rect(-far, -far, far * 2, far - half),      // south
            new Rect(half, -half, far - half, half * 2),    // east
            new Rect(-far, -half, far - half, half * 2),    // west
        };
        foreach (var r in strips)
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Quad);
            ground.name = "Ground";
            UnityEngine.Object.DestroyImmediate(ground.GetComponent<Collider>());
            ground.transform.SetParent(root, false);
            ground.transform.position = new Vector3(r.center.x, 0, r.center.y);
            ground.transform.rotation = Quaternion.Euler(90, 0, 0);
            ground.transform.localScale = new Vector3(r.width, r.height, 1);
            var gr = ground.GetComponent<Renderer>();
            gr.sharedMaterial = mats["ground"];
            gr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            GameObjectUtility.SetStaticEditorFlags(ground, StaticEditorFlags.BatchingStatic);
        }
    }

    static float LotCoord(int i) { return Avenue + LotPitch * 0.5f + LotPitch * i; }

    static void BuildPlaza()
    {
        var plazaRoot = new GameObject("Plaza").transform;
        plazaRoot.SetParent(root, false);

        float half = LotCoord(0) + LotSize * 0.5f; // the four (0,0) lots + avenues
        var plaza = GameObject.CreatePrimitive(PrimitiveType.Quad);
        plaza.name = "Plaza Floor";
        UnityEngine.Object.DestroyImmediate(plaza.GetComponent<Collider>());
        plaza.transform.SetParent(plazaRoot, false);
        plaza.transform.position = new Vector3(0, 0, 0);
        plaza.transform.rotation = Quaternion.Euler(90, 0, 0);
        plaza.transform.localScale = new Vector3(half * 2, half * 2, 1);
        plaza.GetComponent<Renderer>().sharedMaterial = mats["plaza"];
        GameObjectUtility.SetStaticEditorFlags(plaza, StaticEditorFlags.BatchingStatic);

        // Lamps around the edge of the square (kick), each with a pool of light.
        for (int side = 0; side < 4; side++)
        {
            var dir = Quaternion.Euler(0, side * 90, 0) * Vector3.forward;
            var tan = Vector3.Cross(Vector3.up, dir);
            foreach (float t in new[] { -40f, -20f, 20f, 40f })
            {
                var pos = dir * (half - 3f) + tan * t;
                Put("lamp_pole_single", pos, YawFacing(-dir), Group.Kick, plazaRoot, 99f);
                var p = GameObject.CreatePrimitive(PrimitiveType.Quad);
                p.name = "Light Pool";
                UnityEngine.Object.DestroyImmediate(p.GetComponent<Collider>());
                p.transform.SetParent(plazaRoot, false);
                p.transform.position = pos - dir * 2.5f + Vector3.up * 0.06f;
                p.transform.rotation = Quaternion.Euler(90, 0, 0);
                p.transform.localScale = new Vector3(18f, 18f, 1f);
                var pr = p.GetComponent<Renderer>();
                pr.sharedMaterial = mats["pool"];
                pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                pr.receiveShadows = false;
            }
        }

        // A few trees, hedges and benches in the corners of the square.
        foreach (var c in new[] { new Vector3(1, 0, 1), new Vector3(-1, 0, 1), new Vector3(1, 0, -1), new Vector3(-1, 0, -1) })
        {
            var p = c * (half - 18f);
            Put(Pick(new[] { "tree_1", "tree_2", "tree_3" }), p, Rand(0, 360), Group.None, plazaRoot, 99f);
            Put("hedge_with_base", p + new Vector3(-c.x * 6f, 0, 0), 90, Group.None, plazaRoot, 99f);
            Put("bench", p + new Vector3(0, 0, -c.z * 6f), YawFacing(-c), Group.None, plazaRoot, 99f);
        }
    }

    static readonly string[] Houses = { "mid_house_1", "mid_house_2", "mid_house_3", "mid_house_4", "mid_house_5", "mid_house_4_2", "small_house_1", "small_house_2", "small_house_3" };
    static readonly string[] Mids = { "office_building_2", "office_building_3", "factory_building_small", "office_building_1" };
    static readonly string[] Skyline = { "office_building_1_bgr", "office_building_2_bgr", "office_building_3_bgr", "office_building_4_bgr", "office_building_4_bgr", "factory_building_small_bgr", "factory_building_big_bgr" };

    static void BuildLots()
    {
        var inner = new GameObject("Inner Ring").transform; inner.SetParent(root, false);
        var mid = new GameObject("Middle Ring").transform; mid.SetParent(root, false);
        var sky = new GameObject("Skyline").transform; sky.SetParent(root, false);

        string[] heroes = { "office_building_4", "office_building_1", "office_building_2", "office_building_3" };
        int q = 0;
        foreach (var s in new[] { new Vector2(1, 1), new Vector2(-1, 1), new Vector2(1, -1), new Vector2(-1, -1) })
        {
            for (int i = 0; i <= OuterRings; i++)
            for (int j = 0; j <= OuterRings; j++)
            {
                int ring = Mathf.Max(i, j);
                if (ring == 0) continue; // the square
                var c = new Vector3(s.x * LotCoord(i), 0, s.y * LotCoord(j));

                // Which way the lot faces: towards the square / the nearer avenue.
                Vector3 dir;
                if (i < j) dir = new Vector3(0, 0, -s.y);
                else if (i > j) dir = new Vector3(-s.x, 0, 0);
                else dir = new Vector3(-s.x, 0, -s.y).normalized;

                if (ring == 1)
                {
                    if (i == j) // hero building on the corner of the square
                    {
                        // All four corner towers: kick windows, plus a separate
                        // scatter of snare windows (wired to _Glow2), so every
                        // view always has kick and snare buildings in frame.
                        Put(heroes[q], c, YawFacing(dir), Group.Kick, inner, 44f);
                    }
                    else HouseRow(c, dir, inner);
                }
                else if (ring == 2)
                {
                    var model = Pick(Mids);
                    var g = model.StartsWith("factory") ? Group.Snare : Group.Bass;
                    Put(model, c, YawFacing(dir), g, mid, LotSize);
                }
                else
                {
                    if (rng.NextDouble() < 0.15) continue; // empty lot / park
                    bool onAvenue = i == 0 || j == 0;
                    float h = onAvenue ? Rand(1.2f, 2.6f) : Rand(0.6f, 1.8f);
                    if (ring >= 6) h *= 1.3f; // taller far skyline reads better in fog
                    // Skyline split between chord and lead.
                    var sg = rng.NextDouble() < 0.5 ? Group.Lead : Group.Chord;
                    Put(Pick(Skyline), c, 90 * rng.Next(4), sg, sky, LotSize, h);
                }
            }
            q++;
        }
    }

    // Upside-down copy of the nearby city under the wet ground.
    // Square, lamps and corner towers: full models. Second ring: the asset's
    // simplified "_bgr" stand-ins, stretched to the same size.
    static void BuildReflections()
    {
        var refl = new GameObject("Reflections").transform;
        refl.SetParent(root, false);
        refl.localScale = new Vector3(1, -1, 1);

        var sources = new List<Transform>();
        foreach (Transform t in root.Find("Inner Ring")) sources.Add(t);
        foreach (Transform t in root.Find("Plaza"))
            if (t.name.StartsWith("lamp") || t.name.StartsWith("tree")) sources.Add(t);
        foreach (var t in sources)
        {
            var copy = UnityEngine.Object.Instantiate(t.gameObject, refl, false);
            copy.name = t.name + " (reflection)";
            copy.transform.localPosition = t.position;
            copy.transform.localRotation = t.rotation;
            copy.transform.localScale = t.lossyScale;
        }

        foreach (Transform t in root.Find("Middle Ring"))
        {
            var model = t.name.Replace("(Clone)", "").Trim();
            var bgr = model + "_bgr";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(ModelDir + bgr + ".fbx") == null) bgr = model;
            var target = WorldBounds(t.gameObject);
            var g = model.StartsWith("factory") ? Group.Snare : Group.Bass;
            var copy = Spawn(bgr, t.eulerAngles.y - FrontYaw, 1f, 1f, g, refl);
            copy.name = bgr + " (reflection)";
            // Work in the unmirrored frame, then fit size and position.
            var b = WorldBounds(copy);
            var sc = copy.transform.localScale;
            float rx = target.size.x / Mathf.Max(b.size.x, 0.01f);
            float rz = target.size.z / Mathf.Max(b.size.z, 0.01f);
            // Bounds are world-aligned; map them back onto the model's own axes.
            float sn = Mathf.Abs(Mathf.Sin(copy.transform.eulerAngles.y * Mathf.Deg2Rad));
            if (sn > 0.9f) { var tmp = rx; rx = rz; rz = tmp; }
            else if (sn > 0.3f) rx = rz = (rx + rz) * 0.5f;
            copy.transform.localScale = new Vector3(
                sc.x * rx, sc.y * target.size.y / Mathf.Max(b.size.y, 0.01f), sc.z * rz);
            b = WorldBounds(copy);
            // In mirrored space: world y = -local y, so base at 0 and growing down.
            copy.transform.position += new Vector3(target.center.x - b.center.x, -b.max.y, target.center.z - b.center.z);
        }
        foreach (var t in refl.GetComponentsInChildren<Transform>(true))
            GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic);
    }

    // Small houses fronting the square (perc / hats), with a block behind them.
    static void HouseRow(Vector3 c, Vector3 dir, Transform parent)
    {
        var tan = Vector3.Cross(Vector3.up, dir);
        float cursor = -LotSize * 0.5f;
        int guard = 0;
        while (guard++ < 10)
        {
            var model = Pick(Houses);
            var go = Spawn(model, YawFacing(dir), 1f, 1f, Group.Perc, parent);
            var b = WorldBounds(go);
            float w = Mathf.Abs(tan.x) * b.size.x + Mathf.Abs(tan.z) * b.size.z;
            float d = Mathf.Abs(dir.x) * b.size.x + Mathf.Abs(dir.z) * b.size.z;
            if (cursor + w > LotSize * 0.5f) { UnityEngine.Object.DestroyImmediate(go); break; }
            var pos = c + dir * (LotSize * 0.5f - d * 0.5f) + tan * (cursor + w * 0.5f);
            PlaceAt(go, pos);
            cursor += w + 0.5f;
        }
        // Back block: a plain mid-rise wall so the row has depth (snare).
        Put("factory_building_small_bgr", c - dir * (LotSize * 0.5f - 11.5f), YawFacing(dir), Group.Snare, parent, LotSize, 1.1f);
    }

    // ---------------------------------------------------------------- cameras

    static Camera MakeCamera(string name, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var cam = go.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = FogColor;
        cam.nearClipPlane = 0.3f;
        cam.farClipPlane = 900f;
        cam.allowHDR = false;
        cam.allowMSAA = false;
        cam.useOcclusionCulling = false;
        return cam;
    }

    static GameObject[] BuildCameras()
    {
        var rig = new GameObject("Cameras").transform;

        // 1. Top-down fisheye, slowly turning: a wide perspective camera close
        //    to the roofs, so the towers lean outwards, plus barrel distortion.
        var topPivot = new GameObject("Cam1 Top Fisheye").transform; topPivot.SetParent(rig, false);
        var top = MakeCamera("Camera", topPivot);
        top.orthographic = false;
        top.fieldOfView = 100f;
        top.transform.localPosition = new Vector3(0, 115, 0);
        top.transform.localRotation = Quaternion.Euler(90, 0, 0);
        top.farClipPlane = 800f;
        var fishPath = MatDir + "Fisheye.mat";
        var fish = AssetDatabase.LoadAssetAtPath<Material>(fishPath);
        if (fish == null) { fish = new Material(Shader.Find("CityPak/Fisheye")); AssetDatabase.CreateAsset(fish, fishPath); }
        fish.shader = Shader.Find("CityPak/Fisheye");
        fish.SetFloat("_Strength", 1.2f);
        fish.SetFloat("_Vignette", 0.35f);
        EditorUtility.SetDirty(fish);
        top.gameObject.AddComponent<Videolab.ImageEffect>().material = fish;
        Spin(topPivot.gameObject, 2f);

        // 2. Low in the middle of the square, looking up at the towers.
        var low = MakeCamera("Cam2 Low Square", rig);
        low.fieldOfView = 70f;
        low.transform.position = new Vector3(-8, 1.2f, -10);
        low.transform.LookAt(new Vector3(70, 70, 70));
        Drift(low.gameObject, 0.6f, 6f);

        // 3. Drone circling the square.
        var dronePivot = new GameObject("Cam3 Drone").transform; dronePivot.SetParent(rig, false);
        var drone = MakeCamera("Camera", dronePivot);
        drone.fieldOfView = 55f;
        drone.transform.localPosition = new Vector3(0, 32, -95);
        drone.transform.LookAt(new Vector3(0, 8, 0));
        Spin(dronePivot.gameObject, 7f);
        Drift(drone.gameObject, 1.5f, 3f);

        // 4. On top of the kick tower, looking down into the square.
        var roof = MakeCamera("Cam4 Rooftop", rig);
        roof.fieldOfView = 60f;
        float towerTop = 62f;
        var corner = new Vector3(LotCoord(1) - 14f, towerTop + 2.5f, LotCoord(1) - 14f);
        roof.transform.position = corner;
        roof.transform.LookAt(new Vector3(-15, 0, -15));
        Drift(roof.gameObject, 0.3f, 2f);

        // 5. Eye height in the north avenue, looking up the street, with the
        //    kaiju (when on) off to the right side of the frame.
        var street = MakeCamera("Cam5 Street Kaiju", rig);
        street.fieldOfView = 55f;
        street.transform.position = new Vector3(-8f, 1.7f, 55f);
        street.transform.rotation = Quaternion.Euler(-21f, -19f, 0f);
        Drift(street.gameObject, 0.15f, 1.5f); // hand-held feel

        camMoves.Clear();

        // 6. Window orbit: tight and fast around the kick tower.
        var orbitPivot = new GameObject("Cam6 Window Orbit").transform; orbitPivot.SetParent(rig, false);
        orbitPivot.position = new Vector3(LotCoord(1), 32f, LotCoord(1));
        var orbit = MakeCamera("Camera", orbitPivot);
        orbit.fieldOfView = 65f;
        orbit.transform.localPosition = new Vector3(0, 4f, -42f);
        orbit.transform.LookAt(orbitPivot.position + Vector3.up * 2f);
        Spin(orbitPivot.gameObject, 22f);

        // 7. Kaiju's eye: rides on the kaiju's head looking down the avenue
        //    to the square. Choosing it also switches the kaiju on.
        var eye = MakeCamera("Cam7 Kaiju Eye", kaijuBody);
        eye.fieldOfView = 60f;
        eye.nearClipPlane = 1f;
        eye.transform.localPosition = new Vector3(0, 119f, 33f); // just in front of the eyes
        eye.transform.localRotation = Quaternion.Euler(24f, 0, 0);
        kaijuEyeIndex = 6;

        // 8. Street cruise: low along the east avenue towards the square,
        //    restarting from the far end every time the key is hit.
        var cruise = MakeCamera("Cam8 Street Cruise", rig);
        cruise.fieldOfView = 70f;
        var cruiseFrom = new Vector3(360f, 3f, -4f);
        cruise.transform.position = cruiseFrom;
        cruise.transform.rotation = Quaternion.Euler(-4f, -90f, 0);
        camMoves.Add(new CamMove { index = 7, rig = cruise.transform, from = cruiseFrom, to = new Vector3(70f, 3f, -4f), seconds = 22f, ease = false });

        // 9. Security cam: high on the corner of the square, slow pan, mild fisheye.
        var sec = MakeCamera("Cam9 Security", rig);
        sec.fieldOfView = 78f;
        sec.transform.position = new Vector3(52f, 15f, -26f);
        sec.transform.LookAt(new Vector3(-12f, 0, 12f));
        var secPan = sec.gameObject.AddComponent<BrownianMotion>();
        var pso = new SerializedObject(secPan);
        pso.FindProperty("_enablePositionNoise").boolValue = false;
        pso.FindProperty("_rotationAmplitude").floatValue = 30f;
        pso.FindProperty("_rotationScale").vector3Value = new Vector3(0, 1, 0);
        pso.FindProperty("_rotationFrequency").floatValue = 0.05f;
        pso.FindProperty("_rotationFractalLevel").intValue = 1;
        pso.ApplyModifiedPropertiesWithoutUndo();
        var secFishPath = MatDir + "Fisheye_Security.mat";
        var secFish = AssetDatabase.LoadAssetAtPath<Material>(secFishPath);
        if (secFish == null) { secFish = new Material(Shader.Find("CityPak/Fisheye")); AssetDatabase.CreateAsset(secFish, secFishPath); }
        secFish.shader = Shader.Find("CityPak/Fisheye");
        secFish.SetFloat("_Strength", 0.6f);
        secFish.SetFloat("_Vignette", 0.55f);
        EditorUtility.SetDirty(secFish);
        sec.gameObject.AddComponent<Videolab.ImageEffect>().material = secFish;

        // 10. Sky drop: falls from high above the square, re-triggered by the key.
        var drop = MakeCamera("Cam10 Sky Drop", rig);
        drop.fieldOfView = 70f;
        var dropFrom = new Vector3(0, 320f, -40f);
        drop.transform.position = dropFrom;
        drop.transform.rotation = Quaternion.Euler(72f, 0, 0);
        camMoves.Add(new CamMove { index = 9, rig = drop.transform, from = dropFrom, to = new Vector3(0, 24f, -40f), seconds = 7f, ease = true });

        var all = new[] { topPivot.gameObject, low.gameObject, dronePivot.gameObject, roof.gameObject, street.gameObject,
            orbitPivot.gameObject, eye.gameObject, cruise.gameObject, sec.gameObject, drop.gameObject };
        for (int i = 1; i < all.Length; i++) all[i].SetActive(false);
        return all;
    }

    static void Spin(GameObject go, float degPerSec)
    {
        var m = go.AddComponent<ConstantMotion>();
        var so = new SerializedObject(m);
        so.FindProperty("_rotationMode").enumValueIndex = 2; // YAxis
        so.FindProperty("_rotationSpeed").floatValue = degPerSec;
        so.FindProperty("_useLocalCoordinate").boolValue = false;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static void Drift(GameObject go, float posAmp, float rotAmp)
    {
        var m = go.AddComponent<BrownianMotion>();
        var so = new SerializedObject(m);
        so.FindProperty("_positionAmplitude").floatValue = posAmp;
        so.FindProperty("_rotationAmplitude").floatValue = rotAmp;
        so.FindProperty("_positionFrequency").floatValue = 0.15f;
        so.FindProperty("_rotationFrequency").floatValue = 0.15f;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    // ---------------------------------------------------------------- patches

    static T Node<T>(Transform patch, string name, Vector2 graphPos) where T : NodeBase
    {
        var go = new GameObject(name);
        go.transform.SetParent(patch, false);
        var n = go.AddComponent<T>();
        var so = new SerializedObject(n);
        so.FindProperty("_wiringNodePosition").vector2Value = graphPos;
        so.ApplyModifiedPropertiesWithoutUndo();
        return n;
    }

    // note < 0: any note; 0-11: note name (C..B, any octave); 12+: exact MIDI note number.
    static NoteInput NoteNode(Transform patch, string name, Vector2 pos, int channel, int note, float decay)
    {
        var n = Node<NoteInput>(patch, name, pos);
        var so = new SerializedObject(n);
        so.FindProperty("_channel").enumValueIndex = channel - 1;
        if (note >= 0 && note < 12)
        {
            so.FindProperty("_noteFilter").enumValueIndex = 1; // NoteName
            so.FindProperty("_noteName").enumValueIndex = note;
        }
        else if (note >= 12)
        {
            so.FindProperty("_noteFilter").enumValueIndex = 2; // NoteNumber
            so.FindProperty("_lowestNote").intValue = note;
            so.FindProperty("_highestNote").intValue = note;
        }
        so.FindProperty("_interpolator._interpolationType").enumValueIndex = 1; // Exponential
        so.FindProperty("_interpolator._interpolationSpeed").floatValue = decay;
        so.ApplyModifiedPropertiesWithoutUndo();
        return n;
    }

    static object EventField(Component src, string field)
    {
        var f = src.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance);
        return f.GetValue(src);
    }

    static void WireFloat(Component src, string outlet, Component dst, string inletProperty)
    {
        var ev = (UnityEvent<float>)EventField(src, outlet);
        var setter = dst.GetType().GetProperty(inletProperty).GetSetMethod();
        var call = (UnityAction<float>)Delegate.CreateDelegate(typeof(UnityAction<float>), dst, setter);
        UnityEventTools.AddPersistentListener(ev, call);
        EditorUtility.SetDirty(src);
    }

    static void WireVoid(Component src, string outlet, Component dst, string inletMethod)
    {
        var ev = (UnityEvent)EventField(src, outlet);
        var call = (UnityAction)Delegate.CreateDelegate(typeof(UnityAction), dst, inletMethod);
        UnityEventTools.AddPersistentListener(ev, call);
        EditorUtility.SetDirty(src);
    }

    static void BuildLightPatch()
    {
        var patch = new GameObject("Lights Patch");
        patch.AddComponent<Patch>();
        var holders = new GameObject("Material Holders").transform;
        holders.SetParent(patch.transform, false);

        float y = 0;
        var notes = new Dictionary<Group, NoteInput>();
        foreach (var kv in groupMats)
        {
            var g = kv.Key;
            var note = notes[g] = NoteNode(patch.transform, g + " (ch" + GroupChannel[g] + ")", new Vector2(0, y),
                GroupChannel[g], -1, GroupDecay[g]);
            float x = 260;
            foreach (var m in kv.Value)
            {
                // A disabled renderer just to give MaterialFloatOut a handle on
                // the shared material all buildings of this group use.
                var h = new GameObject(m.name);
                h.transform.SetParent(holders, false);
                var r = h.AddComponent<MeshRenderer>();
                r.sharedMaterial = m;
                r.enabled = false;

                var outNode = Node<MaterialFloatOut>(patch.transform, m.name + " _Glow", new Vector2(x, y));
                var so = new SerializedObject(outNode);
                so.FindProperty("_target").objectReferenceValue = r;
                so.FindProperty("_propertyName").stringValue = "_Glow";
                so.FindProperty("_useSharedMaterial").boolValue = true;
                so.ApplyModifiedPropertiesWithoutUndo();
                WireFloat(note, "_valueEvent", outNode, "floatInput");
                x += 220;
            }
            y += 120;
        }

        // Second-track wiring (_Glow2): snare also lights the corner towers,
        // kick also lights the street lamps around the square.
        var extra = new List<KeyValuePair<Group, Material>>();
        foreach (var m in groupMats[Group.Kick])
            if (m.name.StartsWith("Win_")) extra.Add(new KeyValuePair<Group, Material>(Group.Snare, m));
        foreach (var pair in extra)
        {
            var h = holders.Find(pair.Value.name).GetComponent<Renderer>();
            var outNode = Node<MaterialFloatOut>(patch.transform, pair.Value.name + " _Glow2 (" + pair.Key + ")", new Vector2(960, y));
            var so = new SerializedObject(outNode);
            so.FindProperty("_target").objectReferenceValue = h;
            so.FindProperty("_propertyName").stringValue = "_Glow2";
            so.FindProperty("_useSharedMaterial").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
            WireFloat(notes[pair.Key], "_valueEvent", outNode, "floatInput");
            y += 120;
        }

        // Sky flashes: kick subtle, snare stronger (strengths live on Sky.mat).
        foreach (var pair in new[] { new KeyValuePair<Group, string>(Group.Kick, "_Kick"), new KeyValuePair<Group, string>(Group.Snare, "_Snare") })
        {
            var outNode = Node<MaterialFloatOut>(patch.transform, "Sky " + pair.Value, new Vector2(960, y));
            var so = new SerializedObject(outNode);
            so.FindProperty("_target").objectReferenceValue = skyRenderer;
            so.FindProperty("_propertyName").stringValue = pair.Value;
            so.FindProperty("_useSharedMaterial").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
            WireFloat(notes[pair.Key], "_valueEvent", outNode, "floatInput");
            y += 120;
        }
    }

    static void BuildCameraPatch(GameObject[] cams)
    {
        var patch = new GameObject("Camera Patch");
        patch.AddComponent<Patch>();
        var outs = new ActiveStatusOut[cams.Length];
        for (int i = 0; i < cams.Length; i++)
        {
            outs[i] = Node<ActiveStatusOut>(patch.transform, cams[i].name + " Active", new Vector2(320, i * 100));
            var so = new SerializedObject(outs[i]);
            so.FindProperty("_targetGameObject").objectReferenceValue = cams[i];
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        var notes = new int[cams.Length];
        for (int i = 0; i < cams.Length; i++) notes[i] = Black(i + 1); // black keys 1..N
        for (int i = 0; i < cams.Length; i++)
        {
            var note = NoteNode(patch.transform, "Cam " + (i + 1) + " (black " + (i + 1) + ")", new Vector2(0, i * 100), CameraChannel, notes[i], 10);
            for (int k = 0; k < cams.Length; k++)
                WireVoid(note, "_noteOnEvent", outs[k], k == i ? "Enable" : "Disable");

            // Kaiju's eye: also bring the kaiju in.
            if (i == kaijuEyeIndex && kaijuRoot != null)
            {
                var kOut = Node<ActiveStatusOut>(patch.transform, "Kaiju on (for eye cam)", new Vector2(320, i * 100 + 40));
                var kso = new SerializedObject(kOut);
                kso.FindProperty("_targetGameObject").objectReferenceValue = kaijuRoot;
                kso.ApplyModifiedPropertiesWithoutUndo();
                WireVoid(note, "_noteOnEvent", kOut, "Enable");
            }

            // Moving cameras: the key restarts the move from the beginning.
            foreach (var mv in camMoves)
            {
                if (mv.index != i) continue;
                var anim = Node<FloatAnimation>(patch.transform, cams[i].name + " move", new Vector2(560, i * 100));
                var aso = new SerializedObject(anim);
                aso.FindProperty("_curve").animationCurveValue = mv.ease
                    ? AnimationCurve.EaseInOut(0, 0, mv.seconds, 1)
                    : AnimationCurve.Linear(0, 0, mv.seconds, 1);
                aso.FindProperty("_speed").floatValue = 1f;
                aso.FindProperty("_playOnStart").boolValue = false;
                aso.ApplyModifiedPropertiesWithoutUndo();
                var path = Node<FromToVector>(patch.transform, cams[i].name + " path", new Vector2(800, i * 100));
                var pso = new SerializedObject(path);
                pso.FindProperty("_fromVector").vector3Value = mv.from;
                pso.FindProperty("_toVector").vector3Value = mv.to;
                pso.ApplyModifiedPropertiesWithoutUndo();
                var tOut = Node<TransformOut>(patch.transform, cams[i].name + " position", new Vector2(1040, i * 100));
                var tso = new SerializedObject(tOut);
                tso.FindProperty("_targetTransform").objectReferenceValue = mv.rig;
                tso.FindProperty("_addToOriginal").boolValue = false;
                tso.ApplyModifiedPropertiesWithoutUndo();
                WireVoid(note, "_noteOnEvent", anim, "Play");
                WireFloat(anim, "_floatEvent", path, "parameter");
                var ev = (UnityEvent<Vector3>)EventField(path, "_vectorEvent");
                var setter = typeof(TransformOut).GetProperty("position").GetSetMethod();
                UnityEventTools.AddPersistentListener(ev, (UnityAction<Vector3>)Delegate.CreateDelegate(typeof(UnityAction<Vector3>), tOut, setter));
                EditorUtility.SetDirty(path);
            }
        }
    }

    // ---------------------------------------------------------------- monsters

    // (MeshB: flat-shaded mesh helper, kept for future procedural props.)
    class MeshB
    {
        public List<Vector3> v = new List<Vector3>();
        public List<int>[] sub = { new List<int>(), new List<int>() };
        public void Tri(int s, Vector3 a, Vector3 b, Vector3 c)
        {
            int i = v.Count; v.Add(a); v.Add(b); v.Add(c);
            sub[s].Add(i); sub[s].Add(i + 1); sub[s].Add(i + 2);
            i = v.Count; v.Add(a); v.Add(c); v.Add(b);
            sub[s].Add(i); sub[s].Add(i + 1); sub[s].Add(i + 2);
        }
        public void Quad(int s, Vector3 a, Vector3 b, Vector3 c, Vector3 d) { Tri(s, a, b, c); Tri(s, a, c, d); }
        public Mesh Save(string name)
        {
            var m = new Mesh { name = name };
            m.SetVertices(v);
            m.subMeshCount = 2;
            m.SetTriangles(sub[0], 0);
            m.SetTriangles(sub[1], 1);
            m.RecalculateNormals();
            m.RecalculateBounds();
            var dir = "Assets/CityPak/Meshes/";
            Directory.CreateDirectory(dir);
            AssetDatabase.DeleteAsset(dir + name + ".asset");
            AssetDatabase.CreateAsset(m, dir + name + ".asset");
            return m;
        }
    }

    static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 size, Vector3 euler, Material m)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = size;
        go.transform.localEulerAngles = euler;
        var r = go.GetComponent<Renderer>();
        r.sharedMaterial = m;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go;
    }

    static GameObject[] BuildMonsters()
    {
        var body = MakeMat("Monster_Body", null, 0.3f);
        body.SetFloat("_Ambient", 0.3f);
        // Neon red glow: eyes and spines, pulsing with the bass, never fully off.
        var glow = MakeGlowMat("Monster_Glow", null, Group.Bass, Texture2D.whiteTexture, 50f, 0f, 1f);
        glow.SetFloat("_Scatter", 0f);
        glow.SetFloat("_Base", 1f);
        glow.SetFloat("_GlowBoost", 2.2f);
        glow.SetFloat("_Gray", 0.05f); // dark base so the glow stays pure red, not pink
        glow.SetColor("_GlowColor", new Color(1f, 0.03f, 0.01f));
        // _Base 1 keeps every cell in the always-on set: a dim constant glow.

        // ---- Kaiju: a giant among the far buildings, slowly walking in.
        var kaiju = new GameObject("Kaiju").transform;
        var start = new Vector3(0f, 0, 230f); // up the north avenue, clear of the haze
        kaiju.position = start;
        kaiju.rotation = Quaternion.LookRotation(-start.normalized);
        var walk = kaiju.gameObject.AddComponent<ConstantMotion>();
        var wso = new SerializedObject(walk);
        wso.FindProperty("_translationMode").enumValueIndex = 3; // ZAxis (forward)
        wso.FindProperty("_translationSpeed").floatValue = 0.3f;
        wso.FindProperty("_useLocalCoordinate").boolValue = true;
        wso.ApplyModifiedPropertiesWithoutUndo();
        var kb = new GameObject("Body").transform; kb.SetParent(kaiju, false);
        var sway = kb.gameObject.AddComponent<BrownianMotion>();
        var swo = new SerializedObject(sway);
        swo.FindProperty("_positionAmplitude").floatValue = 0.8f;
        swo.FindProperty("_rotationAmplitude").floatValue = 3f;
        swo.FindProperty("_positionFrequency").floatValue = 0.1f;
        swo.FindProperty("_rotationFrequency").floatValue = 0.1f;
        swo.ApplyModifiedPropertiesWithoutUndo();

        // Simple blocky kaiju (reads as a dark silhouette, which is eerier).
        // Only the eyes glow: no back spines, so nothing lights up between the legs.
        Box("Leg L", kb, new Vector3(-13, 24, 0), new Vector3(15, 48, 17), Vector3.zero, body);
        Box("Leg R", kb, new Vector3(13, 24, 0), new Vector3(15, 48, 17), Vector3.zero, body);
        Box("Torso", kb, new Vector3(0, 75, 2), new Vector3(42, 58, 30), new Vector3(10, 0, 0), body);
        Box("Shoulders", kb, new Vector3(0, 98, 8), new Vector3(48, 14, 24), new Vector3(10, 0, 0), body);
        Box("Arm L", kb, new Vector3(-29, 78, 12), new Vector3(9, 38, 9), new Vector3(-25, 0, -12), body);
        Box("Arm R", kb, new Vector3(29, 78, 12), new Vector3(9, 38, 9), new Vector3(-25, 0, 12), body);
        Box("Head", kb, new Vector3(0, 112, 18), new Vector3(18, 15, 24), new Vector3(8, 0, 0), body);
        Box("Jaw", kb, new Vector3(0, 104, 22), new Vector3(15, 5, 20), new Vector3(22, 0, 0), body);
        Box("Tail 1", kb, new Vector3(0, 30, -30), new Vector3(16, 14, 34), new Vector3(-20, 0, 0), body);
        Box("Tail 2", kb, new Vector3(0, 14, -58), new Vector3(10, 9, 32), new Vector3(-8, 0, 0), body);
        Box("Eye L", kb, new Vector3(-5, 115, 30), new Vector3(4, 2.5f, 1.5f), new Vector3(8, 0, 0), glow);
        Box("Eye R", kb, new Vector3(5, 115, 30), new Vector3(4, 2.5f, 1.5f), new Vector3(8, 0, 0), glow);

        // Mirrored copy for the wet street, inside the swaying body so it
        // follows every move.
        if (!Reflections) { kaijuRoot = kaiju.gameObject; kaijuBody = kb; kaiju.gameObject.SetActive(false); return new[] { kaiju.gameObject }; }
        var mirror = new GameObject("Reflection").transform;
        mirror.SetParent(kb, false);
        mirror.localScale = new Vector3(1, -1, 1);
        foreach (Transform part in kb)
        {
            if (part == mirror) continue;
            var copy = UnityEngine.Object.Instantiate(part.gameObject, mirror, false);
            copy.name = part.name;
        }

        kaijuRoot = kaiju.gameObject;
        kaijuBody = kb;
        kaiju.gameObject.SetActive(false);
        return new[] { kaiju.gameObject };
    }

    // White key 13 toggles the monsters: first hit on, next hit off.
    static void BuildMonsterPatch(GameObject[] monsters)
    {
        var patch = new GameObject("Monster Patch");
        patch.AddComponent<Patch>();
        var note = NoteNode(patch.transform, "Monsters (white 13)", new Vector2(0, 0), CameraChannel, White(13), 10);
        var toggle = Node<Klak.Wiring.Toggle>(patch.transform, "Toggle", new Vector2(260, 0));
        WireFloat(note, "_noteOnVelocityEvent", toggle, "trigger");
        float y = 0;
        foreach (var m in monsters)
        {
            var outNode = Node<ActiveStatusOut>(patch.transform, m.name + " Active", new Vector2(520, y));
            var so = new SerializedObject(outNode);
            so.FindProperty("_targetGameObject").objectReferenceValue = m;
            so.ApplyModifiedPropertiesWithoutUndo();
            WireVoid(toggle, "_onEvent", outNode, "Enable");
            WireVoid(toggle, "_offEvent", outNode, "Disable");
            y += 100;
        }
    }

    // ---------------------------------------------------------------- effects

    // Effects on the OP-Z motion track (ch 16), held for as long as the note
    // plays (white keys 1-3): rainbow, dreamy blur + bloom, night mode.
    // Each effect is a component on every camera, switched on/off together.

    static Material FxMat(string name, string shader)
    {
        var path = MatDir + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        var sh = Shader.Find(shader);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh;
        EditorUtility.SetDirty(m);
        return m;
    }

    static void BuildEffectsPatch(GameObject[] cams)
    {
        var rainbow = FxMat("Fx_Rainbow", "CityPak/FxRainbow");
        rainbow.SetFloat("_Kick", 0);
        var dream = FxMat("Fx_Dream", "CityPak/FxDream");
        var night = FxMat("Fx_Night", "CityPak/FxNight");
        var bloomShader = Shader.Find("Hidden/Kino/Bloom");

        var rainbowFx = new List<Behaviour>();
        var dreamFx = new List<Behaviour>();
        var nightFx = new List<Behaviour>();
        foreach (var go in cams)
        {
            var cam = go.GetComponentInChildren<Camera>(true).gameObject;

            var r = cam.AddComponent<Videolab.ImageEffect>(); r.material = rainbow; r.enabled = false;
            rainbowFx.Add(r);

            var d = cam.AddComponent<Videolab.ImageEffect>(); d.material = dream; d.enabled = false;
            var bloom = cam.AddComponent<Kino.Bloom>();
            var so = new SerializedObject(bloom);
            so.FindProperty("_shader").objectReferenceValue = bloomShader;
            so.FindProperty("_threshold").floatValue = 0.45f;
            so.FindProperty("_softKnee").floatValue = 0.7f;
            so.FindProperty("_radius").floatValue = 5f;
            so.FindProperty("_intensity").floatValue = 1.4f;
            so.FindProperty("_highQuality").boolValue = false;
            so.FindProperty("_antiFlicker").boolValue = false;
            so.ApplyModifiedPropertiesWithoutUndo();
            bloom.enabled = false;
            dreamFx.Add(d); dreamFx.Add(bloom);

            var n = cam.AddComponent<Videolab.ImageEffect>(); n.material = night; n.enabled = false;
            nightFx.Add(n);
        }

        var patch = new GameObject("Effects Patch");
        patch.AddComponent<Patch>();
        float y = 0;
        var sets = new[] {
            new KeyValuePair<string, List<Behaviour>>("Rainbow (white 1)", rainbowFx),
            new KeyValuePair<string, List<Behaviour>>("Dream (white 2)", dreamFx),
            new KeyValuePair<string, List<Behaviour>>("Night (white 3)", nightFx),
        };
        int[] noteNames = { White(1), White(2), White(3) };
        for (int e = 0; e < sets.Length; e++)
        {
            var note = NoteNode(patch.transform, sets[e].Key, new Vector2(0, y), CameraChannel, noteNames[e], 10);
            foreach (var fx in sets[e].Value)
            {
                var outNode = Node<ActiveStatusOut>(patch.transform, sets[e].Key + " " + fx.GetType().Name + " " + fx.transform.root.name, new Vector2(300, y));
                var so = new SerializedObject(outNode);
                so.FindProperty("_targetComponent").objectReferenceValue = fx;
                so.ApplyModifiedPropertiesWithoutUndo();
                WireVoid(note, "_noteOnEvent", outNode, "Enable");
                WireVoid(note, "_noteOffEvent", outNode, "Disable");
                y += 60;
            }
            y += 60;
        }

        // Rainbow hue jumps on every kick.
        var holder = new GameObject("Fx_Rainbow holder");
        holder.transform.SetParent(patch.transform, false);
        var hr = holder.AddComponent<MeshRenderer>();
        hr.sharedMaterial = rainbow;
        hr.enabled = false;
        var kick = NoteNode(patch.transform, "Kick (ch1) for rainbow", new Vector2(0, y), GroupChannel[Group.Kick], -1, GroupDecay[Group.Kick]);
        var kickOut = Node<MaterialFloatOut>(patch.transform, "Fx_Rainbow _Kick", new Vector2(300, y));
        var kso = new SerializedObject(kickOut);
        kso.FindProperty("_target").objectReferenceValue = hr;
        kso.FindProperty("_propertyName").stringValue = "_Kick";
        kso.FindProperty("_useSharedMaterial").boolValue = true;
        kso.ApplyModifiedPropertiesWithoutUndo();
        WireFloat(kick, "_valueEvent", kickOut, "floatInput");

        BuildMoreEffects(cams, patch.transform, y + 120);
    }

    // ---- VCR (C#), kaleidoscope (D#), feedback trails (F#), chromatic split (G#)

    static T AddFx<T>(GameObject cam, string shaderPath) where T : Behaviour
    {
        var fx = cam.AddComponent<T>();
        var so = new SerializedObject(fx);
        var sp = so.FindProperty("_shader");
        if (sp != null) sp.objectReferenceValue = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
        so.ApplyModifiedPropertiesWithoutUndo();
        fx.enabled = false;
        return fx;
    }

    static void SetProps(UnityEngine.Object o, Dictionary<string, float> floats)
    {
        var so = new SerializedObject(o);
        foreach (var kv in floats)
        {
            var p = so.FindProperty(kv.Key);
            if (p.propertyType == SerializedPropertyType.Integer) p.intValue = (int)kv.Value;
            else if (p.propertyType == SerializedPropertyType.Boolean) p.boolValue = kv.Value > 0;
            else p.floatValue = kv.Value;
        }
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    // A held note on the motion track switches a set of components on/off.
    static void HoldNote(Transform patch, string name, int key, List<Behaviour> fx, ref float y)
    {
        var note = NoteNode(patch, name, new Vector2(0, y), CameraChannel, key, 10);
        foreach (var f in fx)
        {
            var outNode = Node<ActiveStatusOut>(patch, name + " " + f.GetType().Name, new Vector2(300, y));
            var so = new SerializedObject(outNode);
            so.FindProperty("_targetComponent").objectReferenceValue = f;
            so.ApplyModifiedPropertiesWithoutUndo();
            WireVoid(note, "_noteOnEvent", outNode, "Enable");
            WireVoid(note, "_noteOffEvent", outNode, "Disable");
            y += 50;
        }
        y += 60;
    }

    // A drum track drives a property on a set of components: value * amp + bias.
    static void BeatToProperty(Transform patch, string name, Group g, float amp, float bias,
        List<Behaviour> targets, string property, ref float y)
    {
        var note = NoteNode(patch, name + " (ch" + GroupChannel[g] + ")", new Vector2(0, y), GroupChannel[g], -1, GroupDecay[g]);
        var filter = Node<FloatFilter>(patch, name + " scale", new Vector2(260, y));
        SetProps(filter, new Dictionary<string, float> { { "_amplitude", amp }, { "_bias", bias } });
        WireFloat(note, "_valueEvent", filter, "input");
        foreach (var t in targets)
        {
            var outNode = Node<FloatOut>(patch, name + " -> " + t.GetType().Name + "." + property, new Vector2(520, y));
            var so = new SerializedObject(outNode);
            so.FindProperty("_target").objectReferenceValue = t;
            so.FindProperty("_propertyName").stringValue = property;
            so.ApplyModifiedPropertiesWithoutUndo();
            WireFloat(filter, "_outputEvent", outNode, "input");
            y += 50;
        }
        y += 60;
    }

    static void BuildMoreEffects(GameObject[] cams, Transform patch, float y)
    {
        var vhsMat = FxMat("Fx_VHS", "CityPak/FxVHS");
        var splitMat = FxMat("Fx_Split", "CityPak/FxSplit");
        splitMat.SetFloat("_Kick", 0);

        var kaleido = new List<Behaviour>();
        var trails = new List<Behaviour>();
        var split = new List<Behaviour>();
        var vcr = new List<Behaviour>();
        var glitches = new List<Behaviour>();
        var quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");

        foreach (var go in cams)
        {
            var cam = go.GetComponentInChildren<Camera>(true).gameObject;

            // Kaleidoscope: 6-way mirrored mandala.
            var mirror = AddFx<Kino.Mirror>(cam, "Assets/Kino/Mirror/Shader/Mirror.shader");
            SetProps(mirror, new Dictionary<string, float> { { "_repeat", 6 }, { "_offset", 0 }, { "_roll", 0 }, { "_symmetry", 1 } });
            kaleido.Add(mirror);

            // Chromatic split, punched by the kick.
            var sp = cam.AddComponent<Videolab.ImageEffect>(); sp.material = splitMat; sp.enabled = false;
            split.Add(sp);

            // VCR: Tube (bleed, fringe, scanlines) + VHS layer + Analog Glitch.
            var tube = AddFx<Kino.Tube>(cam, "Assets/Kino/Tube/Shader/TubeFx.shader");
            SetProps(tube, new Dictionary<string, float> { { "_bleeding", 0.6f }, { "_fringing", 0.5f }, { "_scanline", 0.6f } });
            var vhs = cam.AddComponent<Videolab.ImageEffect>(); vhs.material = vhsMat; vhs.enabled = false;
            var glitch = AddFx<Kino.AnalogGlitch>(cam, "Assets/Kino/Glitch/Shader/AnalogGlitch.shader");
            SetProps(glitch, new Dictionary<string, float> { { "_scanLineJitter", 0.1f }, { "_verticalJump", 0 }, { "_horizontalShake", 0 }, { "_colorDrift", 0.15f } });
            vcr.Add(tube); vcr.Add(vhs); vcr.Add(glitch);
            glitches.Add(glitch);

            // Feedback trails: last, it reuses the finished frame.
            var fb = AddFx<Kino.Feedback>(cam, "Assets/Kino/Feedback/Shader/Feedback.shader");
            var fso = new SerializedObject(fb);
            fso.FindProperty("_mesh").objectReferenceValue = quad;
            fso.FindProperty("_color").colorValue = new Color(0.93f, 0.93f, 0.96f, 1f);
            fso.FindProperty("_scale").floatValue = 1.02f;
            fso.FindProperty("_rotation").floatValue = 0.4f;
            fso.ApplyModifiedPropertiesWithoutUndo();
            trails.Add(fb);
        }

        HoldNote(patch, "VCR (white 4)", White(4), vcr, ref y);
        HoldNote(patch, "Kaleidoscope (white 5)", White(5), kaleido, ref y);
        HoldNote(patch, "Trails (white 6)", White(6), trails, ref y);
        HoldNote(patch, "Chromatic split (white 7)", White(7), split, ref y);

        // Snare = tape tracking hiccup (jitter + a small roll).
        BeatToProperty(patch, "Snare jitter", Group.Snare, 0.5f, 0.1f, glitches, "scanLineJitter", ref y);
        BeatToProperty(patch, "Snare roll", Group.Snare, 0.12f, 0f, glitches, "verticalJump", ref y);
        // Kick = kaleidoscope twists a little.
        BeatToProperty(patch, "Kick twist", Group.Kick, 15f, 0f, kaleido, "roll", ref y);

        // Kick punches the chromatic split.
        var holder = new GameObject("Fx_Split holder");
        holder.transform.SetParent(patch, false);
        var hr = holder.AddComponent<MeshRenderer>();
        hr.sharedMaterial = splitMat;
        hr.enabled = false;
        var kick = NoteNode(patch, "Kick (ch1) for split", new Vector2(0, y), GroupChannel[Group.Kick], -1, GroupDecay[Group.Kick]);
        var kickOut = Node<MaterialFloatOut>(patch, "Fx_Split _Kick", new Vector2(300, y));
        var kso = new SerializedObject(kickOut);
        kso.FindProperty("_target").objectReferenceValue = hr;
        kso.FindProperty("_propertyName").stringValue = "_Kick";
        kso.FindProperty("_useSharedMaterial").boolValue = true;
        kso.ApplyModifiedPropertiesWithoutUndo();
        WireFloat(kick, "_valueEvent", kickOut, "floatInput");

        BuildExtraEffects(cams, patch, y + 120);
    }

    // Drives a material float from a drum track, through a disabled holder renderer.
    static void BeatToMaterial(Transform patch, string name, Group g, Material m, string property, ref float y)
    {
        var holder = new GameObject(m.name + " holder");
        holder.transform.SetParent(patch, false);
        var hr = holder.AddComponent<MeshRenderer>();
        hr.sharedMaterial = m;
        hr.enabled = false;
        var note = NoteNode(patch, name + " (ch" + GroupChannel[g] + ")", new Vector2(0, y), GroupChannel[g], -1, GroupDecay[g]);
        var outNode = Node<MaterialFloatOut>(patch, m.name + " " + property, new Vector2(300, y));
        var so = new SerializedObject(outNode);
        so.FindProperty("_target").objectReferenceValue = hr;
        so.FindProperty("_propertyName").stringValue = property;
        so.FindProperty("_useSharedMaterial").boolValue = true;
        so.ApplyModifiedPropertiesWithoutUndo();
        WireFloat(note, "_valueEvent", outNode, "floatInput");
        y += 120;
    }

    // ---- white 8-12: digital glitch, 1-bit dither, hologram, thermal, strobe
    static void BuildExtraEffects(GameObject[] cams, Transform patch, float y)
    {
        var thermalMat = FxMat("Fx_Thermal", "CityPak/FxThermal");
        var strobeMat = FxMat("Fx_Strobe", "CityPak/FxStrobe");
        var ditherMat = FxMat("Fx_Dither", "CityPak/FxDither");
        ditherMat.SetFloat("_Gain", 1.1f);
        strobeMat.SetFloat("_Snare", 0);

        var glitch = new List<Behaviour>();
        var dither = new List<Behaviour>();
        var holo = new List<Behaviour>();
        var thermal = new List<Behaviour>();
        var strobe = new List<Behaviour>();

        foreach (var go in cams)
        {
            var cam = go.GetComponentInChildren<Camera>(true).gameObject;

            // Hologram: glowing contour lines over a black void (needs depth).
            var iso = AddFx<Kino.Isoline>(cam, "Assets/Kino/Isoline/Shader/Isoline.shader");
            var iso_so = new SerializedObject(iso);
            iso_so.FindProperty("_lineColor").colorValue = new Color(0.55f, 1f, 1.1f, 1f);
            iso_so.FindProperty("_luminanceBlending").floatValue = 0.25f;
            iso_so.FindProperty("_fallOffDepth").floatValue = 400f;
            iso_so.FindProperty("_backgroundColor").colorValue = Color.black;
            iso_so.FindProperty("_axis").vector3Value = Vector3.up;      // horizontal "floor" lines
            iso_so.FindProperty("_interval").floatValue = 2.5f;
            iso_so.FindProperty("_modulationAxis").vector3Value = Vector3.up; // scan wave rising up the towers
            iso_so.FindProperty("_modulationFrequency").floatValue = 0.02f;
            iso_so.FindProperty("_modulationSpeed").floatValue = 1.5f;
            iso_so.ApplyModifiedPropertiesWithoutUndo();
            holo.Add(iso);

            var th = cam.AddComponent<Videolab.ImageEffect>(); th.material = thermalMat; th.enabled = false;
            thermal.Add(th);

            // 1-bit dither: hard black/white ordered dither, chunky pixels.
            var bin = cam.AddComponent<Videolab.ImageEffect>(); bin.material = ditherMat; bin.enabled = false;
            dither.Add(bin);

            // Digital glitch: blocky corruption, spikes on the snare.
            var dg = AddFx<Kino.DigitalGlitch>(cam, "Assets/Kino/Glitch/Shader/DigitalGlitch.shader");
            SetProps(dg, new Dictionary<string, float> { { "_intensity", 0.1f } });
            glitch.Add(dg);

            var st = cam.AddComponent<Videolab.ImageEffect>(); st.material = strobeMat; st.enabled = false;
            strobe.Add(st);
        }

        HoldNote(patch, "Digital glitch (white 8)", White(8), glitch, ref y);
        HoldNote(patch, "1-bit dither (white 9)", White(9), dither, ref y);
        HoldNote(patch, "Hologram (white 10)", White(10), holo, ref y);
        HoldNote(patch, "Thermal (white 11)", White(11), thermal, ref y);
        HoldNote(patch, "Strobe (white 12)", White(12), strobe, ref y);

        BeatToProperty(patch, "Snare glitch", Group.Snare, 0.6f, 0.08f, glitch, "intensity", ref y);
        BeatToMaterial(patch, "Snare strobe", Group.Snare, strobeMat, "_Snare", ref y);
    }

    // ---------------------------------------------------------------- previews

    static int CountTris()
    {
        int t = 0;
        foreach (var mf in UnityEngine.Object.FindObjectsOfType<MeshFilter>())
            if (mf.sharedMesh != null) t += mf.sharedMesh.triangles.Length / 3;
        return t;
    }

    [MenuItem("CityPak/Render Previews")]
    public static void RenderPreviews()
    {
        EditorSceneManager.OpenScene(ScenePath);
        foreach (var g in Resources.FindObjectsOfTypeAll<GameObject>())
            if (g.name == "Kaiju" && g.scene.path == ScenePath)
            {
                g.SetActive(true);
                // CITYPAK_HIDE_KAIJU=1 keeps the kaiju a surprise in README shots
                // (it stays active so its eye camera still renders).
                if (Environment.GetEnvironmentVariable("CITYPAK_HIDE_KAIJU") == "1")
                    foreach (var r in g.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            }
        // Show some lights so the previews are not all dark.
        foreach (var m in AssetDatabase.FindAssets("t:Material", new[] { MatDir.TrimEnd('/') }))
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(m));
            if (mat.HasProperty("_Glow")) mat.SetFloat("_Glow", mat.name.Contains("Kick") || mat.name.Contains("Perc") ? 0.6f : 0.15f);
            if (mat.HasProperty("_Snare")) mat.SetFloat("_Snare", 1f);
        }
        var rt = new RenderTexture(960, 540, 24);
        var tex = new Texture2D(960, 540, TextureFormat.RGB24, false);
        foreach (var cam in Resources.FindObjectsOfTypeAll<Camera>())
        {
            if (cam.gameObject.scene.path != ScenePath) continue;
            var go = cam.transform.parent != null && cam.transform.parent.name.StartsWith("Cam") && cam.transform.parent.name != "Cameras" ? cam.transform.parent.gameObject : cam.gameObject;
            bool was = go.activeSelf;
            go.SetActive(true);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            go.SetActive(was);
            File.WriteAllBytes("Logs/preview_" + go.name.Replace(" ", "_") + ".png", tex.EncodeToPNG());
        }
        foreach (var m in AssetDatabase.FindAssets("t:Material", new[] { MatDir.TrimEnd('/') }))
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(m));
            if (mat.HasProperty("_Glow")) mat.SetFloat("_Glow", 0);
            if (mat.HasProperty("_Snare")) mat.SetFloat("_Snare", 0);
        }
        AssetDatabase.SaveAssets();
        Debug.Log("[CityPak] Previews written to Logs/");
    }

    // Checking aid: drone camera with each effect component on its own,
    // plus camera 5 with the kaiju on. Writes Logs/fx_*.png.
    public static void RenderEffectPreviews()
    {
        EditorSceneManager.OpenScene(ScenePath);
        var rt = new RenderTexture(480, 270, 24);
        var tex = new Texture2D(480, 270, TextureFormat.RGB24, false);
        Action<Camera, string> shot = (cam, file) => {
            cam.targetTexture = rt; cam.Render();
            RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, 480, 270), 0, 0); tex.Apply();
            RenderTexture.active = null; cam.targetTexture = null;
            File.WriteAllBytes("Logs/" + file + ".png", tex.EncodeToPNG());
        };
        GameObject kaiju = null, street = null, drone = null;
        foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
        {
            if (go.scene.path != ScenePath) continue;
            if (go.name == "Kaiju") kaiju = go;
            if (go.name == "Cam5 Street Kaiju") street = go;
            if (go.name == "Cam3 Drone") drone = go;
        }
        kaiju.SetActive(true);
        street.SetActive(true);
        shot(street.GetComponent<Camera>(), "fx_cam5_kaiju");
        street.SetActive(false);
        drone.SetActive(true);
        var dcam = drone.GetComponentInChildren<Camera>();
        int i = 0;
        foreach (var b in dcam.GetComponents<Behaviour>())
        {
            if (b is Camera || b is BrownianMotion || b.enabled) continue;
            b.enabled = true;
            var label = b.GetType().Name + (b is Videolab.ImageEffect ? "_" + ((Videolab.ImageEffect)b).material.name : "");
            shot(dcam, "fx_" + (i++).ToString("00") + "_" + label);
            b.enabled = false;
        }
        Debug.Log("[CityPak] Effect previews written");
    }

    // Checking aid: kaiju close-ups from the front, side and three-quarter. Logs/kaiju_*.png
    public static void RenderKaijuCloseups()
    {
        EditorSceneManager.OpenScene(ScenePath);
        GameObject kaiju = null;
        foreach (var g in Resources.FindObjectsOfTypeAll<GameObject>())
            if (g.name == "Kaiju" && g.scene.path == ScenePath) kaiju = g;
        kaiju.SetActive(true);
        var glow = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "Monster_Glow.mat");
        glow.SetFloat("_Glow", 0.5f);
        var go = new GameObject("tmp cam");
        var cam = go.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = FogColor; cam.farClipPlane = 900;
        var rt = new RenderTexture(480, 360, 24);
        var tex = new Texture2D(480, 360, TextureFormat.RGB24, false);
        var k = kaiju.transform;
        var centre = k.position + Vector3.up * 62f;
        var views = new[] { new KeyValuePair<string, float>("front", 0f), new KeyValuePair<string, float>("threequarter", 40f), new KeyValuePair<string, float>("side", 90f) };
        foreach (var v in views)
        {
            var dir = Quaternion.AngleAxis(v.Value, Vector3.up) * k.forward;
            go.transform.position = centre + dir * 200f + Vector3.up * 70f;
            go.transform.LookAt(centre);
            cam.fieldOfView = 40f;
            cam.targetTexture = rt; cam.Render();
            RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, 480, 360), 0, 0); tex.Apply();
            RenderTexture.active = null; cam.targetTexture = null;
            File.WriteAllBytes("Logs/kaiju_" + v.Key + ".png", tex.EncodeToPNG());
        }
        glow.SetFloat("_Glow", 0f);
        UnityEngine.Object.DestroyImmediate(go);
    }

    public static void BuildAndPreview()
    {
        Build();
        RenderPreviews();
    }
}
