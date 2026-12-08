using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Graffiti.PSMove;
using Graffiti.Tracking;

namespace Graffiti.Editor
{
    /// <summary>
    /// V0.3 automation: 6DoF wall scene (from Graffiti_V02), 6DoF curved-surface scene (from Graffiti_3D_V01),
    /// 6DoF diagnostics scene, tracking validation and the 6DoF test runner. Idempotent: generated scenes are
    /// rebuilt from their sources each time; earlier scenes are never modified.
    /// </summary>
    [InitializeOnLoad]
    public static class GraffitiV03Builder
    {
        public const string V03ScenePath = GraffitiAssetBuilder.Root + "/Scenes/Graffiti_V03.unity";
        public const string V03ObjectScenePath = GraffitiAssetBuilder.Root + "/Scenes/Graffiti_3D_V03.unity";
        public const string DiagnosticsScenePath = GraffitiAssetBuilder.Root + "/Scenes/PSMove_6DoF_Diagnostics_V03.unity";
        const string RunTestsKey = "Graffiti.Run6DoFTests";

        internal struct Mats
        {
            public Material line, body, bulb, debug, wall, pillar;
        }

        static GraffitiV03Builder()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("Tools/Graffiti/Build V0.3 Scene", priority = 20)]
        public static void BuildV03Menu()
        {
            if (Confirm()) BuildV03Scene();
        }

        [MenuItem("Tools/Graffiti/Build V0.3 3D Scene", priority = 21)]
        public static void BuildV03ObjectMenu()
        {
            if (Confirm()) BuildV03ObjectScene();
        }

        [MenuItem("Tools/Graffiti/Build 6DoF Diagnostics", priority = 22)]
        public static void BuildDiagnosticsMenu()
        {
            if (Confirm()) BuildDiagnosticsScene();
        }

        [MenuItem("Tools/Graffiti/Validate Tracking Setup", priority = 43)]
        public static void ValidateMenu()
        {
            string r = Validate(out int errors);
            if (errors > 0) Debug.LogError(r);
            else Debug.Log(r);
        }

        [MenuItem("Tools/Graffiti/Run 6DoF Tests", priority = 44)]
        public static void RunTestsMenu()
        {
            if (Application.isPlaying)
            {
                var seq = Object.FindAnyObjectByType<SixDoFDiagnosticSequence>();
                if (seq != null) seq.Run();
                else Debug.LogWarning("[Graffiti] The open scene has no SixDoFDiagnosticSequence (use Graffiti_V03 or Graffiti_3D_V03).");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var active = SceneManager.GetActiveScene().path;
            if (active != V03ScenePath && active != V03ObjectScenePath) EditorSceneManager.OpenScene(V03ScenePath, OpenSceneMode.Single);
            SessionState.SetBool(RunTestsKey, true);
            EditorApplication.EnterPlaymode();
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(RunTestsKey, false)) return;
            SessionState.SetBool(RunTestsKey, false);
            EditorApplication.delayCall += () =>
            {
                var seq = Object.FindAnyObjectByType<SixDoFDiagnosticSequence>();
                if (seq != null) seq.Run();
            };
        }

        static bool Confirm()
        {
            if (Application.isPlaying)
            {
                Debug.LogError("[Graffiti] Exit Play Mode before building scenes.");
                return false;
            }
            return EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
        }

        public static string BuildAllV03()
        {
            BuildV03Scene();
            BuildV03ObjectScene();
            BuildDiagnosticsScene();
            EditorSceneManager.OpenScene(V03ScenePath, OpenSceneMode.Single);
            return "Built " + V03ScenePath + ", " + V03ObjectScenePath + ", " + DiagnosticsScenePath;
        }

        internal static Mats EnsureMaterials()
        {
            GraffitiAssetBuilder.EnsureFolders();
            var debug = Shader.Find("Graffiti/DebugUnlit");
            var a = GraffitiAssetBuilder.EnsureAll();
            return new Mats
            {
                line = GraffitiV02Builder.Material("M_TrackingLine", debug, Color.white),
                debug = GraffitiV02Builder.Material("M_TrackingVoxel", debug, new Color(1f, 1f, 1f, 0.4f)),
                body = GraffitiV02Builder.Material("M_DiagControllerBody", Shader.Find("Universal Render Pipeline/Lit"), new Color(0.12f, 0.12f, 0.13f)),
                bulb = GraffitiV02Builder.Material("M_TrackingIndicator", debug, Color.white),
                wall = a.wall,
                pillar = a.pillar
            };
        }

        // ---------------------------------------------------------------------------------------------
        // Shared V0.3 rig
        // ---------------------------------------------------------------------------------------------

        internal struct Rig
        {
            public TrackingSpace space;
            public TrackedController tracked;
            public PSMove6DoFInputProvider provider;
            public TrackingDiagnostics diagnostics;
            public SprayRayVisualizer ray;
            public TrackingConfigBinder binder;
        }

        internal static Rig AddTrackingRig(Mats m, Transform parent, PSMoveConnectionManager connection, GraffitiManager manager, Vector3 origin, SprayController spray)
        {
            var r = new Rig();
            var spaceGo = new GameObject("TrackingSpace");
            spaceGo.transform.SetParent(parent, false);
            spaceGo.transform.position = origin;
            r.space = spaceGo.AddComponent<TrackingSpace>();
            Axes(spaceGo.transform, "TrackingOriginAxes", 0.3f, m.line);

            var trackedGo = new GameObject("TrackedController");
            trackedGo.transform.SetParent(spaceGo.transform, false);
            r.tracked = trackedGo.AddComponent<TrackedController>();
            r.tracked.lineMaterial = m.line;
            r.tracked.bodyMaterial = m.body;
            r.tracked.indicatorMaterial = m.bulb;

            r.provider = connection.gameObject.AddComponent<PSMove6DoFInputProvider>();
            r.provider.connection = connection;
            r.provider.trackingSpace = r.space;
            r.provider.manager = manager;
            r.provider.trackedController = r.tracked;

            var diagGo = new GameObject("TrackingDiagnostics");
            diagGo.transform.SetParent(parent, false);
            r.diagnostics = diagGo.AddComponent<TrackingDiagnostics>();
            r.diagnostics.provider = r.provider;
            r.diagnostics.connection = connection;
            r.diagnostics.lineMaterial = m.line;
            r.diagnostics.voxelMaterial = m.debug;

            var rayGo = new GameObject("SprayRayVisualizer");
            rayGo.transform.SetParent(parent, false);
            r.ray = rayGo.AddComponent<SprayRayVisualizer>();
            r.ray.provider = r.provider;
            r.ray.lineMaterial = m.line;
            r.ray.markerMaterial = m.bulb;
            r.ray.sprayController = spray;
            if (spray != null) r.ray.raycastLayers = spray.raycaster.blockingLayers | spray.raycaster.paintableLayers;

            r.binder = connection.gameObject.AddComponent<TrackingConfigBinder>();
            r.binder.trackingSpace = r.space;
            r.binder.connection = connection;
            r.binder.provider = r.provider;
            r.binder.sprayController = spray;

            connection.requestPosition = true;
            connection.requestPhysics = true;
            return r;
        }

        internal static TrackingSettingsPanel AddTrackingPanel(GameObject canvas, GraffitiManager manager, SprayInputRouter router, PSMoveConnectionManager connection, Rig r, SprayController spray)
        {
            foreach (var old in canvas.GetComponents<TrackingSettingsPanel>()) Object.DestroyImmediate(old);
            var p = canvas.AddComponent<TrackingSettingsPanel>();
            p.manager = manager;
            p.router = router;
            p.connection = connection;
            p.provider = r.provider;
            p.trackingSpace = r.space;
            p.diagnostics = r.diagnostics;
            p.rayVisualizer = r.ray;
            p.trackedController = r.tracked;
            p.sprayController = spray;
            p.configBinder = r.binder;
            p.showModeButtons = router != null;
            return p;
        }

        static void AddSequence(GraffitiManager manager, SprayController controller, SprayInputRouter router, PSMoveConnectionManager connection, PSMoveInputProvider p3, Rig r)
        {
            var seq = manager.gameObject.AddComponent<SixDoFDiagnosticSequence>();
            seq.manager = manager;
            seq.controller = controller;
            seq.router = router;
            seq.connection = connection;
            seq.provider = r.provider;
            seq.provider3DoF = p3;
            seq.trackingSpace = r.space;
            seq.v01Sequence = manager.GetComponent<GraffitiDiagnosticSequence>();
        }

        // ---------------------------------------------------------------------------------------------
        // Graffiti_V03 (from Graffiti_V02)
        // ---------------------------------------------------------------------------------------------

        public static void BuildV03Scene()
        {
            var m = EnsureMaterials();
            if (!File.Exists(GraffitiV02Builder.V02ScenePath)) GraffitiV02Builder.BuildV02Scene();
            var src = EditorSceneManager.OpenScene(GraffitiV02Builder.V02ScenePath, OpenSceneMode.Single);
            EditorSceneManager.SaveScene(src, V03ScenePath, true);
            var scene = EditorSceneManager.OpenScene(V03ScenePath, OpenSceneMode.Single);

            var manager = Object.FindAnyObjectByType<GraffitiManager>();
            var controller = Object.FindAnyObjectByType<SprayController>();
            var connection = Object.FindAnyObjectByType<PSMoveConnectionManager>();
            var p3 = Object.FindAnyObjectByType<PSMoveInputProvider>();
            var router = Object.FindAnyObjectByType<SprayInputRouter>();
            var ui = Object.FindAnyObjectByType<GraffitiUIController>();
            manager.wallSceneName = "Graffiti_V03";
            manager.objectSceneName = "Graffiti_3D_V03";

            var root = new GameObject("Tracking V0.3");
            var rig = AddTrackingRig(m, root.transform, connection, manager, new Vector3(0f, 0f, -2f), controller);
            router.psMove6DoF = rig.provider;
            router.mode = SprayInputMode.PSMove6DoF;
            rig.binder.router = router;
            var led = connection.GetComponent<PSMoveLedController>();
            if (led == null)
            {
                led = connection.gameObject.AddComponent<PSMoveLedController>();
                led.connection = connection;
                led.manager = manager;
                led.threeDoF = p3;
            }
            led.sixDoF = rig.provider;
            var panel = AddTrackingPanel(ui.gameObject, manager, router, connection, rig, controller);
            panel.ledController = led;
            AddSequence(manager, controller, router, connection, p3, rig);

            Save(scene, V03ScenePath);
        }

        // ---------------------------------------------------------------------------------------------
        // Graffiti_3D_V03 (from Graffiti_3D_V01, which has no PS Move rig yet)
        // ---------------------------------------------------------------------------------------------

        public static void BuildV03ObjectScene()
        {
            var m = EnsureMaterials();
            GraffitiV02Builder.EnsurePluginImportSettings();
            if (!File.Exists(GraffitiSceneBuilder.ObjectScenePath)) GraffitiSceneBuilder.BuildObjectScene();
            var src = EditorSceneManager.OpenScene(GraffitiSceneBuilder.ObjectScenePath, OpenSceneMode.Single);
            EditorSceneManager.SaveScene(src, V03ObjectScenePath, true);
            var scene = EditorSceneManager.OpenScene(V03ObjectScenePath, OpenSceneMode.Single);

            var manager = Object.FindAnyObjectByType<GraffitiManager>();
            var controller = Object.FindAnyObjectByType<SprayController>();
            var mouse = Object.FindAnyObjectByType<MouseSprayInputProvider>();
            var ui = Object.FindAnyObjectByType<GraffitiUIController>();
            var cam = controller.aimCamera;
            manager.wallSceneName = "Graffiti_V03";
            manager.objectSceneName = "Graffiti_3D_V03";

            var rigGo = new GameObject("PS Move Input");
            rigGo.transform.SetParent(manager.transform, false);
            var connection = rigGo.AddComponent<PSMoveConnectionManager>();
            var p3 = rigGo.AddComponent<PSMoveInputProvider>();
            p3.connection = connection;
            p3.manager = manager;
            p3.aimCamera = cam;
            var router = rigGo.AddComponent<SprayInputRouter>();
            router.controller = controller;
            router.mouse = mouse;
            router.psMove = p3;
            router.connection = connection;

            var root = new GameObject("Tracking V0.3");
            var rig = AddTrackingRig(m, root.transform, connection, manager, new Vector3(0f, 0f, -2.5f), controller);
            router.psMove6DoF = rig.provider;
            router.mode = SprayInputMode.PSMove6DoF;
            rig.binder.router = router;

            var led = rigGo.AddComponent<PSMoveLedController>();
            led.connection = connection;
            led.manager = manager;
            led.threeDoF = p3;
            led.sixDoF = rig.provider;

            var panel = ui.gameObject.AddComponent<PSMoveDiagnosticsPanel>();
            panel.manager = manager;
            panel.controller = controller;
            panel.router = router;
            panel.connection = connection;
            panel.provider = p3;
            panel.startExpanded = false;
            var tracking = AddTrackingPanel(ui.gameObject, manager, router, connection, rig, controller);
            tracking.ledController = led;
            AddSequence(manager, controller, router, connection, p3, rig);

            Save(scene, V03ObjectScenePath);
        }

        // ---------------------------------------------------------------------------------------------
        // PSMove_6DoF_Diagnostics_V03
        // ---------------------------------------------------------------------------------------------

        public static void BuildDiagnosticsScene()
        {
            var m = EnsureMaterials();
            GraffitiV02Builder.EnsurePluginImportSettings();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.4f, 0.4f, 0.43f);

            var camGo = new GameObject("Diagnostic Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 45f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.035f, 0.035f, 0.045f);
            cam.nearClipPlane = 0.03f;
            camGo.AddComponent<AudioListener>();
            var orbit = camGo.AddComponent<OrbitCameraController>();
            orbit.target = new Vector3(0f, 1.1f, -0.9f);
            orbit.distance = 4.8f;
            orbit.yaw = 35f;
            orbit.pitch = 20f;
            orbit.distanceLimits = new Vector2(0.8f, 15f);
            camGo.transform.position = new Vector3(-2.5f, 2.8f, -4.5f);
            camGo.transform.LookAt(orbit.target);

            var light = new GameObject("Key Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(45f, 30f, 0f);

            var env = new GameObject("Environment").transform;
            Grid(env, m.line);
            var origin = new GameObject("WorldOrigin").transform;
            origin.SetParent(env, false);
            Axes(origin, "WorldOriginAxes", 0.5f, m.line);

            // Reference wall (flat, 3 m x 2 m, faces -Z) and curved test surface (pillar).
            var wall = GameObject.CreatePrimitive(PrimitiveType.Quad);
            wall.name = "Reference Wall";
            wall.transform.SetParent(env, false);
            wall.transform.position = new Vector3(0f, 1.3f, 0f);
            wall.transform.localScale = new Vector3(3f, 2f, 1f);
            Object.DestroyImmediate(wall.GetComponent<Collider>());
            wall.AddComponent<MeshCollider>();
            wall.GetComponent<Renderer>().sharedMaterial = m.wall;
            var pillar = new GameObject("Curved Test Surface");
            pillar.transform.SetParent(env, false);
            pillar.transform.position = new Vector3(2.2f, 0f, -0.6f);
            var pillarMesh = AssetDatabase.LoadAssetAtPath<Mesh>(GraffitiAssetBuilder.Root + "/Prefabs/Meshes/Mesh_GraffitiPillar.asset");
            pillar.AddComponent<MeshFilter>().sharedMesh = pillarMesh;
            pillar.AddComponent<MeshRenderer>().sharedMaterial = m.pillar;
            pillar.AddComponent<MeshCollider>().sharedMesh = pillarMesh;

            var sys = new GameObject("PS Move 6DoF");
            var connection = sys.AddComponent<PSMoveConnectionManager>();
            var rig = AddTrackingRig(m, sys.transform, connection, null, new Vector3(0f, 0f, -2f), null);
            rig.ray.raycastLayers = 1 << 0;

            var canvasGo = new GameObject("Diagnostics UI");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();
            var psPanel = canvasGo.AddComponent<PSMoveDiagnosticsPanel>();
            psPanel.connection = connection;
            psPanel.showInputModes = false;
            psPanel.startExpanded = false;
            var p3 = sys.AddComponent<PSMoveInputProvider>();
            p3.connection = connection;
            p3.aimCamera = cam;
            p3.handleButtons = false;
            psPanel.provider = p3;
            AddTrackingPanel(canvasGo, null, null, connection, rig, null);
            Instructions(canvasGo.transform);

            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();

            Save(scene, DiagnosticsScenePath);
        }

        static void Instructions(Transform canvas)
        {
            var bg = new GameObject("Instructions", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(canvas, false);
            var rt = bg.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
            rt.anchoredPosition = new Vector2(16, -16);
            rt.sizeDelta = new Vector2(600, 250);
            bg.GetComponent<Image>().color = new Color(0.06f, 0.06f, 0.07f, 0.88f);
            var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(bg.transform, false);
            var trt = textGo.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(14, 10);
            trt.offsetMax = new Vector2(-14, -10);
            var t = textGo.GetComponent<Text>();
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = 14;
            t.color = new Color(0.92f, 0.92f, 0.92f);
            t.supportRichText = true;
            t.text =
                "<b><color=#ff008c>PS MOVE 6DoF DIAGNOSTICS V0.3</color></b>  (optical position + orientation)\n\n" +
                "Big axes = world origin.  Small axes = tracking origin (PSMoveService calibration mat).\n" +
                "Grey controller = filtered pose, white ghost = raw pose, small sphere = nozzle.\n" +
                "Yellow line = spray ray to the hit, blue = surface normal; distance / incidence in the panel.\n\n" +
                "1. Move LEFT/RIGHT without rotating: controller and hit move sideways, ray stays parallel.\n" +
                "2. Move FORWARD/BACK: distance changes, hit stays put.  3. Move UP/DOWN.\n" +
                "4. Rotate only: ray swings, controller position stays.  5. Cover the bulb: state TrackingLost (red).\n" +
                "Right-drag orbit, Ctrl+wheel zoom, middle-drag pan.  F4 PS Move panel, F6 tracking panel.";
        }

        internal static void Grid(Transform parent, Material mat)
        {
            var g = new GameObject("GroundGrid").transform;
            g.SetParent(parent, false);
            for (int i = -10; i <= 10; i++)
            {
                float v = i * 0.5f;
                Color c = i == 0 ? new Color(1f, 1f, 1f, 0.35f) : new Color(1f, 1f, 1f, 0.12f);
                Line(g, new Vector3(v, 0f, -5f), new Vector3(v, 0f, 5f), c, 0.006f, mat);
                Line(g, new Vector3(-5f, 0f, v), new Vector3(5f, 0f, v), c, 0.006f, mat);
            }
        }

        internal static void Axes(Transform parent, string name, float length, Material mat)
        {
            var a = new GameObject(name).transform;
            a.SetParent(parent, false);
            Line(a, Vector3.zero, Vector3.right * length, Color.red, length * 0.03f, mat);
            Line(a, Vector3.zero, Vector3.up * length, Color.green, length * 0.03f, mat);
            Line(a, Vector3.zero, Vector3.forward * length, new Color(0.25f, 0.5f, 1f), length * 0.03f, mat);
        }

        internal static void Line(Transform parent, Vector3 a, Vector3 b, Color c, float width, Material mat)
        {
            var go = new GameObject("Line");
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.positionCount = 2;
            lr.SetPosition(0, a);
            lr.SetPosition(1, b);
            lr.startWidth = lr.endWidth = width;
            lr.startColor = lr.endColor = c;
            lr.sharedMaterial = mat;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        internal static void Save(Scene scene, string path)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, path);
            GraffitiV02Builder.AddToBuildSettings(path);
            Debug.Log("[Graffiti] Saved " + path);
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

            sb.AppendLine("[Graffiti] Tracking setup validation (V0.3) — " + System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("ABI (V0.3 additions)");
            Size<PSMoveNative.PSMPhysicsData>(PSMoveNative.SizeOfPhysicsData, Ok, Fail);
            Size<PSMoveNative.PSMTrackerList>(PSMoveNative.SizeOfTrackerList, Ok, Fail);
            Size<PSMoveNative.PSMVector3f>(12, Ok, Fail);
            Size<PaintStamp>(PaintStamp.Stride, Ok, Fail);
            if (Marshal.OffsetOf<PSMoveNative.PSMTrackerList>("count").ToInt32() == 2336) Ok("offsetof(PSMTrackerList.count) = 2336");
            else Fail("PSMTrackerList.count offset wrong");

            sb.AppendLine("Hardware / service (read-only checks)");
            var procs = System.Diagnostics.Process.GetProcessesByName("PSMoveService");
            if (procs.Length > 0) Ok("PSMoveService running"); else Warn("PSMoveService not running");
            Warn("Optical tracker count is read live by the runtime (Tracking panel: 'trackers (API)'); the editor does not open a second client.");

            sb.AppendLine("Scenes");
            ValidateScene(V03ScenePath, true, Ok, Warn, Fail);
            ValidateScene(V03ObjectScenePath, true, Ok, Warn, Fail);
            ValidateScene(DiagnosticsScenePath, false, Ok, Warn, Fail);
            foreach (var p in new[] { GraffitiSceneBuilder.WallScenePath, GraffitiSceneBuilder.ObjectScenePath, GraffitiV02Builder.V02ScenePath, GraffitiV02Builder.DiagnosticsScenePath })
            {
                if (File.Exists(p)) Ok("earlier scene preserved: " + Path.GetFileName(p));
                else Fail("earlier scene missing: " + p);
            }

            sb.AppendLine($"Result: {err} error(s), {warn} warning(s)");
            errors = err;
            File.WriteAllText(GraffitiAssetBuilder.Root + "/Documentation/TrackingValidationReport.txt", sb.ToString());
            AssetDatabase.ImportAsset(GraffitiAssetBuilder.Root + "/Documentation/TrackingValidationReport.txt");
            return sb.ToString();
        }

        static void Size<T>(int expected, System.Action<string> ok, System.Action<string> fail) where T : struct
        {
            int s = Marshal.SizeOf<T>();
            if (s == expected) ok($"sizeof({typeof(T).Name}) = {s}");
            else fail($"sizeof({typeof(T).Name}) = {s}, expected {expected}");
        }

        static void ValidateScene(string path, bool painting, System.Action<string> ok, System.Action<string> warn, System.Action<string> fail)
        {
            string n = Path.GetFileNameWithoutExtension(path);
            if (!File.Exists(path))
            {
                fail(path + " missing");
                return;
            }
            if (!EditorBuildSettings.scenes.Any(s => s.path == path)) fail(n + " not in Build Settings");
            var scene = SceneManager.GetSceneByPath(path);
            bool opened = false;
            if (!scene.isLoaded)
            {
                if (Application.isPlaying)
                {
                    ok(n + ": exists (not inspected in Play Mode)");
                    return;
                }
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                opened = true;
            }
            var roots = scene.GetRootGameObjects();
            T[] All<T>() where T : Component => roots.SelectMany(r => r.GetComponentsInChildren<T>(true)).ToArray();

            var spaces = All<TrackingSpace>();
            var provs = All<PSMove6DoFInputProvider>();
            var conns = All<PSMoveConnectionManager>();
            if (spaces.Length != 1) fail($"{n}: expected one TrackingSpace, found {spaces.Length}");
            else
            {
                var s = spaces[0];
                if (Mathf.Abs(s.unitScale - 0.01f) > 1e-6f) warn($"{n}: unit scale {s.unitScale} (CAPI positions are cm -> 0.01)");
                if (!s.IsRigid) fail($"{n}: TrackingSpace transform is scaled (must be rigid)");
                else ok($"{n}: TrackingSpace rigid, origin {s.OriginPosition}, unit scale {s.unitScale}, {s.axisConvention}");
            }
            if (provs.Length != 1 || provs[0].connection == null || provs[0].trackingSpace == null || provs[0].trackedController == null)
                fail($"{n}: PSMove6DoFInputProvider missing or unwired");
            else ok($"{n}: 6DoF provider wired (nozzle offset {provs[0].nozzle.localOffset * 100f} cm)");
            if (conns.Length != 1 || !conns[0].requestPosition) fail($"{n}: connection manager must request position data");
            else ok($"{n}: connection requests position{(conns[0].requestPhysics ? " + physics" : "")}");
            if (All<TrackingDiagnostics>().Length != 1 || All<SprayRayVisualizer>().Length != 1) fail($"{n}: tracking diagnostics / ray visualizer missing");
            var panels = All<TrackingSettingsPanel>();
            if (panels.Length != 1 || panels[0].provider == null || panels[0].trackingSpace == null) fail($"{n}: tracking panel missing or unwired");
            else ok($"{n}: tracking panel wired");
            if (All<TrackingConfigBinder>().Length != 1) fail($"{n}: config binder missing");

            if (painting)
            {
                var routers = All<SprayInputRouter>();
                if (routers.Length != 1 || routers[0].psMove6DoF == null || routers[0].mouse == null || routers[0].psMove == null)
                    fail($"{n}: router missing 6DoF / 3DoF / mouse providers");
                else ok($"{n}: router Mouse / 3DoF / Auto / 6DoF (default {routers[0].mode})");
                if (All<SixDoFDiagnosticSequence>().Length != 1) fail($"{n}: 6DoF diagnostic sequence missing");
                var leds = All<PSMoveLedController>();
                if (leds.Length != 1 || leds[0].connection == null || leds[0].threeDoF == null || leds[0].sixDoF == null) fail($"{n}: PS Move LED controller missing or unwired");
                else ok($"{n}: PS Move light follows paint colour");
                if (provs.Length == 1)
                {
                    var b = provs[0].buttons.bindings;
                    bool clearIsHold = b.Any(x => x.action == PSMoveAction.ClearCanvas && x.holdSeconds >= 0.5f);
                    bool mode = b.Any(x => x.action == PSMoveAction.CycleInputMode);
                    bool preset = b.Any(x => x.action == PSMoveAction.NextPreset);
                    if (clearIsHold && mode && preset) ok($"{n}: buttons: clear (hold), change mode, next preset");
                    else fail($"{n}: controller bindings missing clear-hold / mode / preset");
                }
                if (All<GraffitiManager>().Length != 1 || All<PaintableSurface>().Length == 0) fail($"{n}: paint engine / surfaces missing");
                else ok($"{n}: V0.1 paint engine and {All<PaintableSurface>().Length} paintable surface(s)");
            }
            else
            {
                if (All<GraffitiManager>().Length != 0) fail($"{n}: diagnostics scene should not run the paint engine");
                if (All<OrbitCameraController>().Length != 1) fail($"{n}: orbit diagnostic camera missing");
                if (!roots.Any(r => r.name == "Environment")) fail($"{n}: environment (grid, origin, wall, curved surface) missing");
                else ok($"{n}: grid, origins, reference wall, curved surface, orbit camera");
            }
            if (All<EventSystem>().Length != 1) fail($"{n}: expected one EventSystem");
            int missing = roots.Sum(r => r.GetComponentsInChildren<Transform>(true).Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject)));
            if (missing > 0) fail($"{n}: {missing} missing script(s)");
            if (opened) EditorSceneManager.CloseScene(scene, true);
        }
    }
}
