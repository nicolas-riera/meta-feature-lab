using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace MetaLab
{
    /// <summary>
    /// MSAA and render scale, applied when the app starts. Changing either one while the app runs recreates the headset's eye
    /// textures, after which URP can freeze or the headset keeps showing an old image next to the new one
    /// (Unity 6000.0.67f1, OpenXR 1.19.1, Quest 3).
    /// </summary>
    public static class StartupDisplay
    {
        private const string MsaaKey = "display.msaa", ScaleKey = "display.scale";
        private static int _msaa = 4;
        private static float _scale = 1;

        /// <summary>What the player picked. Takes effect at the next start.</summary>
        public static int Msaa { get => PlayerPrefs.GetInt(MsaaKey, _msaa); set => PlayerPrefs.SetInt(MsaaKey, value); }
        public static float Scale { get => PlayerPrefs.GetFloat(ScaleKey, _scale); set => PlayerPrefs.SetFloat(ScaleKey, value); }
        public static bool MsaaPending => Msaa != _msaa;
        public static bool ScalePending => Mathf.Abs(Scale - _scale) > 0.01f;

        // Before the render pipeline and the headset display exist.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Apply()
        {
            var asset = (QualitySettings.renderPipeline ? QualitySettings.renderPipeline : GraphicsSettings.defaultRenderPipeline) as UniversalRenderPipelineAsset;
            if (!asset) return;
            // In the editor this would change the asset file.
            if (Lab.IsDevice)
            {
                asset.msaaSampleCount = Msaa is 1 or 2 or 4 ? Msaa : 4;
                asset.renderScale = Mathf.Clamp(Scale, 0.5f, 1.6f);
            }
            _msaa = asset.msaaSampleCount;
            _scale = asset.renderScale;
        }

        public static void Restart()
        {
            PlayerPrefs.Save();
            if (!Lab.IsDevice) { Lab.Toast("Restart the app yourself: this button only works on the headset."); return; }
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            using var name = activity.Call<AndroidJavaObject>("getComponentName");
            using var intents = new AndroidJavaClass("android.content.Intent");
            using var intent = intents.CallStatic<AndroidJavaObject>("makeRestartActivityTask", name);
            activity.Call("startActivity", intent);
            using var process = new AndroidJavaClass("android.os.Process");
            process.CallStatic("killProcess", process.CallStatic<int>("myPid"));
        }
    }
}
