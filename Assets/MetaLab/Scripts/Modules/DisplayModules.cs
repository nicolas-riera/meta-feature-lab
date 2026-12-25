using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace MetaLab
{
    public class DisplayModule : LabModule
    {
        private OVRPlugin.LayerSharpenType _sharpen = OVRPlugin.LayerSharpenType.None;

        public override void Setup()
        {
            Id = "display"; Title = "Display settings"; Category = ModuleCatalog.Display; Kind = ModuleKind.Settings;
            Info = "Refresh rate up to 207 Hz on Quest 3 (Horizon OS 2.7+), render resolution, anti-aliasing, sharpening and color space. The system may cap the rate when the battery is low or the headset is hot. Some headsets show lines or noise at 200 Hz and above: go back to 180 Hz or lower if yours does. Render scale and MSAA change at the next start.";
            Options.Add(new Option { Label = "Refresh rate", Value = () => $"{OVRManager.display?.displayFrequency ?? 0:0} Hz", Change = Refresh });
            Button("Maximum refresh rate preset", MaxRefresh);
            Options.Add(new Option
            {
                Label = "Render scale", Value = () => $"{StartupDisplay.Scale:0.0}{(StartupDisplay.ScalePending ? " (restart)" : "")}",
                Change = d => StartupDisplay.Scale = Mathf.Clamp(Mathf.Round(StartupDisplay.Scale * 10 + d) / 10, 0.5f, 1.6f),
            });
            Choice("MSAA", new[] { 1, 2, 4 }, () => StartupDisplay.Msaa, v => StartupDisplay.Msaa = v,
                v => (v == 1 ? "Off" : v + "x") + (StartupDisplay.MsaaPending ? " (restart)" : ""));
            Button("Restart to apply scale and MSAA", StartupDisplay.Restart);
            EnumChoice("Compositor sharpening", () => _sharpen, v => { _sharpen = v; L.manager.sharpenType = v; });
            Choice("Color space", new[] { OVRManager.ColorSpace.P3, OVRManager.ColorSpace.Rec_709, OVRManager.ColorSpace.Rec_2020, OVRManager.ColorSpace.Quest, OVRManager.ColorSpace.Adobe_RGB, OVRManager.ColorSpace.Unmanaged },
                () => L.manager.colorGamut, v => L.manager.colorGamut = v);
            Toggle("Same image in both eyes", () => L.manager.monoscopic, v => L.manager.monoscopic = v);
            Choice("Compositor tint", new[] { 0, 1, 2, 3 }, () => _tint, v =>
            {
                _tint = v;
                OVRManager.SetColorScaleAndOffset(new[] { Vector4.one, new Vector4(0.35f, 0.35f, 0.35f, 1), new Vector4(1, 0.7f, 0.45f, 1), new Vector4(-1, -1, -1, 1) }[v], v == 3 ? new Vector4(1, 1, 1, 0) : Vector4.zero, false);
            }, i => new[] { "None", "Dimmed", "Warm", "Negative" }[i]);
        }

        private int _tint;
        private float _wanted;

        // Rates the Quest 3 panel accepts since Horizon OS 2.7, tried when the runtime doesn't list them.
        private static readonly float[] Quest3Rates = { 72, 80, 90, 96, 100, 120, 144, 180, 200, 207 };

        private static float[] Rates()
        {
            var listed = OVRManager.display?.displayFrequenciesAvailable ?? System.Array.Empty<float>();
            var all = OVRPlugin.GetSystemHeadsetType() == OVRPlugin.SystemHeadset.Meta_Quest_3 ? listed.Concat(Quest3Rates) : listed;
            return all.Select(r => Mathf.Round(r)).Distinct().OrderBy(r => r).ToArray();
        }

        private void Refresh(int d)
        {
            var rates = Rates();
            if (rates.Length == 0) { Lab.Toast("No refresh rates reported by this device."); return; }
            var now = _wanted > 0 ? _wanted : OVRManager.display.displayFrequency;
            var i = System.Array.FindIndex(rates, r => Mathf.Abs(r - now) < 0.6f);
            Request(rates[((i < 0 ? 0 : i + d) % rates.Length + rates.Length) % rates.Length]);
        }

        private void Request(float rate)
        {
            _wanted = rate;
            OVRManager.display.displayFrequency = rate;
            CancelInvoke(nameof(CheckRate));
            Invoke(nameof(CheckRate), 1);
        }

        private void CheckRate()
        {
            var actual = OVRManager.display.displayFrequency;
            if (Mathf.Abs(actual - _wanted) > 0.6f) Lab.Toast($"The headset refused {_wanted:0} Hz and stays at {actual:0} Hz. Rates above 120 Hz need a Quest 3 on Horizon OS 2.7+, charged and cool.");
            _wanted = 0;
        }

        /// <summary>207 Hz leaves 4.8 ms per frame, so clocks go up and foveation gets stronger.</summary>
        private void MaxRefresh()
        {
            OVRManager.suggestedCpuPerfLevel = OVRManager.ProcessorPerformanceLevel.Boost;
            OVRManager.suggestedGpuPerfLevel = OVRManager.ProcessorPerformanceLevel.Boost;
            OVRManager.foveatedRenderingLevel = OVRManager.FoveatedRenderingLevel.HighTop;
            if (L.IsOn("spacewarp")) L.SetOn(L.Get("spacewarp"), false);
            var rates = Rates();
            if (rates.Length > 0) Request(rates.Last());
        }

        public override void Status(StringBuilder s)
        {
            var rates = OVRManager.display?.displayFrequenciesAvailable;
            s.AppendLine($"Listed by the headset: {(rates != null ? string.Join(", ", rates.Select(r => r.ToString("0"))) : "-")} Hz");
            s.AppendLine($"Eye buffer: {XRSettings.eyeTextureWidth} x {XRSettings.eyeTextureHeight}");
            s.AppendLine($"Frame budget: {1000f / Mathf.Max(1, OVRManager.display?.displayFrequency ?? 72):0.0} ms");
            s.AppendLine($"OpenXR declared: {UnityEngine.XR.OpenXR.OpenXRRuntime.apiVersion}, runtime {UnityEngine.XR.OpenXR.OpenXRRuntime.version}");
            s.AppendLine($"Recommended MSAA: {OVRPlugin.recommendedMSAALevel}x");
            s.AppendLine($"Panel native gamut: {L.manager.nativeColorGamut}");
        }
    }

    public class FoveationModule : LabModule
    {
        private OVRManager.FoveatedRenderingLevel _level = OVRManager.FoveatedRenderingLevel.Low;
        private bool _dynamic;

        public override void Setup()
        {
            Id = "foveation"; Title = "Foveated rendering"; Category = ModuleCatalog.Display; OnByDefault = true;
            Info = "Shades the edges of the lenses at lower resolution to save GPU time. Set High Top and look at the panel from the corner of your eye to spot it. Dynamic only lowers quality when the GPU is busy.";
            EnumChoice("Level", () => _level, v => { _level = v; if (On) OVRManager.foveatedRenderingLevel = v; });
            Toggle("Dynamic", () => _dynamic, v => { _dynamic = v; if (On) OVRManager.useDynamicFoveatedRendering = v; });
        }

        protected override void TurnOn() { OVRManager.foveatedRenderingLevel = _level; OVRManager.useDynamicFoveatedRendering = _dynamic; }
        protected override void TurnOff() { OVRManager.useDynamicFoveatedRendering = false; OVRManager.foveatedRenderingLevel = OVRManager.FoveatedRenderingLevel.Off; }
        public override void Status(StringBuilder s) => s.AppendLine($"Applied level: {OVRManager.foveatedRenderingLevel}").AppendLine($"Eye-tracked version: {YesNo(OVRManager.eyeTrackedFoveatedRenderingSupported)} (needs Quest Pro)");
    }

    public class SpaceWarpModule : LabModule
    {
        public override void Setup()
        {
            Id = "spacewarp"; Title = "Application SpaceWarp"; Category = ModuleCatalog.Display;
            Info = "The app renders every other frame and the headset synthesizes the missing ones from motion vectors and depth. The fps counter should halve while motion stays smooth. Look for ripples around moving things. Meant for 72 to 120 Hz.";
        }

        public override string Unsupported() => Lab.IsDevice && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan ? "needs Vulkan" : null;
        protected override void TurnOn() => OVRManager.SetSpaceWarp(true);
        protected override void TurnOff() => OVRManager.SetSpaceWarp(false);

        public override void Tick()
        {
            for (var i = 0; i < 3; i++)
            {
                var a = Time.time * 1.8f + i * 2.1f;
                Gfx.Sphere(Lab.Tracking.position + new Vector3(Mathf.Cos(a) * 1.2f, 1.4f, 1.6f + Mathf.Sin(a) * 0.4f), 0.07f, Palette.Cycle[i]);
            }
        }

        public override void Status(StringBuilder s)
        {
            s.AppendLine($"Active: {YesNo(OVRManager.GetSpaceWarp())}");
            var mode = OVRPlugin.GetPerfMetricsInt(OVRPlugin.PerfMetrics.Compositor_SpaceWarp_Mode_Int);
            if (mode.HasValue) s.AppendLine($"Compositor mode: {mode}");
        }
    }

    public class PerformanceModule : LabModule
    {
        private int _load;

        public override void Setup()
        {
            Id = "performance"; Title = "Performance monitor"; Category = ModuleCatalog.Display;
            Info = "Live CPU, GPU and compositor timings from the runtime, with CPU and GPU clock hints. Add a stress load to watch foveation, dynamic resolution and SpaceWarp earn their keep.";
            EnumChoice("CPU level", () => OVRManager.suggestedCpuPerfLevel, v => OVRManager.suggestedCpuPerfLevel = v);
            EnumChoice("GPU level", () => OVRManager.suggestedGpuPerfLevel, v => OVRManager.suggestedGpuPerfLevel = v);
            Toggle("Dynamic resolution", () => L.manager.enableDynamicResolution, v => L.manager.enableDynamicResolution = v);
            Slider("Stress load (cubes)", () => _load, v => _load = (int)v, 0, 8000, 1000, "0");
        }

        protected override void TurnOff() => _load = 0;

        public override void Tick()
        {
            for (var i = 0; i < _load; i++)
            {
                float a = i * 2.39996f, r = 2.5f + i % 40 * 0.12f;
                Gfx.Cube(new Vector3(Mathf.Cos(a) * r, 0.3f + i % 23 * 0.14f, Mathf.Sin(a) * r), Quaternion.Euler(0, Time.time * 40 + i, 0), Vector3.one * 0.06f, Palette.Cycle[i % 6]);
            }
        }

        public override void Status(StringBuilder s)
        {
            void F(string label, OVRPlugin.PerfMetrics m, string unit, float scale = 1)
            {
                var v = OVRPlugin.GetPerfMetricsFloat(m);
                s.AppendLine($"{label}: {(v.HasValue ? (v.Value * scale).ToString("0.0") + unit : "-")}");
            }
            F("App CPU", OVRPlugin.PerfMetrics.App_CpuTime_Float, " ms", 1000);
            F("App GPU", OVRPlugin.PerfMetrics.App_GpuTime_Float, " ms", 1000);
            F("Compositor CPU", OVRPlugin.PerfMetrics.Compositor_CpuTime_Float, " ms", 1000);
            F("Compositor GPU", OVRPlugin.PerfMetrics.Compositor_GpuTime_Float, " ms", 1000);
            F("GPU use", OVRPlugin.PerfMetrics.System_GpuUtilPercentage_Float, " %", 100);
            F("CPU use", OVRPlugin.PerfMetrics.System_CpuUtilAveragePercentage_Float, " %", 100);
            F("CPU worst core", OVRPlugin.PerfMetrics.System_CpuUtilWorstPercentage_Float, " %", 100);
            s.AppendLine($"Dropped frames: {OVRPlugin.GetPerfMetricsInt(OVRPlugin.PerfMetrics.Compositor_DroppedFrameCount_Int)?.ToString() ?? "-"}");
            s.AppendLine($"Instances drawn: {Gfx.LastInstanceCount}");
        }
    }

    public class LayersModule : LabModule
    {
        private enum Shape { Quad, Cylinder, Equirect360, Cubemap360 }
        private Shape _shape = Shape.Quad;
        private bool _super, _sharpen;
        private OVROverlay _overlay;
        private Texture2D _chart, _sky;
        private Cubemap _cube;
        private Material _material;

        public override void Setup()
        {
            Id = "layers"; Title = "Compositor layers"; Category = ModuleCatalog.Display;
            Info = "Panels handed straight to the headset compositor skip one resampling step, so they are much sharper. The left chart is a normal quad, the right one a compositor layer. Also tries curved and 360 layers.";
            EnumChoice("Shape", () => _shape, v => { _shape = v; if (On) Build(); });
            Toggle("Supersampling", () => _super, v => { _super = v; if (_overlay) _overlay.useExpensiveSuperSample = v; });
            Toggle("Sharpening", () => _sharpen, v => { _sharpen = v; if (_overlay) _overlay.useExpensiveSharpen = v; });
        }

        protected override void TurnOn()
        {
            _chart = Chart();
            _material = Lab.Unlit(Color.white, _chart);
            var quad = Own(Gfx.Quad("EyeBufferChart", _material));
            quad.transform.position = Lab.InFront(1.2f, -1.05f, 0.05f);
            quad.transform.localScale = Vector3.one * 0.5f;
            Lab.FaceHead(quad.transform);
            var label = Own(Lab.Label("Normal quad", quad.transform.position + Vector3.up * 0.3f, 0.5f));
            Lab.FaceHead(label.transform);
            Build();
        }

        private void Build()
        {
            if (_overlay) DestroyImmediate(_overlay.gameObject);
            var go = Own(new GameObject("Layer"));
            go.SetActive(false);
            _overlay = go.AddComponent<OVROverlay>();
            _overlay.useExpensiveSuperSample = _super;
            _overlay.useExpensiveSharpen = _sharpen;
            _overlay.noDepthBufferTesting = true;
            Texture tex = _chart;
            switch (_shape)
            {
                case Shape.Quad:
                case Shape.Cylinder:
                    _overlay.currentOverlayShape = _shape == Shape.Quad ? OVROverlay.OverlayShape.Quad : OVROverlay.OverlayShape.Cylinder;
                    _overlay.currentOverlayType = OVROverlay.OverlayType.Overlay;
                    go.transform.position = _shape == Shape.Quad ? Lab.InFront(1.2f, 1.05f, 0.05f) : Lab.InFront(0.2f, 0.4f, 0.55f);
                    Lab.FaceHead(go.transform);
                    go.transform.localScale = _shape == Shape.Quad ? Vector3.one * 0.5f : new Vector3(1.2f, 0.5f, 1.4f);
                    break;
                case Shape.Equirect360:
                    _overlay.currentOverlayShape = OVROverlay.OverlayShape.Equirect;
                    _overlay.currentOverlayType = OVROverlay.OverlayType.Underlay;
                    tex = _sky ? _sky : _sky = Sky();
                    break;
                case Shape.Cubemap360:
                    _overlay.currentOverlayShape = OVROverlay.OverlayShape.Cubemap;
                    _overlay.currentOverlayType = OVROverlay.OverlayType.Underlay;
                    tex = _cube ? _cube : _cube = Cube();
                    break;
            }
            _overlay.textures = new[] { tex, tex };
            go.SetActive(true);
        }

        protected override void TurnOff()
        {
            foreach (var o in new Object[] { _chart, _sky, _cube, _material }) if (o) Destroy(o);
            _chart = _sky = null; _cube = null;
        }

        private static Texture2D Chart()
        {
            const int n = 1024;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, true) { anisoLevel = 4 };
            var px = new Color32[n * n];
            for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                float u = (x - n / 2f) / (n / 2f), v = (y - n / 2f) / (n / 2f), r = Mathf.Sqrt(u * u + v * v);
                bool on;
                if (r < 0.7f) on = Mathf.Sin(Mathf.Atan2(v, u) * 48) > 0;
                else if (Mathf.Abs(u) > Mathf.Abs(v)) on = y / (2 + x / 128) % 2 == 0;
                else on = x / (2 + y / 128) % 2 == 0;
                px[y * n + x] = on ? new Color32(245, 248, 255, 255) : new Color32(12, 16, 28, 255);
            }
            t.SetPixels32(px);
            t.Apply(true);
            return t;
        }

        private static Color SkyColor(Vector3 d)
        {
            var c = Color.Lerp(new Color(0.9f, 0.45f, 0.35f), new Color(0.06f, 0.08f, 0.3f), Mathf.Clamp01(d.y * 1.4f + 0.15f));
            if (d.y < 0) c = Color.Lerp(new Color(0.12f, 0.08f, 0.2f), c, Mathf.Exp(d.y * 9));
            var line = Mathf.Abs(Mathf.Repeat(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 15) - 7.5f) > 7.38f || Mathf.Abs(Mathf.Repeat(Mathf.Asin(Mathf.Clamp(d.y, -1, 1)) * Mathf.Rad2Deg, 15) - 7.5f) > 7.38f;
            c = line ? Color.Lerp(c, Color.white, 0.35f) : c;
            c.a = 1;
            return c;
        }

        private static Texture2D Sky()
        {
            const int w = 2048, h = 1024;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var px = new Color[w * h];
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                float lat = (y / (h - 1f) - 0.5f) * Mathf.PI, lon = (x / (w - 1f) - 0.5f) * 2 * Mathf.PI;
                px[y * w + x] = SkyColor(new Vector3(Mathf.Cos(lat) * Mathf.Sin(lon), Mathf.Sin(lat), Mathf.Cos(lat) * Mathf.Cos(lon)));
            }
            t.SetPixels(px);
            t.Apply(false);
            return t;
        }

        private static Cubemap Cube()
        {
            const int n = 512;
            var cube = new Cubemap(n, TextureFormat.RGBA32, false);
            var px = new Color[n * n];
            for (var f = 0; f < 6; f++)
            {
                for (var y = 0; y < n; y++)
                for (var x = 0; x < n; x++)
                {
                    float a = 2 * (x + 0.5f) / n - 1, b = 1 - 2 * (y + 0.5f) / n;
                    var d = (CubemapFace)f switch
                    {
                        CubemapFace.PositiveX => new Vector3(1, b, -a),
                        CubemapFace.NegativeX => new Vector3(-1, b, a),
                        CubemapFace.PositiveY => new Vector3(a, 1, -b),
                        CubemapFace.NegativeY => new Vector3(a, -1, b),
                        CubemapFace.PositiveZ => new Vector3(a, b, 1),
                        _ => new Vector3(-a, b, -1),
                    };
                    px[y * n + x] = SkyColor(d.normalized);
                }
                cube.SetPixels(px, (CubemapFace)f);
            }
            cube.Apply(false);
            return cube;
        }

        public override void Status(StringBuilder s) => s.AppendLine($"Layer visible: {YesNo(_overlay && _overlay.isOverlayVisible)}").AppendLine("The 360 layers replace passthrough while they are on.");
    }
}
