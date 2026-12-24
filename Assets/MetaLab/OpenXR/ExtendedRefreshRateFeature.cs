using UnityEngine.XR.OpenXR.Features;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.XR.OpenXR.Features;
#endif

namespace MetaLab
{
    /// <summary>
    /// Declares OpenXR 1.1.63 to xrCreateInstance. Horizon OS only lists 96, 100 and 144-207 Hz for apps that declare
    /// patch 63 or later, while Unity's OpenXR plugin 1.19.1 declares 1.1.62.
    /// </summary>
#if UNITY_EDITOR
    [OpenXRFeature(
        UiName = "Extended refresh rates (OpenXR 1.1.63)",
        BuildTargetGroups = new[] { BuildTargetGroup.Android, BuildTargetGroup.Standalone },
        Company = "Meta Feature Lab",
        Desc = "Raises the declared OpenXR API version so Quest 3 lists refresh rates up to 207 Hz.",
        Version = "1.0.0",
        TargetOpenXRApiVersion = "1.1.63",
        FeatureId = FeatureId)]
#endif
    public class ExtendedRefreshRateFeature : OpenXRFeature
    {
        public const string FeatureId = "com.metafeaturelab.extendedrefreshrate";
    }
}
