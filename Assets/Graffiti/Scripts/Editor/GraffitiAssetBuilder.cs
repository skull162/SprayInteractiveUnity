using System.IO;
using UnityEditor;
using UnityEngine;

namespace Graffiti.Editor
{
    /// <summary>
    /// Creates (or updates in place) every asset the graffiti scenes need. Safe to run repeatedly:
    /// existing assets are reused, nothing outside Assets/Graffiti is touched except the "Paintable" layer.
    /// </summary>
    public static class GraffitiAssetBuilder
    {
        public const string Root = "Assets/Graffiti";
        public const string PaintableLayerName = "Paintable";

        public class Assets
        {
            public ComputeShader paintCompute;
            public Shader bakeShader;
            public Material overlay;
            public Material wall;
            public Material wallBlack;
            public Material wallFrame;
            public Material floor;
            public Material environment;
            public Material carBody;
            public Material tire;
            public Material chrome;
            public Material pillar;
            public Material particle;
            public Material cursor;
            public Mesh wallMesh;
            public Mesh carMesh;
            public Mesh pillarMesh;
            public SprayBrushPreset[] presets;
            public int paintableLayer;
        }

        [MenuItem("Tools/Graffiti/Rebuild Default Presets", priority = 20)]
        public static void RebuildDefaultPresetsMenu()
        {
            EnsureFolders();
            var presets = BuildPresets(true);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Graffiti] Rebuilt {presets.Length} default brush presets in {Root}/Presets.");
        }

        public static Assets EnsureAll()
        {
            EnsureFolders();
            var a = new Assets
            {
                paintableLayer = EnsureLayer(PaintableLayerName),
                paintCompute = AssetDatabase.LoadAssetAtPath<ComputeShader>($"{Root}/ComputeShaders/PaintSimulation.compute"),
                bakeShader = Shader.Find("Hidden/Graffiti/SurfaceBake")
            };

            var concrete = EnsureTexture("T_Concrete", 1024, GraffitiTextureGenerator.Concrete);
            var weathered = EnsureTexture("T_WeatheredPaint", 1024, GraffitiTextureGenerator.WeatheredPaint);
            var dot = EnsureTexture("T_SprayDot", 64, GraffitiTextureGenerator.SoftDot, true);

            var lit = Shader.Find("Universal Render Pipeline/Lit");
            a.wall = LitMaterial("M_GraffitiWall", lit, concrete, new Color(0.93f, 0.92f, 0.9f), 0.12f, new Vector2(2.5f, 1.4f));
            a.wallBlack = EnsureLitVariant("M_GraffitiWall_Black", lit, concrete, new Color(0.025f, 0.025f, 0.028f), 0.08f, new Vector2(2.5f, 1.4f));
            a.wallFrame = LitMaterial("M_WallFrame", lit, concrete, new Color(0.36f, 0.36f, 0.37f), 0.1f, new Vector2(3f, 1f));
            a.floor = LitMaterial("M_DarkConcreteFloor", lit, concrete, new Color(0.17f, 0.17f, 0.18f), 0.18f, new Vector2(8f, 8f));
            a.environment = LitMaterial("M_Charcoal", lit, concrete, new Color(0.075f, 0.075f, 0.08f), 0.05f, new Vector2(6f, 3f));
            a.carBody = LitMaterial("M_WeatheredCar", lit, weathered, new Color(0.9f, 0.95f, 1f), 0.3f, new Vector2(1f, 1f));
            a.tire = LitMaterial("M_Tire", lit, null, new Color(0.035f, 0.035f, 0.035f), 0.3f, Vector2.one);
            a.chrome = LitMaterial("M_Chrome", lit, null, new Color(0.78f, 0.78f, 0.8f), 0.6f, Vector2.one, 0.3f);
            a.pillar = LitMaterial("M_ConcretePillar", lit, concrete, new Color(0.85f, 0.84f, 0.82f), 0.1f, new Vector2(2f, 2f));

            a.overlay = EnsureMaterial("M_PaintOverlay", Shader.Find("Graffiti/PaintOverlay"));
            a.overlay.SetFloat("_BumpStrength", 0.006f);
            a.particle = EnsureMaterial("M_SprayParticle", Shader.Find("Graffiti/SprayParticle"));
            a.particle.SetTexture("_MainTex", dot);
            a.cursor = EnsureMaterial("M_SprayCursor", Shader.Find("Graffiti/SprayCursor"));

            a.wallMesh = EnsureMesh("Mesh_GraffitiWall", () => GraffitiProceduralMeshes.Wall(8f, 4.5f, 32, 18));
            a.carMesh = EnsureMesh("Mesh_GraffitiCarBody", () => GraffitiProceduralMeshes.CarBody());
            a.pillarMesh = EnsureMesh("Mesh_GraffitiPillar", () => GraffitiProceduralMeshes.Pillar(0.45f, 3f));

            a.presets = BuildPresets(false);

            foreach (var m in new[] { a.wall, a.wallBlack, a.wallFrame, a.floor, a.environment, a.carBody, a.tire, a.chrome, a.pillar, a.overlay, a.particle, a.cursor })
                EditorUtility.SetDirty(m);
            AssetDatabase.SaveAssets();
            return a;
        }

        public static void EnsureFolders()
        {
            foreach (var sub in new[] { "Scenes", "Scripts", "Shaders", "ComputeShaders", "Materials", "Textures", "Prefabs", "Prefabs/Meshes", "Settings", "Presets", "Tests", "Documentation", "Documentation/Screenshots" })
            {
                string path = $"{Root}/{sub}";
                if (AssetDatabase.IsValidFolder(path)) continue;
                string parent = Path.GetDirectoryName(path).Replace('\\', '/');
                AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
            }
        }

        /// <summary>Returns the index of the named user layer, creating it in the first free slot (8+) if needed.</summary>
        public static int EnsureLayer(string name)
        {
            int existing = LayerMask.NameToLayer(name);
            if (existing >= 0) return existing;

            var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tagManager.FindProperty("layers");
            for (int i = 8; i < layers.arraySize; i++)
            {
                var p = layers.GetArrayElementAtIndex(i);
                if (!string.IsNullOrEmpty(p.stringValue)) continue;
                p.stringValue = name;
                tagManager.ApplyModifiedPropertiesWithoutUndo();
                return i;
            }
            Debug.LogError("[Graffiti] No free layer slot for 'Paintable'; using Default.");
            return 0;
        }

        static Texture2D EnsureTexture(string name, int size, System.Func<int, Color32[]> generator, bool alpha = false)
        {
            string path = $"{Root}/Textures/{name}.png";
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (tex != null) return tex;

            var t = new Texture2D(size, size, TextureFormat.RGBA32, false);
            t.SetPixels32(generator(size));
            t.Apply();
            File.WriteAllBytes(path, t.EncodeToPNG());
            Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path);

            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
            importer.alphaIsTransparency = alpha;
            importer.wrapMode = alpha ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Material EnsureMaterial(string name, Shader shader)
        {
            string path = $"{Root}/Materials/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }
            return mat;
        }

        static Material LitMaterial(string name, Shader lit, Texture2D albedo, Color color, float smoothness, Vector2 tiling, float metallic = 0f)
        {
            var m = EnsureMaterial(name, lit);
            m.SetTexture("_BaseMap", albedo);
            m.SetTextureScale("_BaseMap", tiling);
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", metallic);
            return m;
        }

        /// <summary>Creates a material variant with defaults only if missing, preserving Inspector tweaks across rebuilds.</summary>
        static Material EnsureLitVariant(string name, Shader lit, Texture2D albedo, Color color, float smoothness, Vector2 tiling, float metallic = 0f)
        {
            string path = $"{Root}/Materials/{name}.mat";
            bool created = AssetDatabase.LoadAssetAtPath<Material>(path) == null;
            var m = EnsureMaterial(name, lit);
            if (created)
            {
                m.SetTexture("_BaseMap", albedo);
                m.SetTextureScale("_BaseMap", tiling);
                m.SetColor("_BaseColor", color);
                m.SetFloat("_Smoothness", smoothness);
                m.SetFloat("_Metallic", metallic);
            }
            return m;
        }

        static Mesh EnsureMesh(string name, System.Func<Mesh> build)
        {
            string path = $"{Root}/Prefabs/Meshes/{name}.asset";
            var built = build();
            built.name = name;
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh == null)
            {
                AssetDatabase.CreateAsset(built, path);
                return built;
            }
            // Update in place so scene references stay valid.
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

        // ---------------------------------------------------------------------------------------------
        // Presets
        // ---------------------------------------------------------------------------------------------

        public static SprayBrushPreset[] BuildPresets(bool overwrite)
        {
            return new[]
            {
                Preset("01_TaguarNeon", "Taguar Neon", 0.3f, overwrite,
                    "Default. Saturated neon, dense irregular core, visible droplets, moderate overspray, strong wet build-up and natural drips.",
                    s =>
                    {
                        s.brushSize = 0.09f; s.opacity = 1f; s.intensity = 1.15f; s.flowRate = 1.1f;
                        s.hardness = 0.6f; s.coreDensity = 1.1f; s.aerosolSpread = 1f; s.noiseStrength = 0.6f;
                        s.dropletDensity = 1f; s.dropletSize = 1f; s.oversprayIntensity = 0.9f; s.oversprayRadius = 2.4f;
                        s.wetness = 1.3f; s.viscosity = 0.8f; s.enableDrips = true; s.dripThreshold = 1.5f; s.dripSpeed = 0.18f;
                        s.dryingSpeed = 0.09f; s.gravityStrength = 1f; s.maxDripLifetime = 8f; s.dripWidth = 0.012f; s.dripVariation = 0.65f;
                        s.surfaceGloss = 0.85f; s.emission = 0.06f; s.particles = true; s.hueCycle = false;
                    }),
                Preset("02_FineTag", "Fine Tag", 0.12f, overwrite,
                    "Narrow, dense stroke with little overspray for handwriting and signatures.",
                    s =>
                    {
                        s.brushSize = 0.045f; s.opacity = 1f; s.intensity = 1.1f; s.flowRate = 1.1f;
                        s.hardness = 0.75f; s.coreDensity = 1.4f; s.aerosolSpread = 0.7f; s.noiseStrength = 0.45f;
                        s.dropletDensity = 0.5f; s.dropletSize = 0.6f; s.oversprayIntensity = 0.35f; s.oversprayRadius = 2f;
                        s.wetness = 0.9f; s.viscosity = 1.2f; s.enableDrips = true; s.dripThreshold = 2.0f; s.dripSpeed = 0.14f;
                        s.dryingSpeed = 0.12f; s.gravityStrength = 1f; s.maxDripLifetime = 5f; s.dripWidth = 0.006f; s.dripVariation = 0.5f;
                        s.surfaceGloss = 0.8f; s.emission = 0.06f; s.particles = true; s.hueCycle = false;
                    }),
                Preset("03_FatCap", "Fat Cap", 0.3f, overwrite,
                    "Wide, heavy coverage with lots of wet paint and strong dripping.",
                    s =>
                    {
                        s.brushSize = 0.13f; s.opacity = 1f; s.intensity = 1.15f; s.flowRate = 1.6f;
                        s.hardness = 0.55f; s.coreDensity = 1.4f; s.aerosolSpread = 1.1f; s.noiseStrength = 0.6f;
                        s.dropletDensity = 1.3f; s.dropletSize = 1.4f; s.oversprayIntensity = 1f; s.oversprayRadius = 2.2f;
                        s.wetness = 1.8f; s.viscosity = 0.6f; s.enableDrips = true; s.dripThreshold = 1.2f; s.dripSpeed = 0.22f;
                        s.dryingSpeed = 0.07f; s.gravityStrength = 1f; s.maxDripLifetime = 10f; s.dripWidth = 0.016f; s.dripVariation = 0.7f;
                        s.surfaceGloss = 0.9f; s.emission = 0.06f; s.particles = true; s.hueCycle = false;
                    }),
                Preset("04_SoftMist", "Soft Mist", 0.45f, overwrite,
                    "Wide aerosol distribution, low core density, fine droplets and soft coverage.",
                    s =>
                    {
                        s.brushSize = 0.12f; s.opacity = 0.75f; s.intensity = 1.1f; s.flowRate = 0.7f;
                        s.hardness = 0.1f; s.coreDensity = 0.45f; s.aerosolSpread = 1.6f; s.noiseStrength = 0.5f;
                        s.dropletDensity = 1.6f; s.dropletSize = 0.5f; s.oversprayIntensity = 1.8f; s.oversprayRadius = 3.2f;
                        s.wetness = 0.5f; s.viscosity = 1.5f; s.enableDrips = true; s.dripThreshold = 3f; s.dripSpeed = 0.12f;
                        s.dryingSpeed = 0.15f; s.gravityStrength = 1f; s.maxDripLifetime = 4f; s.dripWidth = 0.01f; s.dripVariation = 0.5f;
                        s.surfaceGloss = 0.6f; s.emission = 0.05f; s.particles = true; s.hueCycle = false;
                    }),
                Preset("05_Splatter", "Splatter", 0.4f, overwrite,
                    "Irregular concentrated droplets of many sizes with reduced continuous core.",
                    s =>
                    {
                        s.brushSize = 0.07f; s.opacity = 1f; s.intensity = 1.15f; s.flowRate = 0.8f;
                        s.hardness = 0.4f; s.coreDensity = 0.25f; s.aerosolSpread = 1.4f; s.noiseStrength = 0.9f;
                        s.dropletDensity = 3f; s.dropletSize = 3.2f; s.oversprayIntensity = 0.8f; s.oversprayRadius = 3.2f;
                        s.wetness = 1.4f; s.viscosity = 0.8f; s.enableDrips = true; s.dripThreshold = 1.8f; s.dripSpeed = 0.2f;
                        s.dryingSpeed = 0.09f; s.gravityStrength = 1f; s.maxDripLifetime = 6f; s.dripWidth = 0.01f; s.dripVariation = 0.7f;
                        s.surfaceGloss = 0.85f; s.emission = 0.06f; s.particles = true; s.hueCycle = false;
                    }),
            };
        }

        static SprayBrushPreset Preset(string file, string displayName, float distance, bool overwrite, string description, System.Action<BrushSettings> fill)
        {
            string path = $"{Root}/Presets/{file}.asset";
            var p = AssetDatabase.LoadAssetAtPath<SprayBrushPreset>(path);
            bool created = p == null;
            if (created)
            {
                p = ScriptableObject.CreateInstance<SprayBrushPreset>();
                AssetDatabase.CreateAsset(p, path);
            }
            if (created || overwrite)
            {
                p.displayName = displayName;
                p.description = description;
                p.sprayDistance = distance;
                p.settings = new BrushSettings();
                fill(p.settings);
                EditorUtility.SetDirty(p);
            }
            return p;
        }
    }
}
