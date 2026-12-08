using UnityEngine;
using UnityEngine.UI;
using Graffiti.PSMove;

namespace Graffiti
{
    /// <summary>
    /// PS Move diagnostics scene visual: two controller models (raw converted orientation and the
    /// recentered/smoothed aim), XYZ axes, forward indicator, virtual spray ray, a target board that
    /// matches the aim frustum (grid, centre and four corner targets) and the hit marker.
    /// Builds its geometry at runtime; needs no painting systems.
    /// </summary>
    public class PSMoveOrientationVisualizer : MonoBehaviour
    {
        public PSMoveConnectionManager connection;
        public PSMoveInputProvider provider;
        public Camera viewCamera;
        public Material lineMaterial;
        public Material bodyMaterial;
        public Material bulbMaterial;
        public Material boardMaterial;
        [Tooltip("Distance from the camera to the target board (metres).")]
        public float boardDistance = 4.5f;
        public Text instructions;

        Transform rawModel;
        Transform processedModel;
        Transform board;
        Transform hitMarker;
        LineRenderer sprayRay;
        LineRenderer rawForward;
        LineRenderer processedForward;
        Renderer rawBulb;
        Renderer processedBulb;
        MaterialPropertyBlock block;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        float boardHalfW, boardHalfH;

        public Vector2 LastBoardUV { get; private set; } = new Vector2(float.NaN, float.NaN);

        void Start()
        {
            if (viewCamera == null) viewCamera = Camera.main;
            block = new MaterialPropertyBlock();
            Build();
        }

        void Build()
        {
            rawModel = BuildController("Raw orientation (converted)", new Vector3(-0.55f, -0.3f, 1.8f), out rawBulb, out rawForward);
            processedModel = BuildController("Processed aim (recentered + smoothed)", new Vector3(0.55f, -0.3f, 1.8f), out processedBulb, out processedForward);

            // Target board exactly covering the aim frustum at boardDistance.
            Transform cam = viewCamera.transform;
            float tanY = Mathf.Tan(viewCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float tanX = tanY * viewCamera.aspect;
            boardHalfH = boardDistance * tanY;
            boardHalfW = boardDistance * tanX;
            board = GameObject.CreatePrimitive(PrimitiveType.Quad).transform;
            board.name = "Target Board";
            Destroy(board.GetComponent<Collider>());
            board.SetParent(transform, false);
            board.SetPositionAndRotation(cam.position + cam.forward * boardDistance, cam.rotation);
            board.localScale = new Vector3(boardHalfW * 2f, boardHalfH * 2f, 1f);
            if (boardMaterial != null) board.GetComponent<Renderer>().sharedMaterial = boardMaterial;

            // Grid (10 x 6) and targets
            var grid = new GameObject("Grid").transform;
            grid.SetParent(board, false);
            for (int i = 0; i <= 10; i++)
            {
                float x = -0.5f + i / 10f;
                Line(grid, new Vector3(x, -0.5f, -0.001f), new Vector3(x, 0.5f, -0.001f), i == 5 ? new Color(1, 1, 1, 0.6f) : new Color(1, 1, 1, 0.18f), 0.004f, true);
            }
            for (int j = 0; j <= 6; j++)
            {
                float y = -0.5f + j / 6f;
                Line(grid, new Vector3(-0.5f, y, -0.001f), new Vector3(0.5f, y, -0.001f), j == 3 ? new Color(1, 1, 1, 0.6f) : new Color(1, 1, 1, 0.18f), 0.004f, true);
            }
            Target(Vector2.zero, new Color(1f, 0f, 0.55f), 0.06f);
            foreach (var c in new[] { new Vector2(-0.45f, -0.42f), new Vector2(0.45f, -0.42f), new Vector2(-0.45f, 0.42f), new Vector2(0.45f, 0.42f) })
                Target(c, new Color(0f, 0.94f, 1f), 0.04f);

            hitMarker = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
            hitMarker.name = "Aim Hit";
            Destroy(hitMarker.GetComponent<Collider>());
            hitMarker.SetParent(transform, false);
            hitMarker.localScale = Vector3.one * 0.09f;
            if (bulbMaterial != null) hitMarker.GetComponent<Renderer>().sharedMaterial = bulbMaterial;

            sprayRay = Line(transform, Vector3.zero, Vector3.forward, new Color(1f, 0.9f, 0.1f, 0.9f), 0.008f, false);
        }

        Transform BuildController(string name, Vector3 cameraLocalPos, out Renderer bulb, out LineRenderer forward)
        {
            var root = new GameObject(name).transform;
            root.SetParent(transform, false);
            root.position = viewCamera.transform.TransformPoint(cameraLocalPos);

            // Body along local +Z (Unity forward = controller pointing axis), bulb at the front.
            var body = GameObject.CreatePrimitive(PrimitiveType.Cylinder).transform;
            Destroy(body.GetComponent<Collider>());
            body.SetParent(root, false);
            body.localRotation = Quaternion.Euler(90f, 0f, 0f);
            body.localScale = new Vector3(0.045f, 0.09f, 0.045f);
            if (bodyMaterial != null) body.GetComponent<Renderer>().sharedMaterial = bodyMaterial;

            var bulbT = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
            Destroy(bulbT.GetComponent<Collider>());
            bulbT.SetParent(root, false);
            bulbT.localPosition = new Vector3(0f, 0f, 0.11f);
            bulbT.localScale = Vector3.one * 0.055f;
            bulb = bulbT.GetComponent<Renderer>();
            if (bulbMaterial != null) bulb.sharedMaterial = bulbMaterial;

            // Button face marker on local +Y so roll is visible.
            var face = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            Destroy(face.GetComponent<Collider>());
            face.SetParent(root, false);
            face.localPosition = new Vector3(0f, 0.024f, 0.02f);
            face.localScale = new Vector3(0.018f, 0.008f, 0.05f);

            Line(root, Vector3.zero, Vector3.right * 0.14f, Color.red, 0.004f, true);
            Line(root, Vector3.zero, Vector3.up * 0.14f, Color.green, 0.004f, true);
            Line(root, Vector3.zero, Vector3.forward * 0.14f, new Color(0.2f, 0.45f, 1f), 0.004f, true);
            forward = Line(root, Vector3.zero, Vector3.forward * 0.6f, new Color(1f, 0.9f, 0.1f, 0.8f), 0.003f, true);
            return root;
        }

        LineRenderer Line(Transform parent, Vector3 a, Vector3 b, Color color, float width, bool local)
        {
            var go = new GameObject("Line");
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = !local;
            lr.positionCount = 2;
            lr.SetPosition(0, a);
            lr.SetPosition(1, b);
            lr.startWidth = lr.endWidth = width;
            lr.startColor = lr.endColor = color;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            if (lineMaterial != null) lr.sharedMaterial = lineMaterial;
            return lr;
        }

        void Target(Vector2 uv, Color color, float radius)
        {
            var go = new GameObject("Target");
            go.transform.SetParent(board, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = true;
            const int n = 40;
            lr.positionCount = n;
            float sx = radius / board.localScale.x * 2f;
            float sy = radius / board.localScale.y * 2f;
            for (int i = 0; i < n; i++)
            {
                float a = i / (float)n * Mathf.PI * 2f;
                lr.SetPosition(i, new Vector3(uv.x + Mathf.Cos(a) * sx * 0.5f, uv.y + Mathf.Sin(a) * sy * 0.5f, -0.002f));
            }
            lr.startWidth = lr.endWidth = 0.012f;
            lr.startColor = lr.endColor = color;
            if (lineMaterial != null) lr.sharedMaterial = lineMaterial;
        }

        void Update()
        {
            if (provider == null || connection == null || rawModel == null) return;
            bool usable = provider.Usable;
            var o = provider.orientation;

            rawModel.rotation = o.RawConverted;
            Vector3 aim = provider.AimDirection;
            Vector3 up = viewCamera.transform.up;
            processedModel.rotation = Quaternion.LookRotation(aim, Vector3.Dot(aim, up) > 0.99f ? viewCamera.transform.forward : up);

            Color bulbColor = usable ? (provider.trigger.Active ? new Color(1f, 0f, 0.55f) : new Color(0.2f, 0.9f, 0.45f)) : new Color(0.5f, 0.1f, 0.1f);
            SetColor(rawBulb, bulbColor);
            SetColor(processedBulb, bulbColor);

            // Spray ray against the board plane
            var plane = new Plane(-board.forward, board.position);
            var ray = provider.AimRay;
            float d = 0f;
            bool hit = usable && plane.Raycast(ray, out d) && d > 0f;
            sprayRay.enabled = hit;
            hitMarker.gameObject.SetActive(hit);
            if (hit)
            {
                Vector3 p = ray.GetPoint(d);
                Vector3 l = board.InverseTransformPoint(p);
                LastBoardUV = new Vector2(l.x + 0.5f, l.y + 0.5f);
                sprayRay.SetPosition(0, processedModel.position + aim * 0.12f);
                sprayRay.SetPosition(1, p);
                hitMarker.position = p - board.forward * 0.01f;
                SetColor(hitMarker.GetComponent<Renderer>(), bulbColor);
            }
            else LastBoardUV = new Vector2(float.NaN, float.NaN);
        }

        void SetColor(Renderer r, Color c)
        {
            if (r == null) return;
            r.GetPropertyBlock(block);
            block.SetColor(BaseColorId, c);
            r.SetPropertyBlock(block);
        }
    }
}
