using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Oculus.Haptics;
using UnityEngine;

namespace MetaLab
{
    public class ControllerModule : LabModule
    {
        private bool _vectors = true, _trail = true, _models = true;
        private readonly Queue<Vector3>[] _trails = { new(), new() };

        public override void Setup()
        {
            Id = "controllers"; Title = "Controller inspector"; Category = ModuleCatalog.Controllers; OnByDefault = true;
            Info = "Every sensor in your controllers, live. Touch Pro only: thumb-rest force, stylus tip force, trigger curl and slide. Touch Plus and Pro: proximity sensing before you touch.";
            Toggle("Controller models", () => _models, v => { _models = v; Models(On && v); });
            Toggle("Motion trails", () => _trail, v => _trail = v);
            Toggle("Velocity arrows", () => _vectors, v => _vectors = v);
        }

        private static void Models(bool show) { foreach (var g in L.controllerModels) if (g) g.SetActive(show); }
        protected override void TurnOn() => Models(_models);
        protected override void TurnOff() { Models(false); foreach (var t in _trails) t.Clear(); }

        public override void Tick()
        {
            foreach (var p in L.Pointers)
            {
                var trail = _trails[p.Right ? 1 : 0];
                if (!p.Valid || p.IsHand) { trail.Clear(); continue; }
                if (_trail)
                {
                    trail.Enqueue(p.Origin);
                    while (trail.Count > 40) trail.Dequeue();
                    var previous = Vector3.zero;
                    var i = 0;
                    foreach (var q in trail)
                    {
                        if (i > 0 && (q - previous).sqrMagnitude > 1e-6f) Gfx.Line(previous, q, 0.0015f * i / 40f, p.Right ? Palette.Orange : Palette.Cyan);
                        previous = q;
                        i++;
                    }
                }
                if (!_vectors) continue;
                var v = Lab.Tracking.TransformVector(OVRInput.GetLocalControllerVelocity(p.Controller));
                if (v.magnitude > 0.15f) Gfx.Line(p.Origin, p.Origin + v * 0.12f, 0.003f, Palette.Green);
            }
        }

        public override void Status(StringBuilder s)
        {
            foreach (var p in L.Pointers)
            {
                var c = p.Controller;
                var profile = OVRInput.GetCurrentInteractionProfile(p.Side);
                s.AppendLine($"<b>{(p.Right ? "Right" : "Left")}</b> {Nice(profile.ToString())}");
                if (!OVRInput.IsControllerConnected(c)) { s.AppendLine("not connected"); continue; }
                float A(OVRInput.Axis1D a) => OVRInput.Get(a, c);
                s.AppendLine($"Trigger {Bar(A(OVRInput.Axis1D.PrimaryIndexTrigger), 10)}  Grip {Bar(A(OVRInput.Axis1D.PrimaryHandTrigger), 10)}");
                s.AppendLine($"Curl    {Bar(A(OVRInput.Axis1D.PrimaryIndexTriggerCurl), 10)}  Slide {Bar(A(OVRInput.Axis1D.PrimaryIndexTriggerSlide), 10)}");
                s.AppendLine($"Thumb rest {Bar(A(OVRInput.Axis1D.PrimaryThumbRestForce), 10)}");
                s.AppendLine($"Stylus tip {Bar(A(OVRInput.Axis1D.PrimaryStylusForce), 10)}  Trig. force {A(OVRInput.Axis1D.PrimaryIndexTriggerForce):0.00}");
                var stick = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, c);
                s.AppendLine($"Stick {stick.x:0.00}, {stick.y:0.00}");
                s.AppendLine($"Near: index {YesNo(OVRInput.Get(OVRInput.NearTouch.PrimaryIndexTrigger, c))} thumb {YesNo(OVRInput.Get(OVRInput.NearTouch.PrimaryThumbButtons, c))}");
                var pressed = string.Join(" ", new[] { OVRInput.Button.One, OVRInput.Button.Two, OVRInput.Button.PrimaryThumbstick }.Where(b => OVRInput.Get(b, c)).Select(b => b.ToString()));
                var touched = string.Join(" ", new[] { OVRInput.Touch.One, OVRInput.Touch.Two, OVRInput.Touch.PrimaryThumbstick, OVRInput.Touch.PrimaryThumbRest, OVRInput.Touch.PrimaryIndexTrigger }.Where(b => OVRInput.Get(b, c)).Select(b => b.ToString().Replace("Primary", "")));
                s.AppendLine($"Pressed: {pressed}").AppendLine($"Touched: {touched}");
            }
        }
    }

    public class HapticsModule : LabModule
    {
        private float _frequency = 0.5f, _amplitude = 0.8f;
        private bool _right = true;
        private string _last = "-";
        private Coroutine _running;
        private OVRInput.Controller C => _right ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch;

        public override void Setup()
        {
            Id = "haptics"; Title = "Haptics lab"; Category = ModuleCatalog.Controllers; Kind = ModuleKind.Settings;
            Info = "Every haptic channel the SDK exposes. Touch Pro has three motors, so index and thumb buzz separately from the grip. PCM drives the actuator with a raw waveform, like a tiny speaker.";
            Choice("Controller", new[] { true, false }, () => _right, v => _right = v, v => v ? "Right" : "Left");
            Slider("Amplitude", () => _amplitude, v => _amplitude = v, 0.1f, 1, 0.1f);
            Slider("Frequency", () => _frequency, v => _frequency = v, 0, 1, 0.1f);
            Button("Whole grip", () => Localized(OVRInput.HapticsLocation.Hand));
            Button("Index motor (Pro)", () => Localized(OVRInput.HapticsLocation.Index));
            Button("Thumb motor (Pro)", () => Localized(OVRInput.HapticsLocation.Thumb));
            Button("Travel: grip > thumb > index", () => Play(Travel()));
            Button("Amplitude envelope: heartbeat", Envelope);
            Button("PCM: laser sweep", () => Pcm(true));
            Button("PCM: drum hit", () => Pcm(false));
            Button("Parametric: ramp and taps", Parametric);
        }

        private void Play(IEnumerator routine)
        {
            if (_running != null) StopCoroutine(_running);
            _running = StartCoroutine(routine);
        }

        private void Localized(OVRInput.HapticsLocation location) { _last = $"{location} motor"; Play(Buzz(location, 0.4f)); }

        private IEnumerator Buzz(OVRInput.HapticsLocation location, float seconds)
        {
            var c = C;
            OVRInput.SetControllerLocalizedVibration(location, _frequency, _amplitude, c);
            yield return new WaitForSeconds(seconds);
            OVRInput.SetControllerLocalizedVibration(location, 0, 0, c);
        }

        private IEnumerator Travel()
        {
            _last = "travel";
            for (var i = 0; i < 3; i++)
                foreach (var l in new[] { OVRInput.HapticsLocation.Hand, OVRInput.HapticsLocation.Thumb, OVRInput.HapticsLocation.Index })
                    yield return Buzz(l, 0.13f);
        }

        private void Envelope()
        {
            var samples = new float[250];
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / 250f;
                samples[i] = _amplitude * Mathf.Clamp01(Mathf.Exp(-Mathf.Pow((t - 0.15f) * 22, 2)) + 0.7f * Mathf.Exp(-Mathf.Pow((t - 0.38f) * 22, 2)));
            }
            OVRInput.SetControllerHapticsAmplitudeEnvelope(new OVRInput.HapticsAmplitudeEnvelopeVibration { Samples = samples, SamplesCount = samples.Length, Duration = 0.9f }, C);
            _last = "amplitude envelope, 250 points";
        }

        private void Pcm(bool sweep)
        {
            var rate = OVRInput.GetControllerSampleRateHz(C);
            if (rate <= 0) rate = 2000;
            var n = Mathf.Min((int)(rate * 0.45f), 4000);
            var samples = new float[n];
            var phase = 0f;
            for (var i = 0; i < n; i++)
            {
                var t = i / (float)n;
                phase += 2 * Mathf.PI * (sweep ? Mathf.Lerp(420, 60, t) : Mathf.Lerp(170, 55, Mathf.Sqrt(t))) / rate;
                samples[i] = _amplitude * Mathf.Sin(phase) * (sweep ? 1 - t : Mathf.Exp(-t * 7));
            }
            var used = OVRInput.SetControllerHapticsPcm(new OVRInput.HapticsPcmVibration { Samples = samples, SamplesCount = n, SampleRateHz = rate, Append = false }, C);
            _last = $"PCM at {rate:0} Hz, {used}/{n} samples accepted";
        }

        private void Parametric()
        {
            const long ms = 1_000_000;
            OVRInput.SetControllerHapticsParametric(new OVRInput.HapticsParametricVibration
            {
                AmplitudePoints = new[] { Point(0, 0), Point(400 * ms, _amplitude), Point(600 * ms, 0), Point(1000 * ms, 0) },
                FrequencyPoints = new[] { Point(0, 0.1f), Point(600 * ms, 1), Point(1000 * ms, 0.5f) },
                Transients = new[] { Tap(700 * ms), Tap(800 * ms), Tap(900 * ms) },
                MinFrequencyHz = 0,
                MaxFrequencyHz = 0,
                StreamFrameType = OVRInput.HapticsParametricStreamFrameType.None,
            }, C);
            var caps = OVRInput.GetControllerParametricProperties(C);
            _last = $"parametric, {caps.MinFrequencyHz:0}-{caps.MaxFrequencyHz:0} Hz";
        }

        private static OVRInput.HapticsParametricPoint Point(long time, float value) => new() { Time = time, Value = value };
        private OVRInput.HapticsParametricTransient Tap(long time) => new() { Time = time, Amplitude = _amplitude, Frequency = 0.8f };

        public override void Status(StringBuilder s)
        {
            foreach (var p in L.Pointers) s.AppendLine($"{(p.Right ? "Right" : "Left")}: {Nice(OVRInput.GetCurrentInteractionProfile(p.Side).ToString())}, PCM {OVRInput.GetControllerSampleRateHz(p.Controller):0} Hz");
            s.AppendLine($"Last effect: {_last}");
        }
    }

    public class HapticClipsModule : LabModule
    {
        private HapticClipPlayer _player;
        private int _index;
        private float _amplitude = 1, _shift;
        private bool _loop;
        private bool _loaded;
        private HapticClip[] _clips;

        public override void Setup()
        {
            Id = "hapticclips"; Title = "Haptic clips"; Category = ModuleCatalog.Controllers;
            Info = "Designed effects from Meta Haptics Studio, played by the Haptics SDK. The same clip adapts to each controller's motor, and can be scaled and pitch-shifted while it plays.";
            _clips = L.hapticClips?.OfType<HapticClip>().ToArray() ?? System.Array.Empty<HapticClip>();
            Choice("Clip", Enumerable.Range(0, _clips.Length).ToArray(), () => _index, v => { _index = v; Load(); Play(); }, i => _clips.Length > 0 ? Nice(_clips[i].name) : "none");
            Button("Play on both controllers", Play);
            Button("Stop", () => { if (_loaded) _player?.Stop(); });
            Slider("Amplitude", () => _amplitude, v => { _amplitude = v; Apply(); }, 0, 2, 0.1f);
            Slider("Frequency shift", () => _shift, v => { _shift = v; Apply(); }, -1, 1, 0.1f);
            Toggle("Loop", () => _loop, v => { _loop = v; Apply(); });
        }

        protected override void TurnOn()
        {
            if (_clips.Length == 0) throw new System.InvalidOperationException("no haptic clips in the build");
            _player = new HapticClipPlayer();
            Load();
        }

        protected override void TurnOff() { if (_loaded) _player?.Stop(); _player?.Dispose(); _player = null; _loaded = false; }
        private void Load() { if (_player == null) return; if (_loaded) _player.Stop(); _player.clip = _clips[_index]; _loaded = true; Apply(); }
        private void Apply() { if (_player == null) return; _player.amplitude = _amplitude; _player.frequencyShift = _shift; _player.isLooping = _loop; }
        private void Play() { if (_player == null) { Lab.Toast("Turn Haptic clips on first."); return; } _player.Play(Controller.Both); }
        public override void Status(StringBuilder s) => s.AppendLine($"Clips: {_clips.Length}").AppendLine($"Duration: {(_player != null ? _player.clipDuration : 0):0.00} s");
    }

    public class HapticTextureModule : LabModule
    {
        private static readonly string[] Names = { "Ridges", "Gravel", "Engine", "Heartbeat" };
        private readonly TMPro.TextMeshPro[] _labels = new TMPro.TextMeshPro[4];
        private Vector3 _origin, _right;
        private readonly bool[] _active = new bool[2];
        private readonly Vector3[] _last = new Vector3[2];
        private readonly float[] _travel = new float[2];

        public override void Setup()
        {
            Id = "textures"; Title = "Touchable textures"; Category = ModuleCatalog.Controllers;
            Info = "Push a controller into each block and move it around. Vibration follows position, speed or time, so an empty volume feels like a material. On Touch Pro it plays under your index finger.";
        }

        protected override void TurnOn()
        {
            _origin = Lab.InFront(0.55f, 0, -0.35f);
            var f = _origin - Lab.HeadPosition; f.y = 0;
            _right = Vector3.Cross(Vector3.up, f.normalized);
            for (var i = 0; i < 4; i++)
            {
                _labels[i] = Own(Lab.Label(Names[i], Center(i) + Vector3.up * 0.11f, 0.4f));
                Lab.FaceHead(_labels[i].transform);
            }
        }

        protected override void TurnOff() { foreach (var p in L.Pointers) Stop(p); }
        private Vector3 Center(int i) => _origin + _right * ((i - 1.5f) * 0.2f);

        private void Stop(Pointer p)
        {
            var i = p.Right ? 1 : 0;
            if (!_active[i]) return;
            _active[i] = false;
            OVRInput.SetControllerLocalizedVibration(OVRInput.HapticsLocation.Hand | OVRInput.HapticsLocation.Index, 0, 0, p.Controller);
        }

        public override void Tick()
        {
            var rot = Quaternion.LookRotation(Vector3.Cross(_right, Vector3.up));
            for (var i = 0; i < 4; i++)
            {
                var touched = L.Pointers.Any(p => p.Valid && !p.IsHand && Inside(i, p.Tip, rot));
                Gfx.WireBox(Center(i), rot, Vector3.one * 0.15f, touched ? 0.004f : 0.002f, Palette.Cycle[i]);
                Gfx.Cube(Center(i), rot, Vector3.one * (touched ? 0.07f : 0.05f), Palette.Cycle[i]);
            }
            foreach (var p in L.Pointers)
            {
                var side = p.Right ? 1 : 0;
                var block = p.Valid && !p.IsHand ? Enumerable.Range(0, 4).Where(i => Inside(i, p.Tip, rot)).DefaultIfEmpty(-1).First() : -1;
                var moved = Vector3.Distance(p.Tip, _last[side]);
                _last[side] = p.Tip;
                if (block < 0) { Stop(p); continue; }
                var speed = moved / Mathf.Max(Time.deltaTime, 1e-3f);
                _travel[side] += moved;
                float amplitude = 0, frequency = 0.5f;
                switch (block)
                {
                    case 0: amplitude = Mathf.Repeat(_travel[side], 0.012f) < 0.004f && speed > 0.02f ? 1 : 0; frequency = 1; break;
                    case 1: amplitude = Random.value * Mathf.Clamp01(speed * 2.5f); frequency = Random.value; break;
                    case 2: amplitude = 0.35f + 0.25f * Mathf.Sin(Time.time * 40) + Mathf.Clamp01(speed) * 0.4f; frequency = 0.15f + Mathf.Clamp01(speed) * 0.8f; break;
                    case 3: var t = Mathf.Repeat(Time.time, 0.95f); amplitude = t < 0.08f ? 1 : t is > 0.22f and < 0.29f ? 0.6f : 0; frequency = 0.05f; break;
                }
                _active[side] = true;
                OVRInput.SetControllerLocalizedVibration(OVRInput.HapticsLocation.Hand | OVRInput.HapticsLocation.Index, frequency, Mathf.Clamp01(amplitude), p.Controller);
            }
        }

        private bool Inside(int i, Vector3 p, Quaternion rot)
        {
            var d = Quaternion.Inverse(rot) * (p - Center(i));
            return Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y), Mathf.Abs(d.z)) < 0.075f;
        }
    }

    public class DrawingModule : LabModule
    {
        private enum Source { Auto, Trigger, StylusTip, ThumbRest, Pinch }
        // Touch Pro stylus nib relative to the controller pose (mirrored on X for the left hand).
        private static readonly Vector3 Nib = new(0.0094f, -0.07145f, -0.07565f);
        private const int MaxSegments = 6000;
        private Source _source = Source.Auto;
        private float _width = 0.006f;
        private int _color;
        private readonly List<(Matrix4x4 line, Color color)> _segments = new();
        private readonly Vector3?[] _previous = new Vector3?[2];
        private readonly float[] _pressure = new float[2];

        public override void Setup()
        {
            Id = "drawing"; Title = "Pressure drawing"; Category = ModuleCatalog.Controllers;
            Info = "Draw in the air or on a real table. Line width follows pressure. Touch Pro: hold it upside down and press the stylus tip on a surface, or press the thumb rest. Otherwise use the trigger or a pinch.";
            EnumChoice("Pressure from", () => _source, v => _source = v);
            Slider("Max width (mm)", () => _width * 1000, v => _width = v / 1000, 1, 20, 1, "0");
            Choice("Color", new[] { 0, 1, 2, 3, 4, 5 }, () => _color, v => _color = v, i => new[] { "Cyan", "Orange", "Violet", "Green", "Red", "Blue" }[i]);
            Button("Undo a bit", () => _segments.RemoveRange(Mathf.Max(0, _segments.Count - 60), Mathf.Min(60, _segments.Count)));
            Button("Clear drawing", () => _segments.Clear());
        }

        protected override void TurnOff() { _previous[0] = _previous[1] = null; }

        public override void Tick()
        {
            foreach (var p in L.Pointers)
            {
                var i = p.Right ? 1 : 0;
                var (point, pressure) = Read(p);
                _pressure[i] = pressure;
                if (!p.Valid || p.OverUi || p.Held || pressure < 0.03f) { _previous[i] = null; continue; }
                if (_previous[i] is { } last)
                {
                    if (Vector3.Distance(last, point) < 0.003f) continue;
                    if (_segments.Count < MaxSegments && Gfx.TryLineMatrix(last, point, Mathf.Lerp(0.0008f, _width / 2, pressure), out var m)) _segments.Add((m, Palette.Cycle[_color]));
                }
                _previous[i] = point;
            }
            foreach (var (line, color) in _segments) Gfx.Draw(Gfx.CylinderMesh, line, color, true, true);
        }

        private (Vector3, float) Read(Pointer p)
        {
            if (p.IsHand) return (p.Grip, _source is Source.Auto or Source.Pinch && p.Hand.IsTracked ? Mathf.InverseLerp(0.75f, 1, p.Hand.GetFingerPinchStrength(OVRHand.HandFinger.Index)) : 0);
            var nib = p.Origin + p.Rotation * new Vector3(p.Right ? Nib.x : -Nib.x, Nib.y, Nib.z);
            var stylus = OVRInput.Get(OVRInput.Axis1D.PrimaryStylusForce, p.Controller);
            var thumb = OVRInput.Get(OVRInput.Axis1D.PrimaryThumbRestForce, p.Controller);
            var trigger = OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, p.Controller);
            return _source switch
            {
                Source.StylusTip => (nib, stylus),
                Source.ThumbRest => (p.Tip, thumb),
                Source.Trigger => (p.Tip, trigger),
                Source.Auto when stylus > 0.03f => (nib, stylus),
                Source.Auto => (p.Tip, Mathf.Max(trigger, thumb)),
                _ => (p.Tip, 0),
            };
        }

        public override void Status(StringBuilder s) => s.AppendLine($"Left  {Bar(_pressure[0])}").AppendLine($"Right {Bar(_pressure[1])}").AppendLine($"Segments: {_segments.Count}/{MaxSegments}");
    }
}
