using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace Graffiti.Targets
{
    /// <summary>
    /// "Ink curtain" target transition, in the visual language of the melt clear: a dark liquid ink curtain with
    /// glowing drip fronts (in the current spray colour) runs down over the view, the next target's name appears while
    /// the view is covered, then the ink drains away downwards and reveals the new target.
    /// Drawn by one full-screen overlay quad with the Graffiti/TargetTransition shader; the overlay is disabled
    /// (zero cost) whenever no transition is running. Pair-independent: every switch uses the same sequence.
    /// </summary>
    public class TargetTransitionController : MonoBehaviour
    {
        public Material curtainMaterial;
        [Header("Timing (seconds, unscaled)")]
        [Range(0.15f, 1.5f)] public float coverDuration = 0.5f;
        [Range(0f, 1f)] public float holdDuration = 0.18f;
        [Range(0.15f, 1.5f)] public float revealDuration = 0.6f;
        [Header("Look")]
        public Color inkColor = new Color(0.03f, 0.03f, 0.04f, 1f);
        public Color fallbackRimColor = new Color(1f, 0f, 0.55f, 1f);
        [Tooltip("Rim glow uses the current spray colour.")]
        public bool rimUsesSprayColor = true;
        [Tooltip("Overlay sorting order: below the operator / participant panels so they stay usable.")]
        public int sortingOrder = -1;
        public bool showTargetTitle = true;

        static readonly int CoverId = Shader.PropertyToID("_Cover");
        static readonly int RevealId = Shader.PropertyToID("_Reveal");
        static readonly int InkId = Shader.PropertyToID("_InkColor");
        static readonly int RimId = Shader.PropertyToID("_RimColor");
        static readonly int SeedId = Shader.PropertyToID("_Seed");
        static readonly int AspectId = Shader.PropertyToID("_Aspect");

        Canvas canvas;
        RawImage image;
        Text title;
        Material instance;

        public bool Running { get; private set; }
        /// <summary>0..1 cover, then 1..2 reveal.</summary>
        public float Phase { get; private set; }
        public float TotalDuration => coverDuration + holdDuration + revealDuration;

        void Awake()
        {
            var go = new GameObject("Target Transition Overlay", typeof(RectTransform));
            go.transform.SetParent(transform, false);
            canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var imgGo = new GameObject("Ink Curtain", typeof(RectTransform), typeof(RawImage));
            imgGo.transform.SetParent(go.transform, false);
            GraffitiUIKit.Stretch(imgGo.GetComponent<RectTransform>());
            image = imgGo.GetComponent<RawImage>();
            image.raycastTarget = false;
            if (curtainMaterial != null)
            {
                instance = new Material(curtainMaterial) { name = curtainMaterial.name + " (runtime)" };
                image.material = instance;
            }
            var tGo = new GameObject("Target Title", typeof(RectTransform), typeof(Text));
            tGo.transform.SetParent(go.transform, false);
            GraffitiUIKit.Stretch(tGo.GetComponent<RectTransform>());
            title = tGo.GetComponent<Text>();
            title.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            title.fontSize = 64;
            title.fontStyle = FontStyle.Bold;
            title.alignment = TextAnchor.MiddleCenter;
            title.raycastTarget = false;
            title.color = new Color(1f, 1f, 1f, 0f);
            canvas.gameObject.SetActive(false);
        }

        void OnDestroy()
        {
            if (instance != null) Destroy(instance);
        }

        static float Ease(float t) => t * t * (3f - 2f * t);

        void Set(float cover, float reveal)
        {
            if (instance == null) return;
            instance.SetFloat(CoverId, cover);
            instance.SetFloat(RevealId, reveal);
        }

        /// <summary>Runs the ink down until the view is fully covered.</summary>
        public IEnumerator Cover(Color rim, string nextTitle)
        {
            Running = true;
            canvas.gameObject.SetActive(true);
            canvas.sortingOrder = sortingOrder;
            if (instance != null)
            {
                instance.SetColor(InkId, inkColor);
                instance.SetColor(RimId, rimUsesSprayColor ? rim : fallbackRimColor);
                instance.SetFloat(SeedId, Random.Range(0f, 50f));
                instance.SetFloat(AspectId, Screen.width / (float)Mathf.Max(1, Screen.height));
            }
            title.text = showTargetTitle ? Spaced(nextTitle) : "";
            Color tc = rimUsesSprayColor ? rim : fallbackRimColor;
            float t = 0f;
            while (t < coverDuration)
            {
                t += Time.unscaledDeltaTime;
                float p = Mathf.Clamp01(t / coverDuration);
                Phase = p;
                Set(Ease(p), 0f);
                title.color = new Color(Mathf.Lerp(1f, tc.r, 0.25f), Mathf.Lerp(1f, tc.g, 0.25f), Mathf.Lerp(1f, tc.b, 0.25f), Mathf.Clamp01((p - 0.75f) / 0.25f));
                yield return null;
            }
            Set(1f, 0f);
            Phase = 1f;
        }

        /// <summary>Holds the covered state briefly (the target swap happens behind it), then drains the ink away.</summary>
        public IEnumerator Reveal()
        {
            float h = 0f;
            while (h < holdDuration)
            {
                h += Time.unscaledDeltaTime;
                yield return null;
            }
            float t = 0f;
            Color c = title.color;
            while (t < revealDuration)
            {
                t += Time.unscaledDeltaTime;
                float p = Mathf.Clamp01(t / revealDuration);
                Phase = 1f + p;
                Set(1f, Ease(p));
                title.color = new Color(c.r, c.g, c.b, 1f - Mathf.Clamp01(p / 0.35f));
                yield return null;
            }
            Set(1f, 1f);
            Phase = 2f;
            canvas.gameObject.SetActive(false);
            Running = false;
        }

        /// <summary>Immediately hides the overlay (e.g. when a switch is aborted).</summary>
        public void Hide()
        {
            if (canvas != null) canvas.gameObject.SetActive(false);
            Running = false;
            Phase = 0f;
        }

        static string Spaced(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(s[i]);
            }
            return sb.ToString();
        }
    }
}
