using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace Graffiti.Editor
{
    /// <summary>
    /// Static validation of the graffiti setup: shaders compile, GPU features, assets, presets, layer,
    /// build settings and every reference in both demo scenes. Writes a report to Documentation/.
    /// </summary>
    public static class GraffitiDiagnosticTools
    {
        const string ReportPath = GraffitiAssetBuilder.Root + "/Documentation/DiagnosticsReport.txt";

        [MenuItem("Tools/Graffiti/Run Diagnostics", priority = 40)]
        public static void RunDiagnosticsMenu()
        {
            var report = Run(out int errors);
            if (errors > 0) Debug.LogError(report);
            else Debug.Log(report);
        }

        [MenuItem("Tools/Graffiti/Run Visual Diagnostic Sequence (Play Mode)", priority = 41)]
        public static void RunVisualSequence()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[Graffiti] Enter Play Mode first (or press F5 in Play Mode).");
                return;
            }
            var seq = Object.FindAnyObjectByType<GraffitiDiagnosticSequence>();
            if (seq != null) seq.Run();
        }

        public static string Run(out int errors)
        {
            var sb = new StringBuilder();
            int err = 0, warn = 0;
            void Ok(string m) => sb.AppendLine("  OK    " + m);
            void Warn(string m) { warn++; sb.AppendLine("  WARN  " + m); }
            void Fail(string m) { err++; sb.AppendLine("  FAIL  " + m); }

            sb.AppendLine("[Graffiti] Diagnostics — " + System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine($"Unity {Application.unityVersion}, {SystemInfo.graphicsDeviceType}, {SystemInfo.graphicsDeviceName}");

            sb.AppendLine("GPU");
            if (GraffitiPaintEngine.IsSupported(out string reason)) Ok("Compute shaders + random-write ARGBHalf supported");
            else Fail(reason);

            sb.AppendLine("Shaders");
            foreach (var name in new[] { "Graffiti/PaintOverlay", "Hidden/Graffiti/SurfaceBake", "Graffiti/SprayParticle", "Graffiti/SprayCursor" })
            {
                var s = Shader.Find(name);
                if (s == null) Fail($"Shader '{name}' not found");
                else if (ShaderUtil.ShaderHasError(s))
                {
                    var msgs = ShaderUtil.GetShaderMessages(s).Where(m => m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error);
                    Fail($"Shader '{name}' has errors: " + string.Join(" | ", msgs.Select(m => m.message)));
                }
                else Ok($"Shader '{name}' compiles");
            }
            var cs = AssetDatabase.LoadAssetAtPath<ComputeShader>(GraffitiAssetBuilder.Root + "/ComputeShaders/PaintSimulation.compute");
            if (cs == null) Fail("PaintSimulation.compute missing");
            else
            {
                var msgs = ShaderUtil.GetComputeShaderMessages(cs).Where(m => m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error).ToArray();
                if (msgs.Length > 0) Fail("PaintSimulation.compute errors: " + string.Join(" | ", msgs.Select(m => $"{m.message} (line {m.line})")));
                else if (!cs.HasKernel("StampKernel") || !cs.HasKernel("SimulateKernel")) Fail("PaintSimulation.compute kernels missing");
                else Ok("PaintSimulation.compute compiles (StampKernel, SimulateKernel)");
            }

            sb.AppendLine("Assets");
            foreach (var mat in AssetDatabase.FindAssets("t:Material", new[] { GraffitiAssetBuilder.Root + "/Materials" }).Select(AssetDatabase.GUIDToAssetPath))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(mat);
                if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") Fail($"{mat}: missing shader");
                else Ok($"{Path.GetFileName(mat)} → {m.shader.name}");
            }
            var presets = AssetDatabase.FindAssets("t:SprayBrushPreset", new[] { GraffitiAssetBuilder.Root + "/Presets" })
                .Select(g => AssetDatabase.LoadAssetAtPath<SprayBrushPreset>(AssetDatabase.GUIDToAssetPath(g))).ToArray();
            if (presets.Length >= 5) Ok($"{presets.Length} brush presets: " + string.Join(", ", presets.Select(p => p.displayName)));
            else Fail($"Expected 5 brush presets, found {presets.Length}");

            int layer = LayerMask.NameToLayer(GraffitiAssetBuilder.PaintableLayerName);
            if (layer >= 0) Ok($"Layer 'Paintable' = {layer}");
            else Fail("Layer 'Paintable' missing");

            sb.AppendLine("Scenes");
            var activePath = SceneManager.GetActiveScene().path;
            foreach (var path in new[] { GraffitiSceneBuilder.WallScenePath, GraffitiSceneBuilder.ObjectScenePath })
            {
                if (!File.Exists(path))
                {
                    Fail($"{path} missing");
                    continue;
                }
                if (!EditorBuildSettings.scenes.Any(s => s.path == path && s.enabled)) Warn($"{path} not enabled in Build Settings (F1/F2 switching needs it)");

                var scene = SceneManager.GetSceneByPath(path);
                bool opened = false;
                if (!scene.isLoaded && !Application.isPlaying)
                {
                    scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                    opened = true;
                }
                if (!scene.isLoaded)
                {
                    Warn($"{path}: could not inspect (Play Mode)");
                    continue;
                }
                ValidateScene(scene, Ok, Warn, Fail);
                if (opened && scene.path != activePath) EditorSceneManager.CloseScene(scene, true);
            }

            sb.AppendLine($"Result: {err} error(s), {warn} warning(s)");
            errors = err;
            File.WriteAllText(ReportPath, sb.ToString());
            AssetDatabase.ImportAsset(ReportPath);
            return sb.ToString();
        }

        static void ValidateScene(Scene scene, System.Action<string> ok, System.Action<string> warn, System.Action<string> fail)
        {
            string n = Path.GetFileNameWithoutExtension(scene.path);
            var roots = scene.GetRootGameObjects();
            T[] All<T>() where T : Component => roots.SelectMany(r => r.GetComponentsInChildren<T>(true)).ToArray();

            var managers = All<GraffitiManager>();
            if (managers.Length != 1) fail($"{n}: expected 1 GraffitiManager, found {managers.Length}");
            foreach (var m in managers)
            {
                var missing = new List<string>();
                if (m.paintCompute == null) missing.Add("paintCompute");
                if (m.surfaceBakeShader == null) missing.Add("surfaceBakeShader");
                if (m.overlayMaterial == null) missing.Add("overlayMaterial");
                if (m.presets == null || m.presets.Length < 5 || m.presets.Any(p => p == null)) missing.Add("presets");
                if (missing.Count > 0) fail($"{n}: GraffitiManager missing " + string.Join(", ", missing));
                else ok($"{n}: GraffitiManager wired ({m.presets.Length} presets, quality {m.quality})");
            }

            foreach (var c in All<SprayController>())
            {
                var missing = new List<string>();
                if (c.manager == null) missing.Add("manager");
                if (c.aimCamera == null) missing.Add("aimCamera");
                if (!(c.inputProviderBehaviour is ISprayInputProvider)) missing.Add("inputProvider");
                if (c.particles == null) missing.Add("particles");
                if (c.cursor == null) missing.Add("cursor");
                if (c.raycaster == null || c.raycaster.paintableLayers.value == 0) missing.Add("raycaster layers");
                if (missing.Count > 0) fail($"{n}: SprayController missing " + string.Join(", ", missing));
                else ok($"{n}: SprayController wired");
            }

            var surfaces = All<PaintableSurface>();
            if (surfaces.Length == 0) fail($"{n}: no PaintableSurface");
            foreach (var s in surfaces)
            {
                var mf = s.GetComponent<MeshFilter>();
                var mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null) { fail($"{n}/{s.name}: no mesh"); continue; }
                if (s.overlayMaterial == null) fail($"{n}/{s.name}: overlay material missing");
                if (s.paintCollider == null) fail($"{n}/{s.name}: collider missing");
                var uvs = new List<Vector2>();
                mesh.GetUVs(s.uvChannel, uvs);
                if (uvs.Count != mesh.vertexCount) fail($"{n}/{s.name}: UV{s.uvChannel} missing");
                if (s.gameObject.layer != LayerMask.NameToLayer(GraffitiAssetBuilder.PaintableLayerName)) warn($"{n}/{s.name}: not on the Paintable layer");
                float overlap = EstimateUVOverlap(mesh, s.uvChannel);
                if (overlap > 0.02f) warn($"{n}/{s.name}: ~{overlap:P0} of UV area overlaps (paint will mirror). Use a non-overlapping UV channel.");
                if (s.overlayMaterial != null && s.paintCollider != null && uvs.Count == mesh.vertexCount)
                    ok($"{n}/{s.name}: paintable ({mesh.vertexCount} verts, UV overlap {overlap:P1})");
            }

            var ui = All<GraffitiUIController>();
            if (ui.Length == 0 || ui.Any(u => u.manager == null || u.controller == null)) fail($"{n}: GraffitiUIController missing or unwired");
            else ok($"{n}: UI wired");
            if (All<EventSystem>().Length != 1) fail($"{n}: expected one EventSystem");
            else ok($"{n}: EventSystem present");
            if (!roots.Any(r => r.GetComponentInChildren<Camera>() != null)) fail($"{n}: no camera");

            // Missing script check
            int missingScripts = roots.Sum(r => r.GetComponentsInChildren<Transform>(true).Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject)));
            if (missingScripts > 0) fail($"{n}: {missingScripts} missing script(s)");
        }

        /// <summary>Rasterises UV triangles into a coarse grid and returns the fraction of covered cells hit more than once.</summary>
        static float EstimateUVOverlap(Mesh mesh, int channel)
        {
            const int grid = 256;
            var counts = new byte[grid * grid];
            var uvs = new List<Vector2>();
            mesh.GetUVs(channel, uvs);
            if (uvs.Count == 0) return 0f;
            var tris = mesh.triangles;
            var visited = new HashSet<int>();
            for (int t = 0; t < tris.Length; t += 3)
            {
                Vector2 a = uvs[tris[t]] * grid, b = uvs[tris[t + 1]] * grid, c = uvs[tris[t + 2]] * grid;
                int x0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))), 0, grid - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))), 0, grid - 1);
                int y0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))), 0, grid - 1);
                int y1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))), 0, grid - 1);
                visited.Clear();
                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        var p = new Vector2(x + 0.5f, y + 0.5f);
                        if (!InTriangle(p, a, b, c)) continue;
                        int i = y * grid + x;
                        if (visited.Add(i) && counts[i] < 255) counts[i]++;
                    }
                }
            }
            int covered = 0, overlapped = 0;
            foreach (var c in counts)
            {
                if (c > 0) covered++;
                if (c > 1) overlapped++;
            }
            return covered > 0 ? overlapped / (float)covered : 0f;
        }

        static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
            float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
            float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
            bool neg = d1 < 0 || d2 < 0 || d3 < 0;
            bool pos = d1 > 0 || d2 > 0 || d3 > 0;
            return !(neg && pos);
        }
    }
}
