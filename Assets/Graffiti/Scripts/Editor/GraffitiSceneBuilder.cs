using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Graffiti.Editor
{
    /// <summary>
    /// Builds the two V0.1 demo scenes from scratch (idempotent: the scene file is regenerated,
    /// shared assets are reused). Everything is wired; no manual Inspector setup is required.
    /// </summary>
    public static class GraffitiSceneBuilder
    {
        public const string WallScenePath = GraffitiAssetBuilder.Root + "/Scenes/Graffiti_V01.unity";
        public const string ObjectScenePath = GraffitiAssetBuilder.Root + "/Scenes/Graffiti_3D_V01.unity";

        [MenuItem("Tools/Graffiti/Build V0.1 Wall Scene", priority = 0)]
        public static void BuildWallSceneMenu()
        {
            if (!ConfirmLeaveScene()) return;
            BuildWallScene();
        }

        [MenuItem("Tools/Graffiti/Build V0.1 3D Scene", priority = 1)]
        public static void BuildObjectSceneMenu()
        {
            if (!ConfirmLeaveScene()) return;
            BuildObjectScene();
        }

        static bool ConfirmLeaveScene()
        {
            if (Application.isPlaying)
            {
                Debug.LogError("[Graffiti] Exit Play Mode before building scenes.");
                return false;
            }
            return EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
        }

        /// <summary>Builds both scenes (for automation). Unsaved changes in open scenes are discarded only if they belong to the generated scenes.</summary>
        public static string BuildAll()
        {
            BuildWallScene();
            BuildObjectScene();
            EditorSceneManager.OpenScene(WallScenePath, OpenSceneMode.Single);
            return "Built " + WallScenePath + " and " + ObjectScenePath;
        }

        // ---------------------------------------------------------------------------------------------
        // Scene A: graffiti wall
        // ---------------------------------------------------------------------------------------------

        public static void BuildWallScene()
        {
            var a = GraffitiAssetBuilder.EnsureAll();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            SetupLighting(new Color(0.24f, 0.24f, 0.25f), new Color(0.17f, 0.17f, 0.18f), new Color(0.07f, 0.07f, 0.07f));

            // Camera framing the 8 m x 4.5 m wall (16:9) so it fills most of the Game View.
            var cam = CreateCamera("Main Camera", new Vector3(0f, 2.5f, -7.55f), Quaternion.identity, 36f);

            CreateLight("Key Light", Quaternion.Euler(32f, 24f, 0f), new Color(1f, 0.96f, 0.9f), 1.15f);
            CreateLight("Fill Light", Quaternion.Euler(18f, -40f, 0f), new Color(0.75f, 0.8f, 0.9f), 0.25f, LightShadows.None);

            // Environment
            var env = new GameObject("Environment");
            Primitive(PrimitiveType.Plane, "Floor", env.transform, new Vector3(0, 0, -6f), Vector3.zero, new Vector3(3f, 1f, 3f), a.floor);
            Primitive(PrimitiveType.Cube, "Back Wall", env.transform, new Vector3(0, 4.5f, 0.75f), Vector3.zero, new Vector3(30f, 9f, 0.5f), a.environment);
            Primitive(PrimitiveType.Cube, "Side Wall L", env.transform, new Vector3(-12f, 4.5f, -6f), Vector3.zero, new Vector3(0.5f, 9f, 14f), a.environment);
            Primitive(PrimitiveType.Cube, "Side Wall R", env.transform, new Vector3(12f, 4.5f, -6f), Vector3.zero, new Vector3(0.5f, 9f, 14f), a.environment);
            Primitive(PrimitiveType.Cube, "Wall Frame", env.transform, new Vector3(0, 2.5f, 0.09f), Vector3.zero, new Vector3(8.24f, 4.74f, 0.16f), a.wallFrame);
            Primitive(PrimitiveType.Cube, "Plinth", env.transform, new Vector3(0, 0.1f, -0.15f), Vector3.zero, new Vector3(8.6f, 0.2f, 0.5f), a.wallFrame);

            // Paintable wall: 8 m x 4.5 m, UV 0..1, bottom at y = 0.25
            var wall = new GameObject("Graffiti Wall");
            wall.transform.position = new Vector3(0f, 0.25f, 0f);
            wall.layer = a.paintableLayer;
            wall.AddComponent<MeshFilter>().sharedMesh = a.wallMesh;
            var mr = wall.AddComponent<MeshRenderer>();
            mr.sharedMaterial = a.wall;
            var col = wall.AddComponent<MeshCollider>();
            col.sharedMesh = a.wallMesh;
            var ps = wall.AddComponent<PaintableSurface>();
            ps.paintCollider = col;
            ps.overlayMaterial = a.overlay;

            CreateRuntimeRig(a, cam, null);
            Save(scene, WallScenePath);
        }

        // ---------------------------------------------------------------------------------------------
        // Scene B: 3D object (vehicle-like body + pillar)
        // ---------------------------------------------------------------------------------------------

        public static void BuildObjectScene()
        {
            var a = GraffitiAssetBuilder.EnsureAll();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            SetupLighting(new Color(0.2f, 0.21f, 0.24f), new Color(0.12f, 0.12f, 0.14f), new Color(0.04f, 0.04f, 0.045f));

            var cam = CreateCamera("Main Camera", new Vector3(-4f, 2f, -5.5f), Quaternion.identity, 40f);
            var orbit = cam.gameObject.AddComponent<OrbitCameraController>();
            orbit.target = new Vector3(0.4f, 0.85f, 0f);
            orbit.distance = 6.6f;
            orbit.yaw = 32f;
            orbit.pitch = 13f;

            CreateLight("Key Light", Quaternion.Euler(42f, -32f, 0f), new Color(1f, 0.95f, 0.88f), 1.05f);
            CreateLight("Rim Light", Quaternion.Euler(25f, 150f, 0f), new Color(0.55f, 0.65f, 1f), 0.45f, LightShadows.None);

            var env = new GameObject("Environment");
            Primitive(PrimitiveType.Plane, "Floor", env.transform, Vector3.zero, Vector3.zero, new Vector3(4f, 1f, 4f), a.floor);
            Primitive(PrimitiveType.Cylinder, "Platform", env.transform, new Vector3(0.4f, 0.02f, 0f), Vector3.zero, new Vector3(7.5f, 0.02f, 5.5f), a.wallFrame);

            // Vehicle-shaped paintable body
            var car = new GameObject("Paintable Vehicle");
            var body = new GameObject("Body");
            body.transform.SetParent(car.transform, false);
            body.layer = a.paintableLayer;
            body.AddComponent<MeshFilter>().sharedMesh = a.carMesh;
            body.AddComponent<MeshRenderer>().sharedMaterial = a.carBody;
            var bodyCol = body.AddComponent<MeshCollider>();
            bodyCol.sharedMesh = a.carMesh;
            var bodySurface = body.AddComponent<PaintableSurface>();
            bodySurface.paintCollider = bodyCol;
            bodySurface.overlayMaterial = a.overlay;

            foreach (var x in new[] { -1.45f, 1.45f })
            {
                foreach (var z in new[] { -0.8f, 0.8f })
                {
                    var wheel = Primitive(PrimitiveType.Cylinder, "Wheel", car.transform, new Vector3(x, 0.36f, z), new Vector3(90f, 0f, 0f), new Vector3(0.72f, 0.13f, 0.72f), a.tire);
                    Primitive(PrimitiveType.Cylinder, "Hubcap", wheel.transform, new Vector3(0f, Mathf.Sign(z) * 1.02f, 0f), Vector3.zero, new Vector3(0.55f, 0.05f, 0.55f), a.chrome);
                }
            }

            // Paintable concrete pillar (cylinder + separate cap island)
            var pillar = new GameObject("Paintable Pillar");
            pillar.transform.position = new Vector3(3.6f, 0f, 2.2f);
            pillar.layer = a.paintableLayer;
            pillar.AddComponent<MeshFilter>().sharedMesh = a.pillarMesh;
            pillar.AddComponent<MeshRenderer>().sharedMaterial = a.pillar;
            var pillarCol = pillar.AddComponent<MeshCollider>();
            pillarCol.sharedMesh = a.pillarMesh;
            var pillarSurface = pillar.AddComponent<PaintableSurface>();
            pillarSurface.paintCollider = pillarCol;
            pillarSurface.overlayMaterial = a.overlay;

            CreateRuntimeRig(a, cam, null);
            Save(scene, ObjectScenePath);
        }

        // ---------------------------------------------------------------------------------------------
        // Shared rig: manager, spray controller, input providers, particles, cursor, UI, EventSystem
        // ---------------------------------------------------------------------------------------------

        static void CreateRuntimeRig(GraffitiAssetBuilder.Assets a, Camera cam, Transform parent)
        {
            var go = new GameObject("Graffiti System");
            go.transform.SetParent(parent, false);

            var manager = go.AddComponent<GraffitiManager>();
            manager.paintCompute = a.paintCompute;
            manager.surfaceBakeShader = a.bakeShader;
            manager.overlayMaterial = a.overlay;
            manager.presets = a.presets;
            manager.activePreset = 0;
            manager.brush = a.presets[0].settings.Clone();
            manager.nozzle = new SprayNozzleSettings();
            manager.palette = GraffitiManager.DefaultPalette();
            manager.CurrentColor = manager.palette[0];
            manager.quality = GraffitiQualityLevel.Medium;

            var perf = go.AddComponent<PerformanceMonitor>();
            var mouse = go.AddComponent<MouseSprayInputProvider>();
            mouse.VirtualDistance = a.presets[0].sprayDistance;
            var scripted = go.AddComponent<ScriptedSprayInputProvider>();

            var controller = go.AddComponent<SprayController>();
            controller.manager = manager;
            controller.aimCamera = cam;
            controller.inputProviderBehaviour = mouse;
            controller.raycaster = new SprayRaycaster
            {
                paintableLayers = 1 << a.paintableLayer,
                blockingLayers = (1 << 0) | (1 << a.paintableLayer),
                maxDistance = 100f
            };

            var particlesGo = new GameObject("Spray Particles");
            particlesGo.transform.SetParent(go.transform, false);
            var system = particlesGo.AddComponent<ParticleSystem>();
            var main = system.main;
            main.playOnAwake = false;
            var em = system.emission;
            em.enabled = false;
            var shape = system.shape;
            shape.enabled = false;
            var pr = particlesGo.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = a.particle;
            pr.shadowCastingMode = ShadowCastingMode.Off;
            var particleCtl = particlesGo.AddComponent<SprayParticleController>();
            particleCtl.particleMaterial = a.particle;
            controller.particles = particleCtl;

            var cursorGo = new GameObject("Spray Cursor");
            cursorGo.transform.SetParent(go.transform, false);
            cursorGo.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            var cursorRenderer = cursorGo.AddComponent<MeshRenderer>();
            cursorRenderer.sharedMaterial = a.cursor;
            cursorRenderer.shadowCastingMode = ShadowCastingMode.Off;
            var cursor = cursorGo.AddComponent<SprayCursor>();
            cursor.cursorMaterial = a.cursor;
            controller.cursor = cursor;

            var diag = go.AddComponent<GraffitiDiagnosticSequence>();
            diag.manager = manager;
            diag.controller = controller;
            diag.scripted = scripted;
            diag.performance = perf;

            // UI
            var canvasGo = new GameObject("Graffiti UI");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();
            var ui = canvasGo.AddComponent<GraffitiUIController>();
            ui.manager = manager;
            ui.controller = controller;
            ui.performance = perf;

            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            var module = es.AddComponent<InputSystemUIInputModule>();
            module.AssignDefaultActions();
        }

        // ---------------------------------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------------------------------

        static void SetupLighting(Color sky, Color equator, Color ground)
        {
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = sky;
            RenderSettings.ambientEquatorColor = equator;
            RenderSettings.ambientGroundColor = ground;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.reflectionIntensity = 0.6f;
            RenderSettings.fog = false;
        }

        static Camera CreateCamera(string name, Vector3 position, Quaternion rotation, float fov)
        {
            var go = new GameObject(name) { tag = "MainCamera" };
            go.transform.SetPositionAndRotation(position, rotation);
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = fov;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 200f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.035f, 0.035f, 0.04f, 1f);
            cam.allowHDR = true;
            cam.allowMSAA = true;
            go.AddComponent<AudioListener>();
            return cam;
        }

        static Light CreateLight(string name, Quaternion rotation, Color color, float intensity, LightShadows shadows = LightShadows.Soft)
        {
            var go = new GameObject(name);
            go.transform.rotation = rotation;
            var l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = color;
            l.intensity = intensity;
            l.shadows = shadows;
            l.shadowStrength = 0.7f;
            return l;
        }

        static GameObject Primitive(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localEuler, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localEulerAngles = localEuler;
            go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            // A scaled cylinder's CapsuleCollider cannot flatten (it inflates into a sphere that swallows
            // nearby objects and blocks spray rays), so use the exact mesh instead.
            if (go.TryGetComponent<CapsuleCollider>(out var capsule))
            {
                Object.DestroyImmediate(capsule);
                go.AddComponent<MeshCollider>().sharedMesh = go.GetComponent<MeshFilter>().sharedMesh;
            }
            return go;
        }

        static void Save(Scene scene, string path)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, path);
            AddToBuildSettings(path);
            Debug.Log("[Graffiti] Saved " + path);
        }

        static void AddToBuildSettings(string path)
        {
            var scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.Any(s => s.path == path)) return;
            scenes.Add(new EditorBuildSettingsScene(path, true));
            // Keep the graffiti scenes in a stable order (wall first).
            scenes = scenes.OrderBy(s => s.path == WallScenePath ? 0 : s.path == ObjectScenePath ? 1 : 2).ToList();
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
