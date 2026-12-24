using System.Collections.Generic;
using System.Linq;
using System.Text;
using Meta.XR;
using Meta.XR.EnvironmentDepth;
using UnityEngine;

namespace MetaLab
{
    public class SpatialAudioModule : LabModule
    {
        private readonly List<(Transform t, AudioSource source, MetaXRAudioSource meta)> _sources = new();
        private readonly List<AudioClip> _clips = new();
        private bool _hrtf = true, _orbit = true;
        private MetaXRAudioRoomAcousticProperties _room;
        private MetaXRAudioRoomAcousticProperties.MaterialPreset _material = MetaXRAudioRoomAcousticProperties.MaterialPreset.GypsumBoard;

        public override void Setup()
        {
            Id = "audio"; Title = "Spatial audio"; Category = ModuleCatalog.System;
            Info = "Three sounds placed in 3D with Meta's HRTF, so you can hear above, below and behind. Close your eyes and point at one, then switch HRTF off to compare. Change the wall material to hear the room respond.";
            Toggle("HRTF", () => _hrtf, v => { _hrtf = v; Apply(); });
            Toggle("Orbit around me", () => _orbit, v => _orbit = v);
            Toggle("Match my real room", () => _realRoom, v => { _realRoom = v; Apply(); });
            Toggle("Room acoustics", () => _acoustics, v => { _acoustics = v; Apply(); });
            EnumChoice("Wall material", () => _material, v => { _material = v; Apply(); });
        }

        private bool _acoustics = true, _realRoom;

        protected override void TurnOn()
        {
            _room = Own(new GameObject("RoomAcoustics")).AddComponent<MetaXRAudioRoomAcousticProperties>();
            for (var i = 0; i < 3; i++)
            {
                var clip = Clip(i);
                _clips.Add(clip);
                var go = Own(new GameObject("Sound " + i));
                go.transform.position = Position(i, 0);
                go.AddComponent<SphereCollider>().radius = 0.06f;
                go.AddComponent<Grabbable>();
                var source = go.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.clip = clip;
                source.loop = true;
                source.spatialBlend = 1;
                source.minDistance = 0.4f;
                source.maxDistance = 12;
                source.volume = 0.7f;
                _sources.Add((go.transform, source, go.AddComponent<MetaXRAudioSource>()));
                source.Play();
            }
            Apply();
        }

        protected override void TurnOff()
        {
            _sources.Clear();
            foreach (var c in _clips) if (c) Destroy(c);
            _clips.Clear();
        }

        private void Apply()
        {
            foreach (var (_, source, meta) in _sources)
            {
                source.spatialize = _hrtf;
                meta.EnableSpatialization = _hrtf;
                meta.EnableAcoustics = _acoustics;
            }
            if (!_room) return;
            var real = L.Get<RoomModule>().Room;
            if (_realRoom && !real) Lab.Toast("Turn on the room model first to use its size.");
            var size = _realRoom && real ? real.GetRoomBounds().size : new Vector3(8, 3, 5);
            _room.width = size.x; _room.height = size.y; _room.depth = size.z;
            _room.leftMaterial = _room.rightMaterial = _room.frontMaterial = _room.backMaterial = _room.ceilingMaterial = _room.floorMaterial = _material;
        }

        private static Vector3 Position(int i, float time)
        {
            var a = time * (0.35f + i * 0.12f) + i * 2.1f;
            return Lab.HeadPosition + new Vector3(Mathf.Cos(a) * 1.4f, (i - 1) * 0.6f, Mathf.Sin(a) * 1.4f);
        }

        /// <summary>Synthesized loops: bell arpeggio, wood blocks, soft wind.</summary>
        private static AudioClip Clip(int kind)
        {
            const int rate = 48000;
            var n = rate * 2;
            var data = new float[n];
            var random = new System.Random(kind);
            float low = 0;
            for (var i = 0; i < n; i++)
            {
                var t = i / (float)rate;
                if (kind == 0)
                {
                    var step = (int)(t * 4);
                    var local = t * 4 - step;
                    var f = 440 * Mathf.Pow(2, new[] { 0, 4, 7, 11, 12, 11, 7, 4 }[step % 8] / 12f);
                    data[i] = (Mathf.Sin(2 * Mathf.PI * f * t) + 0.4f * Mathf.Sin(2 * Mathf.PI * f * 2.76f * t)) * Mathf.Exp(-local * 5) * Mathf.Min(1, local * 60) * 0.35f;
                }
                else if (kind == 1)
                {
                    var local = Mathf.Repeat(t, 0.25f);
                    data[i] = (Mathf.Sin(2 * Mathf.PI * ((int)(t * 4) % 3 == 0 ? 1100 : 780) * local) + (float)(random.NextDouble() - 0.5) * 0.7f) * Mathf.Exp(-local * 55) * 0.8f;
                }
                else
                {
                    low += ((float)random.NextDouble() * 2 - 1 - low) * 0.06f;
                    data[i] = low * 1.6f * (0.6f + 0.4f * Mathf.Sin(2 * Mathf.PI * t / 2)) * Mathf.Min(1, Mathf.Min(i, n - i) / 2000f);
                }
            }
            var clip = AudioClip.Create("LabSound" + kind, n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        public override void Tick()
        {
            for (var i = 0; i < _sources.Count; i++)
            {
                var t = _sources[i].t;
                if (_orbit && t.GetComponent<Grabbable>().Holder == null) t.position = Vector3.Lerp(t.position, Position(i, Time.time), Time.deltaTime * 3);
                Gfx.Sphere(t.position, 0.05f + Mathf.PingPong(Time.time * 0.03f, 0.012f), Palette.Cycle[i]);
            }
        }

        public override void Status(StringBuilder s) => s.AppendLine($"Spatializer: {AudioSettings.GetSpatializerPluginName()}").AppendLine($"Output: {AudioSettings.outputSampleRate} Hz");
    }

    public class SystemModule : LabModule
    {
        private TouchScreenKeyboard _keyboard;
        private string _typed = "";
        private readonly List<string> _events = new();

        public override void Setup()
        {
            Id = "system"; Title = "Headset info"; Category = ModuleCatalog.System; Kind = ModuleKind.Settings;
            Info = "Live headset state: battery, temperature, lens distance, whether you are wearing it, tracking origin and system focus. Also opens the system keyboard over the app.";
            Choice("Tracking origin", new[] { OVRManager.TrackingOrigin.FloorLevel, OVRManager.TrackingOrigin.EyeLevel, OVRManager.TrackingOrigin.Stage, OVRManager.TrackingOrigin.Stationary },
                () => L.manager.trackingOriginType, v => { L.manager.trackingOriginType = v; L.Panel.Invoke(nameof(LabPanel.Summon), 0.3f); });
            Button("Recenter", () => OVRManager.display?.RecenterPose());
            Button("System keyboard", () => _keyboard = TouchScreenKeyboard.Open(_typed, TouchScreenKeyboardType.Default));
            Button("Quit the app", Application.Quit);
            OVRManager.HMDMounted += () => Event("headset put on");
            OVRManager.HMDUnmounted += () => Event("headset taken off");
            OVRManager.InputFocusAcquired += () => Event("input focus back");
            OVRManager.InputFocusLost += () => Event("system menu opened");
            OVRManager.PassthroughLayerResumed += _ => Event("passthrough visible");
            OVRManager.TrackingLost += () => Event("tracking lost");
            OVRManager.TrackingAcquired += () => Event("tracking recovered");
            OVRManager.DisplayRefreshRateChanged += (a, b) => Event($"refresh rate {a:0} > {b:0} Hz");
        }

        private void Event(string e) { _events.Insert(0, $"{Time.time:0}s {e}"); if (_events.Count > 5) _events.RemoveAt(5); }

        public override void Status(StringBuilder s)
        {
            if (_keyboard != null && TouchScreenKeyboard.isSupported) _typed = _keyboard.text ?? "";
            s.AppendLine($"Device: {Nice(OVRPlugin.GetSystemHeadsetType().ToString())}");
            s.AppendLine(SystemInfo.operatingSystem);
            s.AppendLine($"Battery: {SystemInfo.batteryLevel * 100:0} % ({SystemInfo.batteryStatus})");
            s.AppendLine($"Lens distance (IPD): {OVRPlugin.ipd * 1000:0.0} mm");
            s.AppendLine($"Head height: {Lab.Head.localPosition.y:0.00} m");
            s.AppendLine($"Being worn: {YesNo(OVRPlugin.userPresent)}");
            s.AppendLine($"System focus: {YesNo(OVRManager.hasInputFocus)}");
            s.AppendLine($"Power saving: {YesNo(OVRManager.isPowerSavingActive)}");
            if (_typed.Length > 0) s.AppendLine($"Typed: <noparse>{_typed}</noparse>");
            foreach (var e in _events) s.AppendLine($"<color=#8C99B3>{e}</color>");
        }
    }

    public class SupportModule : LabModule
    {
        public override void Setup()
        {
            Id = "support"; Title = "What my headset supports"; Category = ModuleCatalog.System; Kind = ModuleKind.Settings;
            Info = "Asks the runtime about each capability. Eye tracking, camera-based face tracking, eye-tracked foveation and local dimming are Quest Pro headset hardware, so expect \"no\" on a Quest 3.";
        }

        public override void Status(StringBuilder s)
        {
            void Row(string name, System.Func<bool> f)
            {
                bool ok;
                try { ok = f(); } catch { ok = false; }
                s.AppendLine($"{YesNo(ok)}  {name}");
            }
            Row("Passthrough", OVRManager.IsInsightPassthroughSupported);
            Row("Camera access", () => PassthroughCameraAccess.IsSupported);
            Row("Environment depth", () => EnvironmentDepthManager.IsSupported);
            Row("Instant raycast", () => EnvironmentRaycastManager.IsSupported);
            Row("QR codes", () => L.mruk.QRCodeTrackingSupported);
            Row("Keyboard tracking", () => OVRAnchor.TrackerConfiguration.KeyboardTrackingSupported);
            Row("Hands + controllers", OVRPlugin.IsMultimodalHandsControllersSupported);
            Row("Body tracking", () => OVRPlugin.bodyTrackingSupported);
            Row("Face expressions", () => OVRPlugin.faceTracking2Supported);
            Row("Visemes", () => OVRPlugin.faceTrackingVisemesSupported);
            Row("Eye tracking", () => OVRPlugin.eyeTrackingSupported);
            Row("Eye-tracked foveation", () => OVRManager.eyeTrackedFoveatedRenderingSupported);
            Row("Local dimming", () => OVRPlugin.localDimmingSupported);
        }
    }
}
