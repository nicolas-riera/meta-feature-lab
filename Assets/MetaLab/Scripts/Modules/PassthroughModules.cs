using System.Linq;
using System.Text;
using Meta.XR;
using UnityEngine;

namespace MetaLab
{
    public class PassthroughModule : LabModule
    {
        public override void Setup()
        {
            Id = "passthrough"; Title = "Color passthrough"; Category = ModuleCatalog.Passthrough; OnByDefault = true;
            Info = "The real world behind everything, composited by the headset as an underlay layer. Most mixed reality features need it.";
            Slider("Opacity", () => L.passthrough.textureOpacity, v => L.passthrough.textureOpacity = v, 0, 1, 0.1f);
            Slider("Red gain", () => L.passthrough.colorScale.x, v => Scale(0, v), 0, 2, 0.1f);
            Slider("Green gain", () => L.passthrough.colorScale.y, v => Scale(1, v), 0, 2, 0.1f);
            Slider("Blue gain", () => L.passthrough.colorScale.z, v => Scale(2, v), 0, 2, 0.1f);
        }

        private static void Scale(int channel, float value)
        {
            var s = L.passthrough.colorScale;
            s[channel] = value;
            L.passthrough.overridePerLayerColorScaleAndOffset = true;
            L.passthrough.colorScale = s;
        }

        protected override void TurnOn() { L.manager.isInsightPassthroughEnabled = true; L.passthrough.hidden = false; }
        protected override void TurnOff() { L.passthrough.hidden = true; L.manager.isInsightPassthroughEnabled = false; }

        public override void Status(StringBuilder s)
        {
            var caps = OVRManager.GetPassthroughCapabilities();
            s.AppendLine($"Running: {YesNo(OVRManager.IsInsightPassthroughInitialized())}");
            s.AppendLine($"Color supported: {YesNo(caps != null && caps.SupportsColorPassthrough)}");
            s.AppendLine($"Max color LUT: {(caps != null ? caps.MaxColorLutResolution : 0)}^3");
            s.AppendLine($"System suggests MR start: {YesNo(OVRManager.IsPassthroughRecommended())}");
        }
    }

    public class PassthroughStyleModule : LabModule
    {
        private enum Look { Edges, Thermal, NightVision, Posterized, BlackAndWhite, Vivid, LutTealOrange, LutInverted, LutChannelSwap, LutMorph }
        private Look _look = Look.Edges;
        private float _brightness, _contrast, _saturation = 0.6f;
        private int _edge;
        private OVRPassthroughColorLut _lutA, _lutB;

        public override void Setup()
        {
            Id = "style"; Title = "Reality filters"; Category = ModuleCatalog.Passthrough; Requires = new[] { "passthrough" };
            Info = "Restyles the real world in real time: neon edges, gradient color maps, brightness/contrast/saturation, and 3D color LUTs, including blending between two LUTs.";
            EnumChoice("Look", () => _look, v => { _look = v; if (On) Apply(); });
            Choice("Edge color", new[] { 0, 1, 2, 3, 4, 5 }, () => _edge, v => { _edge = v; if (On) Apply(); }, i => new[] { "Cyan", "Orange", "Violet", "Green", "Red", "Blue" }[i]);
            Slider("Brightness", () => _brightness, v => { _brightness = v; if (On) Apply(); }, -1, 1, 0.1f);
            Slider("Contrast", () => _contrast, v => { _contrast = v; if (On) Apply(); }, -1, 1, 0.1f);
            Slider("Saturation", () => _saturation, v => { _saturation = v; if (On) Apply(); }, -1, 1, 0.1f);
        }

        protected override void TurnOn() => Apply();

        protected override void TurnOff()
        {
            L.passthrough.edgeRenderingEnabled = false;
            L.passthrough.DisableColorMap();
            DisposeLuts();
        }

        private void DisposeLuts() { _lutA?.Dispose(); _lutB?.Dispose(); _lutA = _lutB = null; }

        private void Apply()
        {
            var p = L.passthrough;
            p.edgeRenderingEnabled = _look == Look.Edges;
            p.edgeColor = Palette.Cycle[_edge];
            p.DisableColorMap();
            DisposeLuts();
            switch (_look)
            {
                case Look.Edges: p.SetBrightnessContrastSaturation(-0.45f, 0.1f, -1); break;
                case Look.Thermal: p.SetColorMap(Map((0, "#05021F"), (0.25f, "#5B0F87"), (0.5f, "#E0402F"), (0.75f, "#FFB31A"), (1, "#FFFFD0"))); break;
                case Look.NightVision: p.SetColorMap(Map((0, "#000A02"), (0.5f, "#1C9A32"), (1, "#D8FFD0"))); break;
                case Look.Posterized: p.SetColorMapControls(0.25f, _brightness, 0.6f); break;
                case Look.BlackAndWhite: p.SetColorMapControls(_contrast, _brightness, 0); break;
                case Look.Vivid: p.SetBrightnessContrastSaturation(_brightness, _contrast, _saturation); break;
                case Look.LutTealOrange: p.SetColorLut(_lutA = Lut(TealOrange)); break;
                case Look.LutInverted: p.SetColorLut(_lutA = Lut(c => new Color(1 - c.r, 1 - c.g, 1 - c.b))); break;
                case Look.LutChannelSwap: p.SetColorLut(_lutA = Lut(c => new Color(c.b, c.r, c.g))); break;
                case Look.LutMorph: p.SetColorLut(_lutA = Lut(TealOrange), _lutB = Lut(c => new Color(c.g, c.b, c.r)), 0); break;
            }
        }

        private static Color TealOrange(Color c)
        {
            var l = c.grayscale;
            var t = Color.Lerp(new Color(0.0f, 0.35f, 0.42f), new Color(1f, 0.72f, 0.42f), l);
            return Color.Lerp(c, t * (0.35f + l), 0.62f);
        }

        private static Color[] Map(params (float t, string hex)[] keys)
        {
            var g = new Color[256];
            for (var i = 0; i < 256; i++)
            {
                var x = i / 255f;
                var k = 1;
                while (k < keys.Length - 1 && keys[k].t < x) k++;
                ColorUtility.TryParseHtmlString(keys[k - 1].hex, out var a);
                ColorUtility.TryParseHtmlString(keys[k].hex, out var b);
                g[i] = Color.Lerp(a, b, Mathf.InverseLerp(keys[k - 1].t, keys[k].t, x));
            }
            return g;
        }

        private static OVRPassthroughColorLut Lut(System.Func<Color, Color> f)
        {
            const int n = 16;
            var colors = new Color[n * n * n];
            for (var b = 0; b < n; b++)
            for (var g = 0; g < n; g++)
            for (var r = 0; r < n; r++)
                colors[r + g * n + b * n * n] = f(new Color(r, g, b) / (n - 1f));
            return new OVRPassthroughColorLut(colors, OVRPassthroughColorLut.ColorChannels.Rgb);
        }

        public override void Tick()
        {
            if (_look == Look.LutMorph && _lutA != null && _lutB != null)
                L.passthrough.SetColorLut(_lutA, _lutB, Mathf.PingPong(Time.time * 0.4f, 1));
        }

        public override void Status(StringBuilder s) => s.AppendLine($"Active look: {Nice(_look.ToString())}").AppendLine("Brightness, contrast and saturation apply to the Vivid, Posterized and Black And White looks.");
    }

    public class VrWorldModule : LabModule
    {
        private Material _grid;
        private GameObject _world;

        public override void Setup()
        {
            Id = "vrworld"; Title = "Virtual world"; Category = ModuleCatalog.Passthrough;
            Info = "Covers the real world with a simple virtual environment, so you can compare full VR with mixed reality and cut windows into it.";
        }

        protected override void TurnOn()
        {
            _world = Own(new GameObject("World"));
            _grid = new Material(Lab.FindShader("MetaLab/Grid"));
            _grid.SetColor("_BaseColor", new Color(0.02f, 0.03f, 0.07f, 1));
            _grid.SetColor("_LineColor", new Color(0.16f, 0.45f, 0.75f, 1));
            _grid.SetFloat("_Cell", 1);
            _grid.SetFloat("_Fade", 18);
            var floor = Gfx.Quad("Floor", _grid, _world.transform);
            floor.transform.rotation = Quaternion.Euler(90, 0, 0);
            floor.transform.localScale = Vector3.one * 60;
            floor.transform.position = new Vector3(0, -0.01f, 0);
        }

        protected override void TurnOff() { if (_grid) Destroy(_grid); }

        public override void Tick()
        {
            for (var i = 0; i < 14; i++)
            {
                var a = i / 14f * Mathf.PI * 2;
                var h = 1.5f + Mathf.PerlinNoise(i * 3.1f, 0) * 5;
                Gfx.Cube(new Vector3(Mathf.Cos(a) * 9, h / 2, Mathf.Sin(a) * 9), Quaternion.Euler(0, -a * Mathf.Rad2Deg, 0), new Vector3(1.1f, h, 1.1f),
                    Color.Lerp(new Color(0.12f, 0.2f, 0.42f), Palette.Violet * 0.7f, Mathf.PerlinNoise(i, 2)));
            }
        }
    }

    public class PassthroughWindowModule : LabModule
    {
        private Material _rect, _round;
        private Transform _window, _left, _right;
        private bool _hands = true;
        private float _size = 0.32f;

        public override void Setup()
        {
            Id = "window"; Title = "Windows to reality"; Category = ModuleCatalog.Passthrough; Requires = new[] { "passthrough", "vrworld" };
            Info = "Selective passthrough: cuts holes in the virtual world. A window you can grab and move, plus a soft bubble around each hand so you can see the real thing you reach for.";
            Toggle("Hand bubbles", () => _hands, v => _hands = v);
            Slider("Bubble size (m)", () => _size, v => _size = v, 0.1f, 0.8f, 0.05f);
        }

        protected override void TurnOn()
        {
            var shader = Lab.FindShader("MetaLab/PassthroughHole");
            _rect = new Material(shader);
            _round = new Material(shader) { renderQueue = 2901 };
            _round.SetFloat("_Round", 1);
            _round.SetFloat("_Soft", 0.35f);
            _window = Own(Gfx.Quad("Window", _rect)).transform;
            _window.position = Lab.InFront(1.5f, 0.9f, 0);
            _window.localScale = new Vector3(0.8f, 1.1f, 1);
            Lab.FaceHead(_window);
            _window.gameObject.AddComponent<BoxCollider>().size = new Vector3(1, 1, 0.02f);
            _window.gameObject.AddComponent<Grabbable>().KeepUpright = true;
            _left = Own(Gfx.Quad("BubbleL", _round)).transform;
            _right = Own(Gfx.Quad("BubbleR", _round)).transform;
        }

        protected override void TurnOff() { if (_rect) Destroy(_rect); if (_round) Destroy(_round); }

        public override void Tick()
        {
            var s = _window.localScale;
            Gfx.WireBox(_window.position, _window.rotation, new Vector3(s.x, s.y, 0.01f), 0.006f, Palette.Orange);
            Bubble(_left, L.Pointers[0]);
            Bubble(_right, L.Pointers[1]);
        }

        private void Bubble(Transform t, Pointer p)
        {
            t.gameObject.SetActive(_hands && (p.Valid || p.HandActive));
            t.position = p.Grip;
            t.localScale = Vector3.one * _size;
            Lab.FaceHead(t, false);
        }
    }

    public class CameraAccessModule : LabModule
    {
        private enum Eyes { Left, Right, Both }
        private Eyes _eyes = Eyes.Left;
        private bool _aligned = true;
        private readonly Transform[] _screens = new Transform[2];
        private readonly Material[] _materials = new Material[2];
        private Color _picked;
        private float _nextPick;
        private bool _frozen;

        public override void Setup()
        {
            Id = "camera"; Title = "Camera access"; Category = ModuleCatalog.Passthrough;
            Requires = new[] { "passthrough" }; Permissions = new[] { MetaLab.Permissions.Camera };
            Info = "Raw frames from the headset's front RGB cameras (Passthrough Camera API), with lens intrinsics and pose. The base for on-device computer vision. The color at the image center is sampled live.";
            EnumChoice("Cameras", () => _eyes, v => { _eyes = v; if (On) Enable(); });
            Toggle("Align with the world", () => _aligned, v => { _aligned = v; if (On && !v) PlaceScreens(); });
            Toggle("Freeze frame", () => _frozen, v => _frozen = v);
        }

        public override string Unsupported() => PassthroughCameraAccess.IsSupported ? null : "needs a Quest 3 / 3S with Horizon OS v74+";

        protected override void TurnOn()
        {
            for (var i = 0; i < 2; i++)
            {
                _materials[i] = Lab.Unlit(new Color(1, 1, 1, 0.85f));
                _screens[i] = Own(Gfx.Quad("CameraScreen", _materials[i])).transform;
                _screens[i].gameObject.AddComponent<BoxCollider>().size = new Vector3(1, 1, 0.02f);
                _screens[i].gameObject.AddComponent<Grabbable>().KeepUpright = true;
            }
            PlaceScreens();
            Enable();
        }

        private void PlaceScreens()
        {
            for (var i = 0; i < 2; i++)
            {
                _screens[i].position = Lab.InFront(1.2f, i == 0 ? -0.95f : 0.95f, 0.05f);
                _screens[i].localScale = new Vector3(0.64f, 0.48f, 1);
                Lab.FaceHead(_screens[i]);
            }
        }

        private void Enable()
        {
            L.cameraLeft.enabled = _eyes != Eyes.Right;
            L.cameraRight.enabled = _eyes != Eyes.Left;
        }

        protected override void TurnOff()
        {
            L.cameraLeft.enabled = L.cameraRight.enabled = false;
            foreach (var m in _materials) if (m) Destroy(m);
        }

        public override void Tick()
        {
            for (var i = 0; i < 2; i++)
            {
                var cam = i == 0 ? L.cameraLeft : L.cameraRight;
                var show = cam.enabled && cam.IsPlaying;
                _screens[i].gameObject.SetActive(show);
                if (!show || _frozen) continue;
                _materials[i].SetTexture("_BaseMap", cam.GetTexture());
                if (_aligned)
                {
                    // Place the image where the camera actually looked, scaled by its real field of view.
                    const float distance = 1.6f; // Behind the panel, at its real angular size so it lines up with reality.
                    var pose = cam.GetCameraPose();
                    Vector3 a = cam.ViewportPointToRay(new Vector2(0, 0.5f)).direction, b = cam.ViewportPointToRay(new Vector2(1, 0.5f)).direction;
                    Vector3 c = cam.ViewportPointToRay(new Vector2(0.5f, 0)).direction, d = cam.ViewportPointToRay(new Vector2(0.5f, 1)).direction;
                    var width = 2 * Mathf.Tan(Vector3.Angle(a, b) * 0.5f * Mathf.Deg2Rad) * distance;
                    var height = 2 * Mathf.Tan(Vector3.Angle(c, d) * 0.5f * Mathf.Deg2Rad) * distance;
                    var centre = cam.ViewportPointToRay(new Vector2(0.5f, 0.5f));
                    _screens[i].SetPositionAndRotation(centre.origin + centre.direction * distance, pose.rotation);
                    _screens[i].localScale = new Vector3(width, height, 1);
                }
                if (Time.time < _nextPick) continue;
                _nextPick = Time.time + 0.5f;
                var pixels = cam.GetColors();
                if (pixels.IsCreated && pixels.Length > 0)
                    _picked = pixels[Mathf.Clamp(cam.CurrentResolution.x * (cam.CurrentResolution.y / 2) + cam.CurrentResolution.x / 2, 0, pixels.Length - 1)];
            }
        }

        public override void Status(StringBuilder s)
        {
            foreach (var cam in new[] { L.cameraLeft, L.cameraRight })
            {
                if (!cam.enabled) continue;
                s.AppendLine($"<b>{cam.CameraPosition}</b>: playing {YesNo(cam.IsPlaying)}  {cam.CurrentResolution.x}x{cam.CurrentResolution.y}");
                if (!cam.IsPlaying) continue;
                s.AppendLine($"Focal {cam.Intrinsics.FocalLength.x:0}, {cam.Intrinsics.FocalLength.y:0} px");
                s.AppendLine($"Center {cam.Intrinsics.PrincipalPoint.x:0}, {cam.Intrinsics.PrincipalPoint.y:0}");
            }
            var hex = ColorUtility.ToHtmlStringRGB(_picked);
            s.AppendLine($"Center color: <color=#{hex}>#####</color> #{hex}");
        }
    }

    public class BoundaryModule : LabModule
    {
        private Vector3[] _outline;

        public override void Setup()
        {
            Id = "boundary"; Title = "Boundaryless"; Category = ModuleCatalog.Passthrough; Requires = new[] { "passthrough" }; Conflicts = new[] { "vrworld", "window" };
            Info = "Asks the system to hide the guardian boundary so you can walk anywhere. The system only allows it while passthrough is visible. Mind your surroundings.";
        }

        protected override void TurnOn()
        {
            L.manager.shouldBoundaryVisibilityBeSuppressed = true;
            _outline = OVRManager.boundary != null && OVRManager.boundary.GetConfigured() ? OVRManager.boundary.GetGeometry(OVRBoundary.BoundaryType.PlayArea) : null;
        }

        protected override void TurnOff() => L.manager.shouldBoundaryVisibilityBeSuppressed = false;

        public override void Tick()
        {
            if (_outline == null) return;
            for (var i = 0; i < _outline.Length; i++)
                Gfx.Line(Lab.Tracking.TransformPoint(_outline[i]), Lab.Tracking.TransformPoint(_outline[(i + 1) % _outline.Length]), 0.006f, Palette.Green);
        }

        public override void Status(StringBuilder s)
        {
            s.AppendLine($"Boundary hidden: {YesNo(L.manager.isBoundaryVisibilitySuppressed)}");
            if (OVRManager.boundary == null) return;
            s.AppendLine($"Boundary configured: {YesNo(OVRManager.boundary.GetConfigured())}");
            var d = OVRManager.boundary.GetDimensions(OVRBoundary.BoundaryType.PlayArea);
            s.AppendLine($"Play area: {d.x:0.0} x {d.z:0.0} m");
        }
    }
}
