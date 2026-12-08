using System;
using UnityEngine;

namespace Graffiti.PSMove
{
    /// <summary>
    /// Analog trigger shaping with hysteresis. Pressure multiplies the brush's emission (it does not
    /// replace brush settings). After <see cref="RequireRelease"/> the trigger must be released and
    /// pressed again before it can spray (reconnects, input switches).
    /// </summary>
    [Serializable]
    public class PSMoveTriggerProcessor
    {
        [Tooltip("Raw values below this (0..1) are treated as 0.")]
        [Range(0f, 0.5f)] public float deadZone = 0.04f;
        [Tooltip("Spraying starts above this normalized value.")]
        [Range(0f, 1f)] public float activationThreshold = 0.12f;
        [Tooltip("Spraying stops below this normalized value (must be < activation).")]
        [Range(0f, 1f)] public float releaseThreshold = 0.07f;
        [Tooltip("Pressure response exponent: 1 linear, >1 softer start, <1 faster build-up.")]
        [Range(0.3f, 3f)] public float responseExponent = 1.2f;
        [Tooltip("Pressure at the activation point; full press = 1.")]
        [Range(0f, 1f)] public float minimumPressure = 0.25f;
        [Tooltip("Ignore analog value: any press above the threshold sprays at full pressure.")]
        public bool binaryMode;

        public bool Active { get; private set; }
        public float Pressure { get; private set; }
        public float Normalized { get; private set; }
        public bool WaitingForRelease { get; private set; }

        public void RequireRelease()
        {
            WaitingForRelease = true;
            Active = false;
            Pressure = 0f;
        }

        public void Reset()
        {
            Active = false;
            Pressure = 0f;
            Normalized = 0f;
        }

        public void Process(byte raw, bool available)
        {
            float n = available ? raw / 255f : 0f;
            n = n <= deadZone ? 0f : (n - deadZone) / (1f - deadZone);
            Normalized = n;

            float release = Mathf.Min(releaseThreshold, activationThreshold);
            if (WaitingForRelease)
            {
                if (n <= release) WaitingForRelease = false;
                Active = false;
                Pressure = 0f;
                return;
            }

            if (Active) Active = n > release;
            else Active = n >= activationThreshold;

            if (!Active)
            {
                Pressure = 0f;
                return;
            }
            if (binaryMode)
            {
                Pressure = 1f;
                return;
            }
            float t = Mathf.InverseLerp(release, 1f, n);
            Pressure = Mathf.Lerp(minimumPressure, 1f, Mathf.Pow(Mathf.Clamp01(t), responseExponent));
        }
    }

    public enum PSMoveAction
    {
        None,
        Recenter,
        NextColor,
        PreviousColor,
        IncreaseBrushSize,
        DecreaseBrushSize,
        ToggleSettings,
        ToggleDiagnostics,
        NextPreset,
        /// <summary>Clears every paintable surface. Bind it with a hold time so it cannot fire by accident.</summary>
        ClearCanvas,
        /// <summary>Cycles PS Move 3DoF -> PS Move 6DoF -> Mouse (handled by SprayInputRouter).</summary>
        CycleInputMode
    }

    /// <summary>Configurable mapping from controller buttons to discrete actions (button-down edges only).</summary>
    [Serializable]
    public class PSMoveButtonMapper
    {
        [Serializable]
        public struct Binding
        {
            public PSMoveButtons button;
            public PSMoveAction action;
            [Tooltip("0 = act on press. > 0 = the button must be held this long (seconds); fires once per hold.")]
            public float holdSeconds;

            public Binding(PSMoveButtons button, PSMoveAction action, float holdSeconds = 0f)
            {
                this.button = button;
                this.action = action;
                this.holdSeconds = holdSeconds;
            }
        }

        [Tooltip("The trigger always sprays; it cannot be bound here. Destructive actions (Clear) should use a hold time.")]
        public Binding[] bindings = DefaultBindings();

        // Runtime hold state per binding (not serialized).
        [NonSerialized] float[] holdTimers;
        [NonSerialized] bool[] holdFired;

        /// <summary>Progress (0..1) of the longest running hold, for UI feedback.</summary>
        public float HoldProgress { get; private set; }
        public PSMoveAction HoldingAction { get; private set; }

        public static Binding[] DefaultBindings()
        {
            return new[]
            {
                new Binding(PSMoveButtons.Move, PSMoveAction.Recenter),
                new Binding(PSMoveButtons.Triangle, PSMoveAction.NextColor),
                new Binding(PSMoveButtons.Square, PSMoveAction.PreviousColor),
                new Binding(PSMoveButtons.Circle, PSMoveAction.IncreaseBrushSize),
                new Binding(PSMoveButtons.Cross, PSMoveAction.DecreaseBrushSize),
                new Binding(PSMoveButtons.Start, PSMoveAction.NextPreset),
                new Binding(PSMoveButtons.Select, PSMoveAction.CycleInputMode),
                new Binding(PSMoveButtons.PS, PSMoveAction.ClearCanvas, 1.0f),
            };
        }

        /// <summary>
        /// Press bindings fire on the button-down edge; hold bindings fire once after being held for holdSeconds.
        /// <paramref name="held"/> = buttons currently down, <paramref name="pressed"/> = new presses this frame.
        /// No allocations after the first call.
        /// </summary>
        public void Process(PSMoveButtons held, PSMoveButtons pressed, float deltaTime, Action<PSMoveAction> handler)
        {
            if (bindings == null) return;
            if (holdTimers == null || holdTimers.Length != bindings.Length)
            {
                holdTimers = new float[bindings.Length];
                holdFired = new bool[bindings.Length];
            }
            HoldProgress = 0f;
            HoldingAction = PSMoveAction.None;
            for (int i = 0; i < bindings.Length; i++)
            {
                var b = bindings[i];
                if (b.action == PSMoveAction.None || b.button == PSMoveButtons.Trigger) continue;
                if (b.holdSeconds <= 0f)
                {
                    if ((pressed & b.button) != 0) handler(b.action);
                    continue;
                }
                bool down = (held & b.button) != 0 || (pressed & b.button) != 0;
                if (!down)
                {
                    holdTimers[i] = 0f;
                    holdFired[i] = false;
                    continue;
                }
                holdTimers[i] += deltaTime;
                if (!holdFired[i])
                {
                    float progress = Mathf.Clamp01(holdTimers[i] / b.holdSeconds);
                    if (progress > HoldProgress)
                    {
                        HoldProgress = progress;
                        HoldingAction = b.action;
                    }
                    if (holdTimers[i] >= b.holdSeconds)
                    {
                        holdFired[i] = true;
                        handler(b.action);
                    }
                }
            }
        }

        /// <summary>Calls <paramref name="handler"/> once per press-binding whose button went down (hold bindings are ignored). No allocations.</summary>
        public void Dispatch(PSMoveButtons pressed, Action<PSMoveAction> handler)
        {
            if (pressed == PSMoveButtons.None || bindings == null) return;
            for (int i = 0; i < bindings.Length; i++)
            {
                var b = bindings[i];
                if (b.action == PSMoveAction.None || b.button == PSMoveButtons.Trigger || b.holdSeconds > 0f) continue;
                if ((pressed & b.button) != 0) handler(b.action);
            }
        }
    }
}
