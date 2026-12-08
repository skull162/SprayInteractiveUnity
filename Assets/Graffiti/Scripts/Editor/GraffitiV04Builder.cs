using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Graffiti.Calibration;
using Graffiti.PSMove;
using Graffiti.Tracking;

namespace Graffiti.Editor
{
    /// <summary>
    /// V0.4 automation: Graffiti_V04 (from Graffiti_V03) and Calibration_Diagnostics_V04, calibration test runner,
    /// profile validation and defaults reset. Idempotent: V0.4 scenes are regenerated from their sources each time,
    /// earlier scenes and unrelated assets are never modified.
    /// </summary>
    [InitializeOnLoad]
    public static class GraffitiV04Builder
    {
        public const string V04ScenePath = GraffitiAssetBuilder.Root + "/Scenes/Graffiti_V04.unity";
        public const string DiagnosticsScenePath = GraffitiAssetBuilder.Root + "/Scenes/Calibration_Diagnostics_V04.unity";
        const string RunTestsKey = "Graffiti.RunCalibrationTests";

        static GraffitiV04Builder()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("Tools/Graffiti/Build V0.4 Scene", priority = 30)]
        public static void BuildV04Menu()
        {
            if (Confirm()) BuildV04Scene();
        }

        [MenuItem("Tools/Graffiti/Build Calibration Diagnostics", priority = 31)]
        public static void BuildDiagnosticsMenu()
        {
            if (Confirm()) BuildDiagnosticsScene();
        }

        [MenuItem("Tools/Graffiti/Run Calibration Tests", priority = 45)]
        public static void RunTestsMenu()
        {
            if (Application.isPlaying)
            {
                var seq = Object.FindAnyObjectByType<CalibrationDiagnosticSequence>();
                if (seq != null) seq.Run();
                else Debug.LogWarning("[Graffiti] The open scene has no CalibrationDiagnosticSequence (use Graffiti_V04 or Calibration_Diagnostics_V04).");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var active = SceneManager.GetActiveScene().path;
            if (active != V04ScenePath && active != DiagnosticsScenePath) EditorSceneManager.OpenScene(V04ScenePath, OpenSceneMode.Single);
            SessionState.SetBool(RunTestsKey, true);
            EditorApplication.EnterPlaymode();
        }

        [MenuItem("Tools/Graffiti/Validate Calibration Profiles", priority = 46)]
        public static void ValidateMenu()
        {
            string r = Validate(out int errors);
            if (errors > 0) Debug.LogError(r);
            else Debug.Log(r);
        }

        [MenuItem("Tools/Graffiti/Reset Calibration Defaults", priority = 47)]
        public static void ResetDefaultsMenu()
        {
            Debug.Log("[Graffiti] " + ResetDefaults());
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(RunTestsKey, false)) return;
            SessionState.SetBool(RunTestsKey, false);
            EditorApplication.delayCall += () =>
            {
                var seq = Object.FindAnyObjectByType<CalibrationDiagnosticSequence>();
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

        public static string BuildAllV04()
        {
            BuildV04Scene();
            BuildDiagnosticsScene();
            EditorSceneManager.OpenScene(V04ScenePath, OpenSceneMode.Single);
            return "Built " + V04ScenePath + " and " + DiagnosticsScenePath;
        }

        // ---------------------------------------------------------------------------------------------
        // Shared calibration rig
        // ---------------------------------------------------------------------------------------------

        struct CalRig
        {
            public CalibrationManager manager;
            public CalibrationWizard wizard;
            public CalibrationProfileManager profiles;
            public DisplayConfigurationManager display;
            public CalibrationTargetRenderer targets;
            public CanvasCoverageDiagnostics coverage;
            public CalibrationDiagnosticSequence sequence;
        }

        static Material CellMaterial()
        {
            return GraffitiV02Builder.Material("M_CoverageCell", Shader.Find("Graffiti/DebugUnlit"), new Color(1f, 1f, 1f, 0.4f));
        }

        static CalRig AddCalibrationRig(GraffitiV03Builder.Mats m, PhysicalCanvasDefinition canvas, TrackingSpace space, PSMove6DoFInputProvider provider,
                                         PSMoveConnectionManager connection, SprayController spray, SprayInputRouter router, GraffitiManager gm, Camera cam)
        {
            var r = new CalRig();
            var go = new GameObject("Calibration V0.4");
            r.manager = go.AddComponent<CalibrationManager>();
            var solver = go.AddComponent<CalibrationSolver>();
            r.wizard = go.AddComponent<CalibrationWizard>();
            r.profiles = go.AddComponent<CalibrationProfileManager>();
            r.display = go.AddComponent<DisplayConfigurationManager>();
            r.targets = go.AddComponent<CalibrationTargetRenderer>();
            r.coverage = go.AddComponent<CanvasCoverageDiagnostics>();
            r.sequence = go.AddComponent<CalibrationDiagnosticSequence>();

            r.manager.canvas = canvas;
            r.manager.trackingSpace = space;
            r.manager.provider = provider;
            r.manager.connection = connection;
            r.manager.sprayController = spray;
            r.manager.router = router;
            r.manager.display = r.display;
            r.manager.solver = solver;

            r.wizard.calibration = r.manager;
            r.wizard.profiles = r.profiles;
            r.wizard.display = r.display;
            r.profiles.calibration = r.manager;

            r.display.canvas = canvas;
            r.display.outputCamera = cam;
            r.display.sprayController = spray;
            r.display.manager = gm;

            r.targets.wizard = r.wizard;
            r.targets.calibration = r.manager;
            r.targets.manager = gm;
            r.targets.lineMaterial = m.line;

            r.coverage.calibration = r.manager;
            r.coverage.manager = gm;
            r.coverage.cellMaterial = CellMaterial();

            r.sequence.calibration = r.manager;
            r.sequence.wizard = r.wizard;
            r.sequence.display = r.display;
            r.sequence.manager = gm;
            return r;
        }

        static CalibrationOperatorPanel AddOperatorPanel(GameObject uiCanvas, CalRig r, SprayRayVisualizer ray, GraffitiManager gm, Vector2 position)
        {
            foreach (var old in uiCanvas.GetComponents<CalibrationOperatorPanel>()) Object.DestroyImmediate(old);
            var p = uiCanvas.AddComponent<CalibrationOperatorPanel>();
            p.calibration = r.manager;
            p.wizard = r.wizard;
            p.profiles = r.profiles;
            p.display = r.display;
            p.coverage = r.coverage;
            p.targets = r.targets;
            p.rayVisualizer = ray;
            p.manager = gm;
            p.position = position;
            return p;
        }

        // ---------------------------------------------------------------------------------------------
        // Graffiti_V04 (from Graffiti_V03)
        // ---------------------------------------------------------------------------------------------

        public static void BuildV04Scene()
        {
            var m = GraffitiV03Builder.EnsureMaterials();
            if (!File.Exists(GraffitiV03Builder.V03ScenePath)) GraffitiV03Builder.BuildV03Scene();
            var src = EditorSceneManager.OpenScene(GraffitiV03Builder.V03ScenePath, OpenSceneMode.Single);
            EditorSceneManager.SaveScene(src, V04ScenePath, true);
            var scene = EditorSceneManager.OpenScene(V04ScenePath, OpenSceneMode.Single);

            var gm = Object.FindAnyObjectByType<GraffitiManager>();
            var spray = Object.FindAnyObjectByType<SprayController>();
            var connection = Object.FindAnyObjectByType<PSMoveConnectionManager>();
            var provider = Object.FindAnyObjectByType<PSMove6DoFInputProvider>();
            var router = Object.FindAnyObjectByType<SprayInputRouter>();
            var space = Object.FindAnyObjectByType<TrackingSpace>();
            var ray = Object.FindAnyObjectByType<SprayRayVisualizer>();
            var ui = Object.FindAnyObjectByType<GraffitiUIController>();
            gm.wallSceneName = "Graffiti_V04";
            gm.objectSceneName = "Graffiti_3D_V03";

            var wall = Object.FindObjectsByType<PaintableSurface>(FindObjectsInactive.Include).First(s => s.name == "Graffiti Wall");
            var wallRenderer = wall.GetComponent<MeshRenderer>();
            if (wallRenderer != null)
            {
                var blackWall = AssetDatabase.LoadAssetAtPath<Material>(GraffitiAssetBuilder.Root + "/Materials/M_GraffitiWall_Black.mat");
                if (blackWall != null) wallRenderer.sharedMaterial = blackWall;
            }
            var frame = GameObject.Find("Wall Frame");
            // Wall mesh: 8 x 4.5 m, pivot at the bottom centre, visible face towards -Z.
            var canvasGo = new GameObject("Physical Canvas");
            canvasGo.transform.SetPositionAndRotation(wall.transform.position + wall.transform.up * 2.25f, wall.transform.rotation);
            var canvas = canvasGo.AddComponent<PhysicalCanvasDefinition>();
            canvas.preset = CanvasPreset.ProjectionWall8m;
            canvas.widthMeters = 8f;
            canvas.heightMeters = 4.5f;
            canvas.displayResolution = new Vector2Int(1920, 1080);
            canvas.maxEffectiveSprayDistance = spray.physicalSpray.maxDistance;
            canvas.surface = wall;
            canvas.frame = frame != null ? frame.transform : null;
            wall.transform.SetParent(canvasGo.transform, true);
            wall.transform.localPosition = new Vector3(0f, -2.25f, 0f);
            spray.physicalCanvas = canvas;

            var cal = AddCalibrationRig(m, canvas, space, provider, connection, spray, router, gm, spray.aimCamera);
            cal.display.outputMode = CanvasOutputMode.CanvasFit;
            AddOperatorPanel(ui.gameObject, cal, ray, gm, new Vector2(-420f, -16f));

            GraffitiV03Builder.Save(scene, V04ScenePath);
        }

        // ---------------------------------------------------------------------------------------------
        // Calibration_Diagnostics_V04
        // ---------------------------------------------------------------------------------------------

        public static void BuildDiagnosticsScene()
        {
            var m = GraffitiV03Builder.EnsureMaterials();
            GraffitiV02Builder.EnsurePluginImportSettings();
            var a = GraffitiAssetBuilder.EnsureAll();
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
            orbit.target = new Vector3(0f, 1.2f, -1f);
            orbit.distance = 6f;
            orbit.yaw = 38f;
            orbit.pitch = 18f;
            orbit.distanceLimits = new Vector2(0.8f, 20f);
            camGo.transform.position = new Vector3(-3f, 3f, -5.5f);
            camGo.transform.LookAt(orbit.target);

            var light = new GameObject("Key Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(45f, 30f, 0f);

            var env = new GameObject("Environment").transform;
            GraffitiV03Builder.Grid(env, m.line);
            var origin = new GameObject("WorldOrigin").transform;
            origin.SetParent(env, false);
            GraffitiV03Builder.Axes(origin, "WorldOriginAxes", 0.5f, m.line);

            // Physical canvas: 4 x 2.25 m LED wall, centre 1.4 m high, visible face towards -Z.
            var canvasGo = new GameObject("Physical Canvas");
            canvasGo.transform.SetParent(env, false);
            canvasGo.transform.position = new Vector3(0f, 1.4f, 0f);
            var canvas = canvasGo.AddComponent<PhysicalCanvasDefinition>();
            canvas.preset = CanvasPreset.LedWall4m;
            canvas.widthMeters = 4f;
            canvas.heightMeters = 2.25f;
            canvas.displayResolution = new Vector2Int(3840, 2160);
            GraffitiV03Builder.Axes(canvasGo.transform, "CanvasAxes", 0.6f, m.line);
            var surfGo = new GameObject("Canvas Surface");
            surfGo.transform.SetParent(canvasGo.transform, false);
            surfGo.transform.localPosition = new Vector3(0f, -1.125f, 0f);
            surfGo.AddComponent<MeshFilter>().sharedMesh = a.wallMesh;
            surfGo.AddComponent<MeshRenderer>().sharedMaterial = m.wall;
            surfGo.AddComponent<MeshCollider>().sharedMesh = a.wallMesh;
            canvas.surface = surfGo.AddComponent<PaintableSurface>();
            // Edit-time preview at the real size (runtime rebuilds the same mesh from the canvas dimensions).
            surfGo.transform.localScale = new Vector3(0.5f, 0.5f, 1f);

            var sys = new GameObject("PS Move 6DoF");
            var connection = sys.AddComponent<PSMoveConnectionManager>();
            var rig = GraffitiV03Builder.AddTrackingRig(m, sys.transform, connection, null, new Vector3(0f, 0f, -2f), null);
            rig.ray.raycastLayers = 1 << 0;

            var canvasUi = new GameObject("Diagnostics UI");
            var uic = canvasUi.AddComponent<Canvas>();
            uic.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasUi.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            canvasUi.AddComponent<GraphicRaycaster>();
            var tracking = GraffitiV03Builder.AddTrackingPanel(canvasUi, null, null, connection, rig, null);
            tracking.showModeButtons = false;

            var cal = AddCalibrationRig(m, canvas, rig.space, rig.provider, connection, null, null, null, cam);
            cal.display.outputMode = CanvasOutputMode.SceneCamera;
            cal.targets.show3DDiagnostics = true;
            cal.targets.showPreviewGrid = true;
            cal.coverage.showHeatmap = true;
            cal.profiles.autoLoadLastProfile = false;
            AddOperatorPanel(canvasUi, cal, rig.ray, null, new Vector2(-16f, -16f));
            Instructions(canvasUi.transform);

            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();

            GraffitiV03Builder.Save(scene, DiagnosticsScenePath);
        }

        static void Instructions(Transform canvas)
        {
            var bg = new GameObject("Instructions", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(canvas, false);
            var rt = bg.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
            rt.anchoredPosition = new Vector2(16, -16);
            rt.sizeDelta = new Vector2(620, 270);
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
                "<b><color=#ff008c>CALIBRATION DIAGNOSTICS V0.4</color></b>  (physical canvas registration)\n\n" +
                "Big axes = Unity world origin.  Small axes at the controller rig = tracking origin.\n" +
                "Axes at the canvas centre = canvas space (+X right, +Y up, +Z into the screen).\n" +
                "Red rings = targets (green once captured). Cyan crosses / lines = captured points / rays.\n" +
                "Turquoise frame = solved canvas. Magenta = residual / validation error vectors.\n" +
                "Grey controller = filtered pose, white ghost = raw pose, yellow line = spray ray.\n" +
                "Coloured cells = tracking coverage (green good, yellow unstable, red lost, grey untested).\n\n" +
                "F7 calibration panel (START CALIBRATION, QUICK CHECK, coverage), F6 tracking panel.\n" +
                "Right-drag orbit, Ctrl+wheel zoom, middle-drag pan.";
        }

        // ---------------------------------------------------------------------------------------------
        // Reset / validation
        // ---------------------------------------------------------------------------------------------

        public static string ResetDefaults()
        {
            var store = new CalibrationProfileStore();
            store.SetLastProfile("");
            var sb = new StringBuilder("Calibration defaults: last-profile auto-load cleared (saved profiles kept in " + store.directory + ")");
            foreach (var cal in Object.FindObjectsByType<CalibrationManager>(FindObjectsInactive.Include))
            {
                cal.calibrationTargets = CalibrationManager.DefaultCalibrationTargets(0.08f);
                cal.validationTargets = CalibrationManager.DefaultValidationTargets(0.08f);
                cal.capture = new CaptureSettings();
                cal.thresholds = new AccuracyThresholds();
                if (cal.solver != null) cal.solver.settings = new SolverSettings();
                if (!Application.isPlaying) EditorUtility.SetDirty(cal);
                sb.Append("; reset targets / capture / thresholds on ").Append(cal.gameObject.scene.name);
            }
            foreach (var d in Object.FindObjectsByType<DisplayConfigurationManager>(FindObjectsInactive.Include))
            {
                d.viewportRect = new Rect(0, 0, 1, 1);
                d.preserveAspect = true;
                if (Application.isPlaying) d.Apply();
                else EditorUtility.SetDirty(d);
            }
            if (!Application.isPlaying) EditorSceneManager.MarkAllScenesDirty();
            return sb.ToString();
        }

        public static string Validate(out int errors)
        {
            var sb = new StringBuilder();
            int err = 0, warn = 0;
            void Ok(string s) => sb.AppendLine("  OK    " + s);
            void Warn(string s) { warn++; sb.AppendLine("  WARN  " + s); }
            void Fail(string s) { err++; sb.AppendLine("  FAIL  " + s); }

            sb.AppendLine("[Graffiti] Calibration validation (V0.4) — " + System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("Profiles");
            var store = new CalibrationProfileStore();
            var names = store.List();
            if (names.Count == 0) Warn("no saved profiles in " + store.directory + " (create one with the wizard)");
            foreach (var n in names)
            {
                if (CalibrationProfileStore.TryLoadFile(store.PathFor(n), out var p, out string msg))
                {
                    string st = $"{n}: {p.canvasWidth:F3} x {p.canvasHeight:F3} m, {p.calibrationMethod}, {p.validationStatus}" + (p.simulated ? " (SIMULATED data)" : "");
                    if (p.validationStatus == "Passed") Ok(st);
                    else Warn(st);
                }
                else Fail(msg);
            }

            sb.AppendLine("Scenes");
            ValidateScene(V04ScenePath, true, Ok, Warn, Fail);
            ValidateScene(DiagnosticsScenePath, false, Ok, Warn, Fail);
            foreach (var p in new[] { GraffitiSceneBuilder.WallScenePath, GraffitiSceneBuilder.ObjectScenePath, GraffitiV02Builder.V02ScenePath,
                                      GraffitiV02Builder.DiagnosticsScenePath, GraffitiV03Builder.V03ScenePath, GraffitiV03Builder.V03ObjectScenePath, GraffitiV03Builder.DiagnosticsScenePath })
            {
                if (File.Exists(p)) Ok("earlier scene preserved: " + Path.GetFileName(p));
                else Fail("earlier scene missing: " + p);
            }
            sb.AppendLine($"Result: {err} error(s), {warn} warning(s)");
            errors = err;
            string path = GraffitiAssetBuilder.Root + "/Documentation/CalibrationValidationReport.txt";
            File.WriteAllText(path, sb.ToString());
            AssetDatabase.ImportAsset(path);
            return sb.ToString();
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

            var canvases = All<PhysicalCanvasDefinition>();
            if (canvases.Length != 1 || canvases[0].surface == null) fail($"{n}: expected one PhysicalCanvasDefinition with a surface");
            else
            {
                var c = canvases[0];
                if (c.transform.lossyScale != Vector3.one) fail($"{n}: canvas transform must be rigid (scale 1)");
                else ok($"{n}: canvas {c.widthMeters} x {c.heightMeters} m at {c.Center}, normal {c.SurfaceNormal}");
            }
            var cals = All<CalibrationManager>();
            if (cals.Length != 1) fail($"{n}: expected one CalibrationManager");
            else
            {
                var cm = cals[0];
                if (cm.canvas == null || cm.trackingSpace == null || cm.provider == null || cm.connection == null || cm.display == null || cm.solver == null)
                    fail($"{n}: CalibrationManager references missing");
                else ok($"{n}: CalibrationManager wired ({cm.calibrationTargets.Count} calibration / {cm.validationTargets.Count} validation targets)");
                if (painting && (cm.sprayController == null || cm.router == null)) fail($"{n}: CalibrationManager missing spray controller / router");
            }
            var wiz = All<CalibrationWizard>();
            if (wiz.Length != 1 || wiz[0].calibration == null || wiz[0].profiles == null || wiz[0].display == null) fail($"{n}: wizard missing or unwired");
            var prof = All<CalibrationProfileManager>();
            if (prof.Length != 1 || prof[0].calibration == null) fail($"{n}: profile manager missing or unwired");
            var disp = All<DisplayConfigurationManager>();
            if (disp.Length != 1 || disp[0].canvas == null || disp[0].outputCamera == null) fail($"{n}: display configuration missing or unwired");
            var tr = All<CalibrationTargetRenderer>();
            if (tr.Length != 1 || tr[0].wizard == null || tr[0].lineMaterial == null) fail($"{n}: target renderer missing or unwired");
            var cov = All<CanvasCoverageDiagnostics>();
            if (cov.Length != 1 || cov[0].calibration == null || cov[0].cellMaterial == null) fail($"{n}: coverage diagnostics missing or unwired");
            var panels = All<CalibrationOperatorPanel>();
            if (panels.Length != 1 || panels[0].calibration == null || panels[0].wizard == null || panels[0].profiles == null || panels[0].display == null || panels[0].coverage == null || panels[0].targets == null)
                fail($"{n}: operator panel missing or unwired");
            if (All<CalibrationDiagnosticSequence>().Length != 1) fail($"{n}: calibration diagnostic sequence missing");
            if (All<CalibrationSolver>().Length != 1) fail($"{n}: CalibrationSolver missing");
            if (wiz.Length == 1 && prof.Length == 1 && disp.Length == 1 && tr.Length == 1 && cov.Length == 1 && panels.Length == 1)
                ok($"{n}: wizard, solver, profiles, display, targets, coverage, operator panel wired");

            if (painting)
            {
                var spray = All<SprayController>();
                if (spray.Length != 1 || spray[0].physicalCanvas == null) fail($"{n}: SprayController not linked to the physical canvas");
                else ok($"{n}: spray controller uses the calibrated canvas (ray-plane check, bounds)");
                var routers = All<SprayInputRouter>();
                if (routers.Length != 1 || routers[0].mouse == null || routers[0].psMove == null || routers[0].psMove6DoF == null) fail($"{n}: router missing mouse / 3DoF / 6DoF");
                else ok($"{n}: mouse, PS Move 3DoF and 6DoF inputs preserved");
                if (All<GraffitiManager>().Length != 1 || All<PaintableSurface>().Length == 0) fail($"{n}: paint engine missing");
                if (All<SixDoFDiagnosticSequence>().Length != 1) warn($"{n}: V0.3 6DoF sequence missing");
            }
            else
            {
                if (All<GraffitiManager>().Length != 0) fail($"{n}: diagnostics scene should not run the paint engine");
                if (All<OrbitCameraController>().Length != 1) fail($"{n}: orbit camera missing");
                else ok($"{n}: orbit camera, world / tracking origins, canvas axes, controller, ray, heatmap");
            }
            if (All<EventSystem>().Length != 1) fail($"{n}: expected one EventSystem");
            int missing = roots.Sum(r => r.GetComponentsInChildren<Transform>(true).Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject)));
            if (missing > 0) fail($"{n}: {missing} missing script(s)");
            if (opened) EditorSceneManager.CloseScene(scene, true);
        }
    }
}
