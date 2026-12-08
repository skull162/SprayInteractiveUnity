using UnityEngine;
using UnityEngine.UI;

namespace Graffiti.Targets
{
    /// <summary>
    /// Participant target selector: a compact WALL / TRAIN / PLANE segmented control at the bottom centre with the
    /// active target highlighted and a "Switching…" state. Buttons are disabled during a transition (no spam).
    /// Follows the participant UI visibility (H / presentation mode) unless Always Visible is set.
    /// </summary>
    public class TargetSelectionUI : MonoBehaviour
    {
        public TargetSwitchManager switcher;
        public GraffitiManager manager;
        [Tooltip("Keep the selector visible even when the participant UI is hidden (H / presentation mode).")]
        public bool alwaysVisible;
        public Vector2 position = new Vector2(0f, 18f);

        readonly GraffitiUIKit kit = new GraffitiUIKit();
        GameObject root;
        Button[] buttons;
        Image[] images;
        Text status;

        static readonly TargetKind[] Kinds = { TargetKind.Wall, TargetKind.Train, TargetKind.Plane };

        void Awake()
        {
            if (manager == null) manager = GraffitiManager.Instance;
            var panel = kit.Panel(transform, "TargetSelector", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), position, 360);
            root = panel.gameObject;
            var row = kit.Row(panel, 34);
            buttons = new Button[Kinds.Length];
            images = new Image[Kinds.Length];
            for (int i = 0; i < Kinds.Length; i++)
            {
                var k = Kinds[i];
                buttons[i] = kit.Button(row, PaintTarget.Label(k), () => switcher?.RequestTarget(k), 15);
                images[i] = buttons[i].GetComponent<Image>();
            }
            status = kit.Label(panel, "", 11, FontStyle.Normal, GraffitiUIKit.DimText, 14);
            status.alignment = TextAnchor.MiddleCenter;
        }

        void Update()
        {
            if (switcher == null) switcher = TargetSwitchManager.Instance;
            bool visible = alwaysVisible || manager == null || manager.UIVisible;
            if (root.activeSelf != visible) root.SetActive(visible);
            if (!visible || switcher == null) return;
            bool busy = switcher.IsSwitching || (manager != null && manager.IsClearing);
            for (int i = 0; i < Kinds.Length; i++)
            {
                bool present = switcher.Find(Kinds[i]) != null;
                bool active = switcher.Active != null && switcher.Active.kind == Kinds[i];
                bool pending = switcher.IsSwitching && switcher.PendingTarget == Kinds[i];
                images[i].color = active && !switcher.IsSwitching ? new Color(0.75f, 0f, 0.42f, 1f)
                                : pending ? new Color(0.45f, 0.05f, 0.28f, 1f) : GraffitiUIKit.ControlColor;
                buttons[i].interactable = present && !busy && !active;
            }
            status.text = switcher.IsSwitching ? "Switching to " + PaintTarget.Label(switcher.PendingTarget) + "…"
                        : manager != null && manager.IsClearing ? "Clearing…"
                        : !string.IsNullOrEmpty(switcher.Notice) ? switcher.Notice : "F9 wall · F10 train · F11 plane";
        }
    }
}
