from pathlib import Path
import shutil

p = Path("Assets/Graffiti/Scripts/Input/SprayController.cs")
s = p.read_text(encoding="utf-8")

if "simulatePSMoveDropout" in s:
    raise SystemExit("Dropout simulation already installed.")

fields = """
        [Header("PS Move Dropout Simulation")]
        public bool simulatePSMoveDropout = false;

        [Range(0.1f, 5f)]
        public float dropoutInterval = 0.7f;

        [Range(0.01f, 2f)]
        public float dropoutDuration = 0.15f;

"""

anchor = "        readonly AerosolBrush brush"

if s.count(anchor) != 1:
    raise SystemExit("Unsupported source version.")

s = s.replace(anchor, fields + anchor, 1)

old = "            HasAim = hasAim;"

new = """
            bool isPSMove = active != null &&
                active.ProviderName.StartsWith("PS Move");

            bool dropout = simulatePSMoveDropout &&
                isPSMove &&
                Mathf.Repeat(
                    Time.unscaledTime,
                    dropoutInterval + dropoutDuration
                ) < dropoutDuration;

            if (dropout)
                hasAim = false;

            HasAim = hasAim;
"""

if s.count(old) != 1:
    raise SystemExit("Input anchor not found.")

s = s.replace(old, new, 1)

shutil.copy2(p, "SprayController_backup.cs")
p.write_text(s, encoding="utf-8")

print("PS Move Dropout Simulation installed.")