using System.Collections.Generic;
using UnityEngine;

namespace Graffiti.Calibration
{
    /// <summary>
    /// Scene component holding the solver configuration. The mathematics live in the pure, unit-tested
    /// <see cref="CanvasCalibrationSolver"/>; this component only runs on demand (never per frame).
    /// </summary>
    public class CalibrationSolver : MonoBehaviour
    {
        public SolverSettings settings = new SolverSettings();

        public int SolveCount { get; private set; }
        public float LastSolveMilliseconds { get; private set; }

        void OnValidate() => settings.Validate();

        public CalibrationResult SolvePoints(List<CalibrationObservation> obs, float width, float height) => Timed(() => CanvasCalibrationSolver.SolvePoints(obs, width, height, settings));

        public CalibrationResult SolveRays(List<CalibrationObservation> obs, float width, float height, CanvasPose? init = null) => Timed(() => CanvasCalibrationSolver.SolveRays(obs, width, height, settings, init));

        CalibrationResult Timed(System.Func<CalibrationResult> f)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var r = f();
            LastSolveMilliseconds = (float)sw.Elapsed.TotalMilliseconds;
            SolveCount++;
            return r;
        }
    }
}
