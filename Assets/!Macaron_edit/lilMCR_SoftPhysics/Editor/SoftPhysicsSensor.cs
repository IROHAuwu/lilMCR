using UnityEngine;

namespace lilMCR.SoftPhysics
{
    /// <summary>
    /// Gravity sensor geometry: a pendulum tip (sender) seen by one proximity receiver on each chest axis. Proximity is a
    /// ratio, so the reading does not change with the avatar's scale and needs no parameter for it.
    /// </summary>
    internal static class SoftSensor
    {
        public const float Arm = 0.100f, Offset = 0.125f, Radius = 0.250f, Sender = 0.001f;
        public const string Tag = "MCR_SoftGravity";
        public const string ParamX = "MCR_Soft/GX", ParamY = "MCR_Soft/GY", ParamZ = "MCR_Soft/GZ", ParamOne = "MCR_Soft/One";

        /// <summary>Receiver value when the pendulum direction has component u (-1 to 1) along the receiver's axis.</summary>
        public static float Proximity(float u)
        {
            float dist = Mathf.Sqrt(Mathf.Max(0f, Arm * Arm + Offset * Offset - 2f * Arm * Offset * u));
            return 1f - (dist - Sender) / Radius;
        }
    }
}
