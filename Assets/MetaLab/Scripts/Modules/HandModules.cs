using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace MetaLab
{
    public class HandsModule : LabModule
    {
        private bool _mesh = true, _joints = true, _tips = true;
        private readonly float[] _maxSpeed = new float[2];

        public override void Setup()
        {
            Id = "hands"; Title = "Hand tracking"; Category = ModuleCatalog.Hands; OnByDefault = true;
            Info = "Put the controllers down and raise your hands. Shows the 26-joint OpenXR skeleton, tracking confidence and pinch strength per finger.";
            Toggle("Hand mesh", () => _mesh, v => { _mesh = v; Apply(On); });
            Toggle("Skeleton", () => _joints, v => _joints = v);
            Toggle("Pinch indicators", () => _tips, v => _tips = v);
            Button("Reset top speed", () => _maxSpeed[0] = _maxSpeed[1] = 0);
        }

        protected override void TurnOn() => Apply(true);
        protected override void TurnOff() => Apply(false);
        public void ShowMesh(bool on) { _mesh = on; Apply(On); }

        private void Apply(bool on)
        {
            foreach (var h in new[] { L.leftHand, L.rightHand })
            {
                if (!h) continue;
                if (h.TryGetComponent<OVRMeshRenderer>(out var m)) m.enabled = on && _mesh;
                if (h.TryGetComponent<SkinnedMeshRenderer>(out var r)) r.enabled = on && _mesh;
            }
        }

        public override void Tick()
        {
            foreach (var p in L.Pointers)
            {
                if (!p.HandActive) continue;
                _maxSpeed[p.Right ? 1 : 0] = Mathf.Max(_maxSpeed[p.Right ? 1 : 0], Mathf.Min(p.Velocity.magnitude, 20));
                if (_joints) HandBones.Draw(p.Right, p.Hand.IsDataHighConfidence ? Palette.Cyan : Palette.Red, true, false, 0.0045f);
                if (!_tips || !HandBones.TryTip(p.Right, 0, out var thumb)) continue;
                for (var f = 1; f < 5; f++)
                {
                    var strength = p.Hand.GetFingerPinchStrength((OVRHand.HandFinger)f);
                    if (strength < 0.1f || !HandBones.TryTip(p.Right, f, out var tip)) continue;
                    Gfx.Line(thumb, tip, 0.0015f + strength * 0.002f, Color.Lerp(Palette.Grey, Palette.Orange, strength));
                }
            }
        }

        public override void Status(StringBuilder s)
        {
            foreach (var p in L.Pointers)
            {
                s.AppendLine($"<b>{(p.Right ? "Right" : "Left")}</b>: tracked {YesNo(p.HandActive)}");
                if (!p.HandActive) continue;
                var h = p.Hand;
                s.AppendLine($"Confident {YesNo(h.IsDataHighConfidence)}  scale {h.HandScale:0.00}  dominant {YesNo(h.IsDominantHand)}");
                for (var f = 1; f < 5; f++) s.AppendLine($"{(OVRHand.HandFinger)f,-7} {Bar(h.GetFingerPinchStrength((OVRHand.HandFinger)f))}");
                s.AppendLine($"Top speed {_maxSpeed[p.Right ? 1 : 0]:0.0} m/s");
            }
        }
    }

    public class MicrogestureModule : LabModule
    {
        private readonly List<string> _log = new();
        private Vector2Int _cell;
        private float _pulse;
        private Vector3 _center;
        private Quaternion _rotation;
        private readonly OVRHand.MicrogestureType[] _previous = new OVRHand.MicrogestureType[2];

        public override void Setup()
        {
            Id = "microgestures"; Title = "Microgestures"; Category = ModuleCatalog.Hands;
            Info = "Tiny thumb moves on the side of your index finger, like an invisible D-pad: swipe left, right, forward, backward, and tap. Hand relaxed, thumb up. They move the orb on the grid.";
        }

        protected override void TurnOn()
        {
            _cell = Vector2Int.zero;
            _center = Lab.InFront(1, -0.75f, 0);
            _rotation = Quaternion.LookRotation(new Vector3(_center.x - Lab.HeadPosition.x, 0, _center.z - Lab.HeadPosition.z));
        }

        public override void Tick()
        {
            foreach (var p in L.Pointers)
            {
                var g = p.Hand && p.HandActive ? p.Hand.GetMicrogestureType() : OVRHand.MicrogestureType.NoGesture;
                var i = p.Right ? 1 : 0;
                if (g != _previous[i] && g != OVRHand.MicrogestureType.NoGesture && g != OVRHand.MicrogestureType.Invalid) Recognized(p.Right, g);
                _previous[i] = g;
            }
            _pulse = Mathf.MoveTowards(_pulse, 0, Time.deltaTime * 2);
            for (var x = -2; x <= 2; x++)
            for (var y = -2; y <= 2; y++)
                Gfx.Cube(_center + _rotation * new Vector3(x * 0.08f, y * 0.08f, 0), _rotation, Vector3.one * 0.02f, Palette.Grey * 0.7f);
            Gfx.Sphere(_center + _rotation * new Vector3(_cell.x * 0.08f, _cell.y * 0.08f, 0), 0.024f + _pulse * 0.03f, Color.Lerp(Palette.Cyan, Palette.Orange, _pulse));
        }

        private void Recognized(bool right, OVRHand.MicrogestureType g)
        {
            _log.Insert(0, $"{(right ? "R" : "L")}  {Nice(g.ToString())}");
            if (_log.Count > 12) _log.RemoveAt(12);
            var d = g switch
            {
                OVRHand.MicrogestureType.SwipeLeft => Vector2Int.left,
                OVRHand.MicrogestureType.SwipeRight => Vector2Int.right,
                OVRHand.MicrogestureType.SwipeForward => Vector2Int.up,
                OVRHand.MicrogestureType.SwipeBackward => Vector2Int.down,
                _ => Vector2Int.zero,
            };
            _cell = new Vector2Int(Mathf.Clamp(_cell.x + d.x, -2, 2), Mathf.Clamp(_cell.y + d.y, -2, 2));
            if (g == OVRHand.MicrogestureType.ThumbTap) _pulse = 1;
        }

        public override void Status(StringBuilder s) { s.AppendLine("Recognized:"); foreach (var l in _log) s.AppendLine(l); }
    }

    public class FastMotionModule : LabModule
    {
        public override void Setup()
        {
            Id = "fastmotion"; Title = "Fast Motion Mode"; Category = ModuleCatalog.Hands; Conflicts = new[] { "multimodal", "keyboard", "body", "widemotion" };
            Info = "Runs the hand-tracking cameras at a higher rate for boxing or drumming speeds. Slightly noisier when still. Compare your top speed and tracking losses in Hand tracking.";
        }

        protected override void TurnOn() => L.manager.fastMotionModeHandPosesEnabled = true;
        protected override void TurnOff() => L.manager.fastMotionModeHandPosesEnabled = false;
        public override void Status(StringBuilder s) => s.AppendLine($"Offered by this system: {YesNo(UnityEngine.XR.OpenXR.OpenXRRuntime.IsExtensionEnabled("XR_META_hand_tracking_frequency_hint"))}").AppendLine($"Requested: {YesNo(L.manager.fastMotionModeHandPosesEnabled)}").AppendLine("The system treats this as a hint and may decline it.");
    }

    public class WideMotionModule : LabModule
    {
        public override void Setup()
        {
            Id = "widemotion"; Title = "Wide Motion Mode"; Category = ModuleCatalog.Hands; Conflicts = new[] { "multimodal", "fastmotion" };
            Permissions = new[] { MetaLab.Permissions.Body };
            Info = "Keeps plausible hand poses when your hands leave the cameras' view, by inferring them from body tracking. Try reaching behind your head or down by your hips, with the mirror on.";
        }

        protected override void TurnOn() => L.manager.wideMotionModeHandPosesEnabled = true;
        protected override void TurnOff() => L.manager.wideMotionModeHandPosesEnabled = false;

        public override void Status(StringBuilder s)
        {
            s.AppendLine($"Enabled: {YesNo(OVRPlugin.IsWideMotionModeHandPosesEnabled())}");
            foreach (var p in L.Pointers)
                if (p.HandActive) s.AppendLine($"{(p.Right ? "Right" : "Left")} hand: {(p.Hand.PoseSourceInferred ? "<color=#FFA842>inferred from body</color>" : "seen by cameras")}");
        }
    }

    public class MultimodalModule : LabModule
    {
        public override void Setup()
        {
            Id = "multimodal"; Title = "Hands + controllers"; Category = ModuleCatalog.Hands; Conflicts = new[] { "body", "fastmotion", "widemotion" };
            Info = "Tracks hands and controllers at the same time. Hold one controller and use your other bare hand, or put a controller down and see it stay tracked where it lies.";
        }

        /// <summary>OVRPlugin.IsMultimodalHandsControllersSupported is no use here: in SDK v210 it tells whether the mode is on, not whether it exists.</summary>
        public static bool Supported => UnityEngine.XR.OpenXR.OpenXRRuntime.IsExtensionEnabled("XR_META_simultaneous_hands_and_controllers");

        public override string Unsupported() => Supported ? null : "not available here";

        protected override void TurnOn()
        {
            L.manager.SimultaneousHandsAndControllersEnabled = true;
            if (!OVRPlugin.SetSimultaneousHandsAndControllersEnabled(true)) throw new System.InvalidOperationException("the runtime refused multimodal mode");
        }

        protected override void TurnOff()
        {
            OVRPlugin.SetSimultaneousHandsAndControllersEnabled(false);
            L.manager.SimultaneousHandsAndControllersEnabled = false;
        }

        public override void Tick()
        {
            foreach (var p in L.Pointers)
            {
                if (OVRInput.GetControllerIsInHandState(p.Side) != OVRInput.ControllerInHandState.ControllerNotInHand) continue;
                Gfx.Axes(p.Anchor.position, p.Anchor.rotation, 0.1f);
            }
        }

        public override void Status(StringBuilder s)
        {
            foreach (var p in L.Pointers)
                s.AppendLine($"{(p.Right ? "Right" : "Left")}: {Nice(OVRInput.GetControllerIsInHandState(p.Side).ToString())}, hand {YesNo(p.HandActive)}, controller {YesNo(OVRInput.IsControllerConnected(p.Controller))}");
        }
    }

    public class CapsenseModule : LabModule
    {
        private OVRManager.ControllerDrivenHandPosesType _type = OVRManager.ControllerDrivenHandPosesType.Natural;

        public override void Setup()
        {
            Id = "capsense"; Title = "Capsense hands"; Category = ModuleCatalog.Hands;
            Info = "While you hold controllers, builds a full hand skeleton from their touch and proximity sensors. Natural looks like a bare hand, conforming wraps the controller. Lift fingers off the buttons to see it.";
            Choice("Pose style", new[] { OVRManager.ControllerDrivenHandPosesType.Natural, OVRManager.ControllerDrivenHandPosesType.ConformingToController },
                () => _type, v => { _type = v; if (On) L.manager.controllerDrivenHandPosesType = v; });
        }

        protected override void TurnOn()
        {
            L.manager.controllerDrivenHandPosesType = _type;
            foreach (var h in new[] { L.leftHand, L.rightHand }) if (h) h.m_showState = OVRInput.InputDeviceShowState.Always;
        }

        protected override void TurnOff()
        {
            L.manager.controllerDrivenHandPosesType = OVRManager.ControllerDrivenHandPosesType.None;
            foreach (var h in new[] { L.leftHand, L.rightHand }) if (h) h.m_showState = OVRInput.InputDeviceShowState.ControllerNotInHand;
        }

        private static float Gap(bool right) => Vector3.Distance((right ? L.rightHand : L.leftHand).transform.position, L.ControllerAnchor(right).position) * 100;

        public override void Status(StringBuilder s) =>
            s.AppendLine($"Active: {YesNo(OVRPlugin.IsControllerDrivenHandPosesEnabled())}").AppendLine($"Natural: {YesNo(OVRPlugin.AreControllerDrivenHandPosesNatural())}")
             .AppendLine($"Wrist to controller: {Gap(false):0.0} cm left, {Gap(true):0.0} cm right");
    }
}
