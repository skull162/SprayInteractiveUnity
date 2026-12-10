using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Graffiti.Calibration;
using Graffiti.Targets;

namespace Graffiti.Editor
{
    /// <summary>
    /// Multi-target automation: Graffiti_V05_MultiTarget (from Graffiti_V04) with Wall / Train / Plane paint targets,
    /// ink-curtain transitions and the target selector. Train and plane are procedural placeholder prefabs that can be
    /// replaced later (see Documentation/MultiTarget_Switching.md). All commands are safe to run repeatedly: they
    /// regenerate only their own assets and scene.
    /// </summary>
    [InitializeOnLoad]
    public static class GraffitiV05Builder
    {
        public const string ScenePath = GraffitiAssetBuilder.Root + "/Scenes/Graffiti_V05_MultiTarget.unity";
        public const string PrefabFolder = GraffitiAssetBuilder.Root + "/Prefabs/Targets";
        public const string TrainPrefabPath = PrefabFolder + "/Target_Train.prefab";
        public const string PlanePrefabPath = PrefabFolder + "/Target_Plane.prefab";
        const string RunTestsKey = "Graffiti.RunTargetTests";

        static GraffitiV05Builder()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("Tools/Graffiti/Build Multi Target Scene", priority = 32)]
        public static void BuildSceneMenu()
        {
            if (Confirm()) BuildScene();
        }

        [MenuItem("Tools/Graffiti/Rebuild Train Target", priority = 33)]
        public static void RebuildTrainMenu()
        {
            if (Confirm()) BuildTrainPrefab();
        }

        [MenuItem("Tools/Graffiti/Rebuild Plane Target", priority = 34)]
        public static void RebuildPlaneMenu()
        {
            if (Confirm()) BuildPlanePrefab();
        }

        [MenuItem("Tools/Graffiti/Validate Target Switching", priority = 48)]
        public static void ValidateMenu()
        {
            string r = Validate(out int errors);
            if (errors > 0) Debug.LogError(r);
            else Debug.Log(r);
        }

        [MenuItem("Tools/Graffiti/Run Target Switching Tests", priority = 49)]
        public static void RunTestsMenu()
        {
            if (Application.isPlaying)
            {
                var seq = Object.FindAnyObjectByType<MultiTargetDiagnosticSequence>();
                if (seq != null) seq.Run();
                else Debug.LogWarning("[Graffiti] Open Graffiti_V05_MultiTarget to run the target switching tests.");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (SceneManager.GetActiveScene().path != ScenePath) EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            SessionState.SetBool(RunTestsKey, true);
            EditorApplication.EnterPlaymode();
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(RunTestsKey, false)) return;
            SessionState.SetBool(RunTestsKey, false);
            EditorApplication.delayCall += () =>
            {
                var seq = Object.FindAnyObjectByType<MultiTargetDiagnosticSequence>();
                if (seq != null) seq.Run();
            };
        }

        static bool Confirm()
        {
            if (Application.isPlaying)
            {
                Debug.LogError("[Graffiti] Exit Play Mode before building.");
                return false;
            }
            return EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
        }

        // ---------------------------------------------------------------------------------------------
        // Materials and helpers
        // ---------------------------------------------------------------------------------------------

        static Material Lit(string name, Color c, float metallic, float smoothness)
        {
            var m = GraffitiV02Builder.Material(name, Shader.Find("Universal Render Pipeline/Lit"), c);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smoothness);
            EditorUtility.SetDirty(m);
            return m;
        }

        static Material Glow(string name, Color c) => GraffitiV02Builder.Material(name, Shader.Find("Universal Render Pipeline/Unlit"), c);

        static Mesh SaveMesh(string name, Mesh built)
        {
            string path = $"{GraffitiAssetBuilder.Root}/Prefabs/Meshes/{name}.asset";
            built.name = name;
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh == null)
            {
                AssetDatabase.CreateAsset(built, path);
                return built;
            }
            mesh.Clear();
            mesh.indexFormat = built.indexFormat;
            mesh.SetVertices(built.vertices);
            mesh.SetNormals(built.normals);
            mesh.SetTangents(built.tangents);
            mesh.SetUVs(0, built.uv);
            mesh.SetTriangles(built.triangles, 0);
            mesh.RecalculateBounds();
            Object.DestroyImmediate(built);
            EditorUtility.SetDirty(mesh);
            return mesh;
        }

        static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 scale, Material m, Vector3 euler = default, bool collider = true)
        {
            return Prim(PrimitiveType.Cube, name, parent, pos, scale, m, euler, collider);
        }

        static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material m, Vector3 euler = default, bool collider = true)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localEulerAngles = euler;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = m;
            if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        static PaintableSurface Paintable(string name, Transform parent, Vector3 pos, Mesh mesh, Material m, GraffitiAssetBuilder.Assets a)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.layer = a.paintableLayer;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = m;
            var col = go.AddComponent<MeshCollider>();
            col.sharedMesh = mesh;
            var ps = go.AddComponent<PaintableSurface>();
            ps.paintCollider = col;
            ps.overlayMaterial = a.overlay;
            return ps;
        }

        static Transform Anchor(Transform parent, Vector3 pos, Vector3 lookAt)
        {
            var t = new GameObject("Camera Anchor").transform;
            t.SetParent(parent, false);
            t.localPosition = pos;
            t.LookAt(parent.TransformPoint(lookAt));
            return t;
        }

        static GameObject SavePrefab(GameObject root, string path)
        {
            if (!AssetDatabase.IsValidFolder(PrefabFolder)) AssetDatabase.CreateFolder(GraffitiAssetBuilder.Root + "/Prefabs", "Targets");
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        // ---------------------------------------------------------------------------------------------
        // Train target: metro car on a track, depot backdrop. Side (paintable) face at z = 0, centred at y = 2.5.
        // ---------------------------------------------------------------------------------------------

        public static GameObject BuildTrainPrefab()
        {
            var a = GraffitiAssetBuilder.EnsureAll();
            var body = Lit("M_TrainBody", new Color(0.78f, 0.8f, 0.82f), 0.35f, 0.55f);
            var cab = Lit("M_TrainCab", new Color(0.12f, 0.13f, 0.15f), 0.2f, 0.45f);
            var under = Lit("M_TrainUnderframe", new Color(0.06f, 0.06f, 0.065f), 0.1f, 0.3f);
            var steel = Lit("M_Rail", new Color(0.55f, 0.55f, 0.57f), 0.9f, 0.7f);
            var sleeper = Lit("M_Sleeper", new Color(0.22f, 0.21f, 0.2f), 0f, 0.15f);
            var ballast = Lit("M_Ballast", new Color(0.27f, 0.25f, 0.23f), 0f, 0.05f);
            var depot = Lit("M_DepotWall", new Color(0.16f, 0.17f, 0.19f), 0f, 0.2f);
            var lamp = Glow("M_DepotLamp", new Color(1f, 0.93f, 0.8f));
            var roofUnit = Lit("M_TrainRoofUnit", new Color(0.6f, 0.62f, 0.64f), 0.3f, 0.4f);

            var bodyMesh = SaveMesh("Mesh_TrainBody", GraffitiProceduralMeshes.TrainBody());
            var endsMesh = SaveMesh("Mesh_TrainEnds", GraffitiProceduralMeshes.TrainEnds());

            var root = new GameObject("Target_Train");
            var target = root.AddComponent<PaintTarget>();
            target.kind = TargetKind.Train;
            target.displayName = "TRAIN";
            var t = root.transform;

            // Car body: 13 m long, side face at z = 0, body from y = 1.0 to 4.05 (centre ~2.5).
            Paintable("Train Body (paintable)", t, new Vector3(0f, 1.0f, 0f), bodyMesh, body, a);
            var ends = new GameObject("Train Ends");
            ends.transform.SetParent(t, false);
            ends.transform.localPosition = new Vector3(0f, 1.0f, 0f);
            ends.AddComponent<MeshFilter>().sharedMesh = endsMesh;
            ends.AddComponent<MeshRenderer>().sharedMaterial = cab;

            var details = new GameObject("Details").transform;
            details.SetParent(t, false);
            Box("Skirt", details, new Vector3(0f, 0.9f, 1.5f), new Vector3(12.4f, 0.3f, 2.7f), under);
            Box("Livery Stripe", details, new Vector3(0f, 1.05f, -0.02f), new Vector3(12.9f, 0.14f, 0.04f), Lit("M_TrainStripe", new Color(0.85f, 0.12f, 0.15f), 0.2f, 0.5f), default, false);
            foreach (float x in new[] { -3.2f, 3.2f })
                Box("Roof Unit", details, new Vector3(x, 4.17f, 1.5f), new Vector3(2.6f, 0.3f, 1.7f), roofUnit, default, false);
            foreach (float x in new[] { -6.72f, 6.72f })
                Box("Coupler", details, new Vector3(x, 1.15f, 1.5f), new Vector3(0.45f, 0.25f, 0.4f), under, default, false);
            foreach (float bx in new[] { -4.4f, 4.4f })
            {
                Box("Bogie Frame", details, new Vector3(bx, 0.82f, 1.5f), new Vector3(2.7f, 0.28f, 2.5f), under, default, false);
                foreach (float wx in new[] { -0.9f, 0.9f })
                    foreach (float wz in new[] { 0.18f, 2.82f })
                        Prim(PrimitiveType.Cylinder, "Wheel", details, new Vector3(bx + wx, 0.71f, wz), new Vector3(0.84f, 0.06f, 0.84f), under, new Vector3(90f, 0f, 0f), false);
            }

            var track = new GameObject("Track").transform;
            track.SetParent(t, false);
            Box("Ballast", track, new Vector3(0f, -0.04f, 1.5f), new Vector3(34f, 0.12f, 4.6f), ballast);
            for (int i = -16; i <= 16; i++)
                Box("Sleeper", track, new Vector3(i * 1.0f, 0.08f, 1.5f), new Vector3(0.26f, 0.12f, 2.7f), sleeper, default, false);
            foreach (float z in new[] { 0.18f, 2.82f })
                Box("Rail", track, new Vector3(0f, 0.215f, z), new Vector3(34f, 0.15f, 0.08f), steel, default, false);

            var env = new GameObject("Depot").transform;
            env.SetParent(t, false);
            Prim(PrimitiveType.Plane, "Depot Floor", env, new Vector3(0f, -0.1f, 4f), new Vector3(7f, 1f, 5f), ballast);
            Box("Depot Wall", env, new Vector3(0f, 6f, 9.5f), new Vector3(70f, 12f, 0.5f), depot);
            for (int i = -3; i <= 3; i++)
                Box("Depot Lamp", env, new Vector3(i * 7f, 7.6f, 9.2f), new Vector3(3.2f, 0.12f, 0.1f), lamp, default, false);

            target.cameraAnchor = Anchor(t, new Vector3(0f, 2.9f, -16.5f), new Vector3(0f, 2.2f, 0f));
            target.cameraFieldOfView = 34f;
            return SavePrefab(root, TrainPrefabPath);
        }

        // ---------------------------------------------------------------------------------------------
        // Plane target: airliner fuselage in a hangar. Visible fuselage side at z = 0, axis at y = 2.55.
        // ---------------------------------------------------------------------------------------------

        public static GameObject BuildPlanePrefab()
        {
            var a = GraffitiAssetBuilder.EnsureAll();
            var skin = Lit("M_PlaneSkin", new Color(0.93f, 0.94f, 0.96f), 0.1f, 0.65f);
            var trim = Lit("M_PlaneTrim", new Color(0.16f, 0.18f, 0.22f), 0.2f, 0.55f);
            var glass = Lit("M_PlaneGlass", new Color(0.05f, 0.07f, 0.1f), 0.6f, 0.9f);
            var engine = Lit("M_PlaneEngine", new Color(0.7f, 0.72f, 0.75f), 0.6f, 0.6f);
            var gear = Lit("M_PlaneGear", new Color(0.1f, 0.1f, 0.11f), 0.3f, 0.4f);
            var floor = Lit("M_HangarFloor", new Color(0.46f, 0.47f, 0.48f), 0f, 0.35f);
            var hangar = Lit("M_HangarWall", new Color(0.2f, 0.22f, 0.25f), 0.1f, 0.3f);
            var marking = Glow("M_HangarMarking", new Color(1f, 0.78f, 0.1f));
            var lamp = Glow("M_HangarLamp", new Color(0.92f, 0.96f, 1f));

            var fuselageMesh = SaveMesh("Mesh_PlaneFuselage", GraffitiProceduralMeshes.PlaneFuselage());

            var root = new GameObject("Target_Plane");
            var target = root.AddComponent<PaintTarget>();
            target.kind = TargetKind.Plane;
            target.displayName = "PLANE";
            var t = root.transform;

            // Fuselage 24 m (x -12..12, nose at -x), radius 2.0, belly at y = 0.55 -> axis y = 2.55, side at z = 0.
            Paintable("Fuselage (paintable)", t, new Vector3(0f, 0.55f, 0f), fuselageMesh, skin, a);

            var parts = new GameObject("Airframe").transform;
            parts.SetParent(t, false);
            // Low wings, swept, rooted aft of the paint area.
            Box("Wing Near", parts, new Vector3(3.0f, 1.0f, -3.6f), new Vector3(4.2f, 0.3f, 8.0f), skin, new Vector3(0f, -24f, 0f));
            Box("Wing Far", parts, new Vector3(3.0f, 1.0f, 7.6f), new Vector3(4.2f, 0.3f, 8.0f), skin, new Vector3(0f, 24f, 0f));
            foreach (float z in new[] { -2.9f, 6.9f })
            {
                Prim(PrimitiveType.Cylinder, "Engine", parts, new Vector3(1.6f, 0.62f, z), new Vector3(1.5f, 1.8f, 1.5f), engine, new Vector3(0f, 0f, 90f));
                Prim(PrimitiveType.Cylinder, "Engine Intake", parts, new Vector3(-0.22f, 0.62f, z), new Vector3(1.25f, 0.03f, 1.25f), trim, new Vector3(0f, 0f, 90f), false);
            }
            Box("Fin", parts, new Vector3(10.2f, 5.6f, 2.0f), new Vector3(4.4f, 4.0f, 0.3f), skin, new Vector3(0f, 0f, -32f));
            Box("Stabilizer Near", parts, new Vector3(10.9f, 3.65f, 0.0f), new Vector3(2.4f, 0.18f, 4.4f), skin, new Vector3(0f, -22f, 0f), false);
            Box("Stabilizer Far", parts, new Vector3(10.9f, 3.65f, 4.0f), new Vector3(2.4f, 0.18f, 4.4f), skin, new Vector3(0f, 22f, 0f), false);
            Box("Cockpit Windows", parts, new Vector3(-9.95f, 3.45f, 0.42f), new Vector3(1.3f, 0.3f, 0.06f), glass, new Vector3(-42f, 0f, 0f), false);
            Box("Belly Fairing", parts, new Vector3(2.5f, 0.62f, 2.0f), new Vector3(7.0f, 0.3f, 3.0f), trim, default, false);
            // Landing gear
            Prim(PrimitiveType.Cylinder, "Nose Gear Leg", parts, new Vector3(-8.6f, 0.45f, 2.0f), new Vector3(0.14f, 0.35f, 0.14f), gear, default, false);
            Prim(PrimitiveType.Cylinder, "Nose Wheel", parts, new Vector3(-8.6f, 0.3f, 2.0f), new Vector3(0.6f, 0.12f, 0.6f), gear, new Vector3(90f, 0f, 0f), false);
            foreach (float z in new[] { 0.9f, 3.1f })
            {
                Prim(PrimitiveType.Cylinder, "Main Gear Leg", parts, new Vector3(3.2f, 0.45f, z), new Vector3(0.2f, 0.35f, 0.2f), gear, default, false);
                Prim(PrimitiveType.Cylinder, "Main Wheel", parts, new Vector3(3.2f, 0.42f, z), new Vector3(0.84f, 0.2f, 0.84f), gear, new Vector3(90f, 0f, 0f), false);
            }

            var env = new GameObject("Hangar").transform;
            env.SetParent(t, false);
            Prim(PrimitiveType.Plane, "Hangar Floor", env, new Vector3(0f, 0f, 4f), new Vector3(8f, 1f, 6f), floor);
            Box("Guide Line", env, new Vector3(0f, 0.005f, 2.0f), new Vector3(60f, 0.01f, 0.18f), marking, default, false);
            Box("Stop Bar", env, new Vector3(-12.5f, 0.005f, 2.0f), new Vector3(0.18f, 0.01f, 5f), marking, default, false);
            Box("Hangar Back Wall", env, new Vector3(0f, 8f, 15f), new Vector3(80f, 16f, 0.5f), hangar);
            for (int i = -4; i <= 4; i++)
                Box("Hangar Light", env, new Vector3(i * 8f, 12.5f, 14.7f), new Vector3(4.5f, 0.25f, 0.1f), lamp, default, false);

            target.cameraAnchor = Anchor(t, new Vector3(-0.5f, 4.2f, -25f), new Vector3(-0.5f, 2.6f, 0f));
            target.cameraFieldOfView = 36f;
            return SavePrefab(root, PlanePrefabPath);
        }

        // ---------------------------------------------------------------------------------------------
        // Scene
        // ---------------------------------------------------------------------------------------------

        public static string BuildScene()
        {
            var trainPrefab = BuildTrainPrefab();
            var planePrefab = BuildPlanePrefab();
            if (!File.Exists(GraffitiV04Builder.V04ScenePath)) GraffitiV04Builder.BuildV04Scene();
            var src = EditorSceneManager.OpenScene(GraffitiV04Builder.V04ScenePath, OpenSceneMode.Single);
            EditorSceneManager.SaveScene(src, ScenePath, true);
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            var gm = Object.FindAnyObjectByType<GraffitiManager>();
            var spray = Object.FindAnyObjectByType<SprayController>();
            var display = Object.FindAnyObjectByType<DisplayConfigurationManager>();
            var wizard = Object.FindAnyObjectByType<CalibrationWizard>();
            var ui = Object.FindAnyObjectByType<GraffitiUIController>();
            var operatorPanel = Object.FindAnyObjectByType<CalibrationOperatorPanel>();
            gm.wallSceneName = "Graffiti_V05_MultiTarget";

            var targetsRoot = new GameObject("Paint Targets").transform;
            var wallGo = new GameObject("Target_Wall");
            wallGo.transform.SetParent(targetsRoot, false);
            var wall = wallGo.AddComponent<PaintTarget>();
            wall.kind = TargetKind.Wall;
            wall.displayName = "WALL";
            wall.useDisplayCanvasOutput = true;
            wall.members = new[] { GameObject.Find("Environment"), GameObject.Find("Physical Canvas") }.Where(g => g != null).ToArray();
            var cam = spray.aimCamera;
            var wallAnchor = new GameObject("Camera Anchor").transform;
            wallAnchor.SetParent(wallGo.transform, false);
            wallAnchor.SetPositionAndRotation(cam.transform.position, cam.transform.rotation);
            wall.cameraAnchor = wallAnchor;
            wall.cameraFieldOfView = cam.fieldOfView;

            var train = ((GameObject)PrefabUtility.InstantiatePrefab(trainPrefab, scene)).GetComponent<PaintTarget>();
            train.transform.SetParent(targetsRoot, false);
            var plane = ((GameObject)PrefabUtility.InstantiatePrefab(planePrefab, scene)).GetComponent<PaintTarget>();
            plane.transform.SetParent(targetsRoot, false);

            var rig = new GameObject("Target Switching");
            var switcher = rig.AddComponent<TargetSwitchManager>();
            var transition = rig.AddComponent<TargetTransitionController>();
            var sequence = rig.AddComponent<MultiTargetDiagnosticSequence>();
            transition.curtainMaterial = GraffitiV02Builder.Material("M_TargetTransition", Shader.Find("Graffiti/TargetTransition"), Color.white);
            switcher.manager = gm;
            switcher.sprayController = spray;
            switcher.display = display;
            switcher.calibrationWizard = wizard;
            switcher.transition = transition;
            switcher.targets = new[] { wall, train, plane };
            switcher.startTarget = TargetKind.Wall;
            sequence.switcher = switcher;
            sequence.manager = gm;
            sequence.controller = spray;

            foreach (var old in ui.GetComponents<TargetSelectionUI>()) Object.DestroyImmediate(old);
            var selector = ui.gameObject.AddComponent<TargetSelectionUI>();
            selector.switcher = switcher;
            selector.manager = gm;
            if (operatorPanel != null) operatorPanel.targetSwitcher = switcher;

            // Start with the wall visible in the editor too (the manager also enforces this at runtime).
            foreach (var r in train.GetComponentsInChildren<Renderer>(true)) r.enabled = true;

            GraffitiV03Builder.Save(scene, ScenePath);
            return "Built " + ScenePath;
        }

        // ---------------------------------------------------------------------------------------------
        // Validation
        // ---------------------------------------------------------------------------------------------

        public static string Validate(out int errors)
        {
            var sb = new StringBuilder();
            int err = 0, warn = 0;
            void Ok(string s) => sb.AppendLine("  OK    " + s);
            void Warn(string s) { warn++; sb.AppendLine("  WARN  " + s); }
            void Fail(string s) { err++; sb.AppendLine("  FAIL  " + s); }
            sb.AppendLine("[Graffiti] Target switching validation — " + System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

            foreach (var p in new[] { TrainPrefabPath, PlanePrefabPath })
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (go == null) { Fail("missing prefab " + p); continue; }
                var surfaces = go.GetComponentsInChildren<PaintableSurface>(true);
                var target = go.GetComponent<PaintTarget>();
                if (target == null || target.cameraAnchor == null) Fail(Path.GetFileName(p) + ": PaintTarget / camera anchor missing");
                foreach (var s in surfaces)
                {
                    var mesh = s.GetComponent<MeshFilter>().sharedMesh;
                    bool uv = mesh != null && mesh.uv.Length == mesh.vertexCount;
                    if (!uv || s.paintCollider == null || s.overlayMaterial == null) Fail($"{Path.GetFileName(p)}: {s.name} needs UVs, a collider and the overlay material");
                    else Ok($"{Path.GetFileName(p)}: {s.name} paintable ({mesh.vertexCount} vertices, UVs ok)");
                }
                if (surfaces.Length == 0) Fail(Path.GetFileName(p) + ": no PaintableSurface");
            }

            if (!File.Exists(ScenePath)) Fail(ScenePath + " missing");
            else
            {
                var scene = SceneManager.GetSceneByPath(ScenePath);
                bool opened = false;
                if (!scene.isLoaded && !Application.isPlaying)
                {
                    scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
                    opened = true;
                }
                if (scene.isLoaded)
                {
                    var roots = scene.GetRootGameObjects();
                    T[] All<T>() where T : Component => roots.SelectMany(r => r.GetComponentsInChildren<T>(true)).ToArray();
                    var targets = All<PaintTarget>();
                    var kinds = targets.Select(t => t.kind).Distinct().Count();
                    if (targets.Length != 3 || kinds != 3) Fail($"expected Wall, Train and Plane targets, found {targets.Length} ({kinds} kinds)");
                    else Ok("Wall, Train and Plane targets present");
                    foreach (var t in targets)
                    {
                        int n = t.kind == TargetKind.Wall
                            ? t.members.Where(m => m != null).Sum(m => m.GetComponentsInChildren<PaintableSurface>(true).Length)
                            : t.GetComponentsInChildren<PaintableSurface>(true).Length;
                        if (n == 0) Fail($"{t.displayName}: no paintable surface");
                        if (!t.useDisplayCanvasOutput && t.cameraAnchor == null) Fail($"{t.displayName}: camera anchor missing");
                    }
                    var sw = All<TargetSwitchManager>();
                    if (sw.Length != 1 || sw[0].manager == null || sw[0].sprayController == null || sw[0].transition == null || sw[0].display == null || sw[0].targets.Length != 3 || sw[0].targets.Any(x => x == null))
                        Fail("TargetSwitchManager missing or unwired");
                    else Ok("TargetSwitchManager wired (start " + sw[0].startTarget + ")");
                    var tr = All<TargetTransitionController>();
                    if (tr.Length != 1 || tr[0].curtainMaterial == null || tr[0].curtainMaterial.shader.name != "Graffiti/TargetTransition") Fail("transition controller / curtain material missing");
                    else Ok($"ink-curtain transition {tr[0].TotalDuration:F2} s");
                    var sel = All<TargetSelectionUI>();
                    if (sel.Length != 1 || sel[0].switcher == null) Fail("target selection UI missing or unwired");
                    else Ok("target selection UI wired");
                    var op = All<CalibrationOperatorPanel>();
                    if (op.Length == 1 && op[0].targetSwitcher == null) Warn("operator panel not linked to the target switcher");
                    if (All<MultiTargetDiagnosticSequence>().Length != 1) Fail("diagnostic sequence missing");
                    if (All<GraffitiManager>().Length != 1 || All<SprayController>().Length != 1) Fail("paint engine / spray controller missing");
                    int missing = roots.Sum(r => r.GetComponentsInChildren<Transform>(true).Sum(x => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(x.gameObject)));
                    if (missing > 0) Fail($"{missing} missing script(s)");
                    else Ok("no missing scripts");
                    if (!EditorBuildSettings.scenes.Any(s => s.path == ScenePath)) Fail("scene not in Build Settings");
                    if (opened) EditorSceneManager.CloseScene(scene, true);
                }
            }
            foreach (var p in new[] { GraffitiV04Builder.V04ScenePath, GraffitiV03Builder.V03ScenePath, GraffitiV03Builder.V03ObjectScenePath })
            {
                if (File.Exists(p)) Ok("earlier scene preserved: " + Path.GetFileName(p));
                else Fail("earlier scene missing: " + p);
            }
            sb.AppendLine($"Result: {err} error(s), {warn} warning(s)");
            errors = err;
            string path = GraffitiAssetBuilder.Root + "/Documentation/TargetSwitchingValidationReport.txt";
            File.WriteAllText(path, sb.ToString());
            AssetDatabase.ImportAsset(path);
            return sb.ToString();
        }
    }
}
