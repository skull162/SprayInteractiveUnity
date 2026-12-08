using System.IO;
using System.Linq;
using System.Net.Sockets;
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

namespace Graffiti.Editor
{
    /// <summary>
    /// V0.2 automation: PS Move scene (derived from the V0.1 wall scene, which stays untouched),
    /// PS Move diagnostics scene, native plugin import settings and an integration validator.
    /// Safe to run repeatedly: the generated scenes are rebuilt, shared assets are reused.
    /// </summary>
    public static class GraffitiV02Builder
    {
        public const string V02ScenePath = GraffitiAssetBuilder.Root + "/Scenes/Graffiti_V02.unity";
        public const string DiagnosticsScenePath = GraffitiAssetBuilder.Root + "/Scenes/PSMove_Diagnostics_V02.unity";
        public const string PluginPath = GraffitiAssetBuilder.Root + "/Plugins/PSMove/x86_64/PSMoveClient_CAPI.dll";
        const string PSMoveRigName = "PS Move Input";

        [MenuItem("Tools/Graffiti/Build V0.2 Scene", priority = 10)]
        public static void BuildV02Menu()
        {
            if (!Confirm()) return;
            BuildV02Scene();
        }

        [MenuItem("Tools/Graffiti/Build PS Move Diagnostics", priority = 11)]
        public static void BuildDiagnosticsMenu()
        {
            if (!Confirm()) return;
            BuildDiagnosticsScene();
        }

        [MenuItem("Tools/Graffiti/Validate PS Move Integration", priority = 42)]
        public static void ValidateMenu()
        {
            string report = Validate(out int errors);
            if (errors > 0) Debug.LogError(report);
            else Debug.Log(report);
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

        public static string BuildAllV02()
        {
            BuildV02Scene();
            BuildDiagnosticsScene();
            EditorSceneManager.OpenScene(V02ScenePath, OpenSceneMode.Single);
            return "Built " + V02ScenePath + " and " + DiagnosticsScenePath;
        }

        // ---------------------------------------------------------------------------------------------
        // Plugin
        // ---------------------------------------------------------------------------------------------

        public static void EnsurePluginImportSettings()
        {
            var importer = AssetImporter.GetAtPath(PluginPath) as PluginImporter;
            if (importer == null) return;
            bool changed = false;
            if (importer.GetCompatibleWithAnyPlatform())
            {
                importer.SetCompatibleWithAnyPlatform(false);
                changed = true;
            }
            if (!importer.GetCompatibleWithEditor())
            {
                importer.SetCompatibleWithEditor(true);
                changed = true;
            }
            if (importer.GetEditorData("OS") != "Windows" || importer.GetEditorData("CPU") != "x86_64")
            {
                importer.SetEditorData("OS", "Windows");
                importer.SetEditorData("CPU", "x86_64");
                changed = true;
            }
            if (!importer.GetCompatibleWithPlatform(BuildTarget.StandaloneWindows64))
            {
                importer.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows64, true);
                changed = true;
            }
            if (importer.GetCompatibleWithPlatform(BuildTarget.StandaloneWindows))
            {
                importer.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows, false);
                changed = true;
            }
            if (changed) importer.SaveAndReimport();
        }

        // ---------------------------------------------------------------------------------------------
        // Graffiti_V02 (copy of the V0.1 wall scene + PS Move rig)
        // ---------------------------------------------------------------------------------------------

        public static void BuildV02Scene()
        {
            var assets = GraffitiAssetBuilder.EnsureAll();
            EnsurePluginImportSettings();
            if (!File.Exists(GraffitiSceneBuilder.WallScenePath)) GraffitiSceneBuilder.BuildWallScene();

            var source = EditorSceneManager.OpenScene(GraffitiSceneBuilder.WallScenePath, OpenSceneMode.Single);
            EditorSceneManager.SaveScene(source, V02ScenePath, true);
            var scene = EditorSceneManager.OpenScene(V02ScenePath, OpenSceneMode.Single);

            var manager = Object.FindAnyObjectByType<GraffitiManager>();
            var controller = Object.FindAnyObjectByType<SprayController>();
            var mouse = Object.FindAnyObjectByType<MouseSprayInputProvider>();
            var ui = Object.FindAnyObjectByType<GraffitiUIController>();
            var wall = Object.FindAnyObjectByType<PaintableSurface>();
            var cam = controller != null ? controller.aimCamera : Camera.main;
            if (manager == null || controller == null || mouse == null || ui == null)
                throw new System.InvalidOperationException("V0.1 wall scene is missing its Graffiti System / UI. Rebuild it first.");

            manager.wallSceneName = "Graffiti_V02";

            var existing = manager.transform.Find(PSMoveRigName);
            if (existing != null) Object.DestroyImmediate(existing.gameObject);
            var rig = new GameObject(PSMoveRigName);
            rig.transform.SetParent(manager.transform, false);

            var connection = rig.AddComponent<PSMoveConnectionManager>();
            var provider = rig.AddComponent<PSMoveInputProvider>();
            provider.connection = connection;
            provider.manager = manager;
            provider.aimCamera = cam;
            provider.canvasTarget = wall;
            provider.VirtualDistance = assets.presets[0].sprayDistance;

            var router = rig.AddComponent<SprayInputRouter>();
            router.controller = controller;
            router.mouse = mouse;
            router.psMove = provider;
            router.connection = connection;
            router.mode = SprayInputMode.Automatic;

            var led = rig.AddComponent<PSMoveLedController>();
            led.connection = connection;
            led.manager = manager;
            led.threeDoF = provider;

            foreach (var old in ui.GetComponents<PSMoveDiagnosticsPanel>()) Object.DestroyImmediate(old);
            var panel = ui.gameObject.AddComponent<PSMoveDiagnosticsPanel>();
            panel.manager = manager;
            panel.controller = controller;
            panel.router = router;
            panel.connection = connection;
            panel.provider = provider;
            panel.startExpanded = false;
            panel.showInputModes = true;

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, V02ScenePath);
            AddToBuildSettings(V02ScenePath);
            Debug.Log("[Graffiti] Saved " + V02ScenePath + " (V0.1 wall scene + PS Move input).");
        }

        // ---------------------------------------------------------------------------------------------
        // PSMove_Diagnostics_V02
        // ---------------------------------------------------------------------------------------------

        public static void BuildDiagnosticsScene()
        {
            GraffitiAssetBuilder.EnsureFolders();
            EnsurePluginImportSettings();
            var lineMat = Material("M_DiagLine", Shader.Find("Sprites/Default"), Color.white);
            var bodyMat = Material("M_DiagControllerBody", Shader.Find("Universal Render Pipeline/Lit"), new Color(0.12f, 0.12f, 0.13f));
            var bulbMat = Material("M_DiagBulb", Shader.Find("Universal Render Pipeline/Unlit"), new Color(0.2f, 0.9f, 0.45f));
            var boardMat = Material("M_DiagBoard", Shader.Find("Universal Render Pipeline/Unlit"), new Color(0.07f, 0.07f, 0.09f));

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.35f, 0.35f, 0.38f);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            camGo.transform.position = new Vector3(0f, 1.2f, -1.5f);
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 40f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.03f, 0.03f, 0.035f);
            cam.nearClipPlane = 0.05f;
            camGo.AddComponent<AudioListener>();

            var light = new GameObject("Key Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(35f, 20f, 0f);
            light.intensity = 1.1f;

            var rig = new GameObject(PSMoveRigName);
            var connection = rig.AddComponent<PSMoveConnectionManager>();
            var provider = rig.AddComponent<PSMoveInputProvider>();
            provider.connection = connection;
            provider.aimCamera = cam;
            var viz = rig.AddComponent<PSMoveOrientationVisualizer>();
            viz.connection = connection;
            viz.provider = provider;
            viz.viewCamera = cam;
            viz.lineMaterial = lineMat;
            viz.bodyMaterial = bodyMat;
            viz.bulbMaterial = bulbMat;
            viz.boardMaterial = boardMat;

            var canvasGo = new GameObject("Diagnostics UI");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();
            var panel = canvasGo.AddComponent<PSMoveDiagnosticsPanel>();
            panel.connection = connection;
            panel.provider = provider;
            panel.showInputModes = false;
            panel.startExpanded = true;

            viz.instructions = InstructionsText(canvasGo.transform);

            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, DiagnosticsScenePath);
            AddToBuildSettings(DiagnosticsScenePath);
            Debug.Log("[Graffiti] Saved " + DiagnosticsScenePath);
        }

        static Text InstructionsText(Transform canvas)
        {
            var bg = new GameObject("Instructions", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(canvas, false);
            var rt = bg.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
            rt.anchoredPosition = new Vector2(16, -16);
            rt.sizeDelta = new Vector2(560, 300);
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
                "<b><color=#ff008c>PS MOVE DIAGNOSTICS V0.2</color></b>  (3DoF orientation aiming - no position tracking)\n\n" +
                "1. Point the controller at the pink centre target and press <b>MOVE</b> (or Space) to recenter.\n" +
                "2. <b>Yaw</b> right: the yellow ray and dot move RIGHT.   Yaw left: LEFT.\n" +
                "3. <b>Pitch</b> up (bulb up): the dot moves UP.   Pitch down: DOWN.\n" +
                "4. <b>Roll</b> (twist): the left model rolls, the dot must NOT move.\n" +
                "5. Reach the four cyan corner targets.\n" +
                "6. Squeeze the trigger slowly: the bar fills, SPRAY appears above the activation threshold.\n" +
                "7. Press every button: its indicator lights up once per press.\n\n" +
                "Wrong direction? Use Invert X / Invert Y in the panel (or the forward axis setting) and report it.\n" +
                "Left model = raw converted orientation.  Right model = processed aim.  F4 toggles the panel.";
            return t;
        }

        internal static Material Material(string name, Shader shader, Color color)
        {
            string path = $"{GraffitiAssetBuilder.Root}/Materials/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(m, path);
            }
            else if (m.shader != shader) m.shader = shader;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            EditorUtility.SetDirty(m);
            return m;
        }

        internal static void AddToBuildSettings(string path)
        {
            var scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.Any(s => s.path == path)) return;
            scenes.Add(new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        // ---------------------------------------------------------------------------------------------
        // Validation
        // ---------------------------------------------------------------------------------------------

        public static string Validate(out int errors)
        {
            var sb = new StringBuilder();
            int err = 0, warn = 0;
            void Ok(string m) => sb.AppendLine("  OK    " + m);
            void Warn(string m) { warn++; sb.AppendLine("  WARN  " + m); }
            void Fail(string m) { err++; sb.AppendLine("  FAIL  " + m); }

            sb.AppendLine("[Graffiti] PS Move integration validation — " + System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

            sb.AppendLine("Native plugin");
            var importer = AssetImporter.GetAtPath(PluginPath) as PluginImporter;
            if (importer == null) Fail(PluginPath + " missing");
            else
            {
                var bytes = File.ReadAllBytes(PluginPath);
                int pe = System.BitConverter.ToInt32(bytes, 0x3C);
                ushort machine = System.BitConverter.ToUInt16(bytes, pe + 4);
                if (machine == 0x8664) Ok($"PSMoveClient_CAPI.dll is x64 ({bytes.Length} bytes)");
                else Fail($"PSMoveClient_CAPI.dll machine 0x{machine:X} is not x64");
                if (importer.GetCompatibleWithEditor() && importer.GetCompatibleWithPlatform(BuildTarget.StandaloneWindows64) && !importer.GetCompatibleWithAnyPlatform())
                    Ok("Plugin enabled for Editor + Windows x64 player only");
                else Fail("Plugin import settings wrong (run Build V0.2 Scene to fix)");
                try
                {
                    var p = PSMoveNative.PSM_GetClientVersionString();
                    Ok("Library loads; client version string: '" + (p == System.IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(p)) + "'");
                }
                catch (System.Exception e)
                {
                    Fail("Library failed to load / entry point missing: " + e.Message);
                }
            }

            sb.AppendLine("ABI");
            CheckSize<PSMoveNative.PSMPSMoveEx>(PSMoveNative.SizeOfPSMoveEx, Ok, Fail);
            CheckSize<PSMoveNative.PSMControllerEx>(PSMoveNative.SizeOfControllerEx, Ok, Fail);
            CheckSize<PSMoveNative.PSMControllerList>(PSMoveNative.SizeOfControllerList, Ok, Fail);
            CheckSize<PSMoveNative.PSMQuatf>(16, Ok, Fail);
            CheckOffset<PSMoveNative.PSMPSMoveEx>("TriggerValue", 568, Ok, Fail);
            CheckOffset<PSMoveNative.PSMPSMoveEx>("ResetPoseButtonPressTime", 576, Ok, Fail);
            CheckOffset<PSMoveNative.PSMControllerEx>("DataFrameLastReceivedTime", 32, Ok, Fail);
            CheckOffset<PSMoveNative.PSMControllerList>("count", 480, Ok, Fail);

            sb.AppendLine("Service");
            var procs = System.Diagnostics.Process.GetProcessesByName("PSMoveService");
            if (procs.Length > 0) Ok("PSMoveService process running (pid " + string.Join(",", procs.Select(p => p.Id)) + ")");
            else Warn("PSMoveService process not running (start PSMoveService.exe for hardware tests)");
            try
            {
                using (var client = new TcpClient())
                {
                    var task = client.ConnectAsync("127.0.0.1", 9512);
                    if (task.Wait(400) && client.Connected) Ok("TCP 127.0.0.1:9512 accepts connections (does not prove controller streaming)");
                    else Warn("TCP 127.0.0.1:9512 not reachable");
                }
            }
            catch (System.Exception e)
            {
                Warn("TCP 127.0.0.1:9512 not reachable: " + e.GetBaseException().Message);
            }

            sb.AppendLine("Scenes");
            ValidateScene(V02ScenePath, true, Ok, Fail);
            ValidateScene(DiagnosticsScenePath, false, Ok, Fail);
            if (File.Exists(GraffitiSceneBuilder.WallScenePath)) Ok("V0.1 scene preserved: " + GraffitiSceneBuilder.WallScenePath);
            else Fail("V0.1 scene missing");

            sb.AppendLine($"Result: {err} error(s), {warn} warning(s)");
            errors = err;
            File.WriteAllText(GraffitiAssetBuilder.Root + "/Documentation/PSMoveValidationReport.txt", sb.ToString());
            AssetDatabase.ImportAsset(GraffitiAssetBuilder.Root + "/Documentation/PSMoveValidationReport.txt");
            return sb.ToString();
        }

        static void CheckSize<T>(int expected, System.Action<string> ok, System.Action<string> fail) where T : struct
        {
            int size = Marshal.SizeOf<T>();
            if (size == expected) ok($"sizeof({typeof(T).Name}) = {size}");
            else fail($"sizeof({typeof(T).Name}) = {size}, expected {expected}");
        }

        static void CheckOffset<T>(string field, int expected, System.Action<string> ok, System.Action<string> fail) where T : struct
        {
            int offset = Marshal.OffsetOf<T>(field).ToInt32();
            if (offset == expected) ok($"offsetof({typeof(T).Name}.{field}) = {offset}");
            else fail($"offsetof({typeof(T).Name}.{field}) = {offset}, expected {expected}");
        }

        static void ValidateScene(string path, bool painting, System.Action<string> ok, System.Action<string> fail)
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

            var conns = All<PSMoveConnectionManager>();
            var provs = All<PSMoveInputProvider>();
            if (conns.Length != 1 || provs.Length != 1) fail($"{n}: expected one PSMoveConnectionManager and one PSMoveInputProvider");
            else if (provs[0].connection != conns[0] || provs[0].aimCamera == null) fail($"{n}: PSMoveInputProvider not wired");
            else ok($"{n}: PS Move connection + provider wired ({conns[0].host}:{conns[0].port}, backend {conns[0].backend})");

            var panels = All<PSMoveDiagnosticsPanel>();
            if (panels.Length != 1 || panels[0].connection == null || panels[0].provider == null) fail($"{n}: diagnostics panel missing or unwired");
            else ok($"{n}: diagnostics panel wired");

            if (painting)
            {
                var routers = All<SprayInputRouter>();
                if (routers.Length != 1 || routers[0].controller == null || routers[0].mouse == null || routers[0].psMove == null || routers[0].connection == null)
                    fail($"{n}: SprayInputRouter missing or unwired");
                else ok($"{n}: SprayInputRouter wired (mode {routers[0].mode})");
                if (All<GraffitiManager>().Length != 1 || All<PaintableSurface>().Length == 0) fail($"{n}: V0.1 painting systems missing");
                else ok($"{n}: V0.1 painting systems present");
                if (provs.Length == 1 && provs[0].canvasTarget == null) fail($"{n}: PS Move canvas target not set");
            }
            else
            {
                var viz = All<PSMoveOrientationVisualizer>();
                if (viz.Length != 1 || viz[0].provider == null || viz[0].viewCamera == null || viz[0].lineMaterial == null) fail($"{n}: visualizer missing or unwired");
                else ok($"{n}: orientation visualizer wired");
                if (All<GraffitiManager>().Length != 0) fail($"{n}: should not contain the paint simulation");
            }
            if (All<EventSystem>().Length != 1) fail($"{n}: expected one EventSystem");
            int missing = roots.Sum(r => r.GetComponentsInChildren<Transform>(true).Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject)));
            if (missing > 0) fail($"{n}: {missing} missing script(s)");
            if (opened) EditorSceneManager.CloseScene(scene, true);
        }
    }
}
