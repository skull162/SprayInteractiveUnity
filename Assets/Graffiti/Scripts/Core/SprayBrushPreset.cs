using UnityEngine;

namespace Graffiti
{
    /// <summary>Reusable, editable brush preset (Taguar Neon, Fine Tag, Fat Cap, Soft Mist, Splatter…).</summary>
    [CreateAssetMenu(menuName = "Graffiti/Brush Preset", fileName = "BrushPreset")]
    public class SprayBrushPreset : ScriptableObject
    {
        public string displayName = "Preset";
        [TextArea] public string description;
        [Tooltip("Virtual nozzle distance applied when the preset is selected (metres).")]
        public float sprayDistance = 0.3f;
        public BrushSettings settings = new BrushSettings();
    }
}
