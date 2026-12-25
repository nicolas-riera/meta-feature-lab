using System.Collections.Generic;
using UnityEngine;

namespace MetaLab
{
    /// <summary>Unified pointer for one side: a held controller when there is one, otherwise the tracked hand.</summary>
    public class Pointer
    {
        public readonly bool Right;
        public bool Valid, IsHand;
        public Vector3 Origin, Direction, Tip, Grip;
        public Quaternion Rotation = Quaternion.identity;
        public bool Click, ClickDown, ClickUp, Grab, GrabDown, GrabUp;
        public Vector3 Velocity;
        /// <summary>Set by the UI when this pointer is over the panel, so other modules ignore the click.</summary>
        public bool OverUi;
        public float RayLength = 3;
        public Grabbable Held;
        private Vector3 _lastGrip;

        public Pointer(bool right) { Right = right; }

        public OVRInput.Controller Controller => Right ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch;
        public OVRInput.Hand Side => Right ? OVRInput.Hand.HandRight : OVRInput.Hand.HandLeft;
        public OVRHand Hand => Right ? Lab.I.rightHand : Lab.I.leftHand;
        public Transform Anchor => Lab.I.ControllerAnchor(Right);
        public bool ControllerActive => OVRInput.IsControllerConnected(Controller) &&
            OVRInput.GetControllerIsInHandState(Side) != OVRInput.ControllerInHandState.ControllerNotInHand;
        /// <summary>Tracked and not hidden because it holds a controller.</summary>
        public bool HandActive => Hand && Hand.IsTracked && Hand.IsDataValid;

        public Ray Ray => new(Origin, Direction);

        private const float SwitchDelay = 0.25f;
        private bool _useController;
        private float _disagree, _lastDown = -1;

        /// <summary>
        /// Capsense hands report a hand and a controller in the same place, and which one counts can flip for a frame during a
        /// press, which would click twice. So the pointer only changes source once the new one has lasted a moment.
        /// </summary>
        private bool ChooseSource()
        {
            var controller = ControllerActive;
            if (controller == _useController) { _disagree = 0; return false; }
            _disagree += Time.unscaledDeltaTime;
            var currentUsable = _useController ? OVRInput.IsControllerConnected(Controller) : HandActive;
            if (currentUsable && _disagree < SwitchDelay) return false;
            _useController = controller;
            _disagree = 0;
            return true;
        }

        public void Refresh()
        {
            bool click = false, grab = false;
            Valid = false;
            OverUi = false;
            RayLength = 3;
            var switched = ChooseSource();
            if (_useController)
            {
                Valid = true;
                IsHand = false;
                Origin = Anchor.position;
                Rotation = Anchor.rotation;
                Direction = Anchor.forward;
                Tip = Origin + Direction * 0.045f;
                Grip = Origin;
                click = OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, Controller) > (Click ? 0.35f : 0.55f);
                grab = OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, Controller) > (Grab ? 0.35f : 0.55f);
            }
            else if (HandActive)
            {
                IsHand = true;
                Valid = Hand.IsPointerPoseValid;
                if (Hand.PointerPose)
                {
                    // PointerPose is a root object holding a tracking space pose, so it ignores any offset of the rig (world lock).
                    Origin = Lab.Tracking.TransformPoint(Hand.PointerPose.localPosition);
                    Rotation = Lab.Tracking.rotation * Hand.PointerPose.localRotation;
                    Direction = Rotation * Vector3.forward;
                }
                if (HandBones.TryTip(Right, 1, out var index) && HandBones.TryTip(Right, 0, out var thumb))
                {
                    Tip = index;
                    Grip = (index + thumb) * 0.5f;
                }
                else Tip = Grip = Origin;
                click = grab = Hand.GetFingerIsPinching(OVRHand.HandFinger.Index) && !Hand.IsSystemGestureInProgress;
            }
            if (switched) { Click = click; Grab = grab; } // A button already held on the other source is not a new click.
            ClickDown = click && !Click;
            // Switching hand modes drops the trigger for about 80 ms, which would count as a second press.
            if (ClickDown && Time.unscaledTime - _lastDown < 0.15f) ClickDown = false;
            if (ClickDown) _lastDown = Time.unscaledTime;
            ClickUp = !click && Click; Click = click;
            GrabDown = grab && !Grab; GrabUp = !grab && Grab; Grab = grab;
            Velocity = Vector3.Lerp(Velocity, (Grip - _lastGrip) / Mathf.Max(Time.deltaTime, 1e-3f), 0.4f);
            _lastGrip = Grip;
        }

        public void DrawRay()
        {
            if (!Valid || Held) return;
            var c = Click ? Palette.Orange : Palette.Cyan;
            Gfx.Line(Origin + Direction * 0.05f, Origin + Direction * Mathf.Max(0.06f, OverUi ? RayLength : Mathf.Min(RayLength, 0.6f)), 0.0012f, c);
            if (OverUi) Gfx.Sphere(Origin + Direction * RayLength, 0.006f, c);
        }

        public void Pulse(float amplitude = 0.35f, float duration = 0.02f)
        {
            if (!IsHand) Lab.I.StartCoroutine(PulseRoutine(amplitude, duration));
        }

        private System.Collections.IEnumerator PulseRoutine(float amplitude, float duration)
        {
            OVRInput.SetControllerVibration(1, amplitude, Controller);
            yield return new WaitForSeconds(duration);
            OVRInput.SetControllerVibration(0, 0, Controller);
        }
    }

    /// <summary>Access to hand joints independent of the skeleton version in use.</summary>
    public static class HandBones
    {
        private static readonly int[] XrTips =
        {
            (int)OVRSkeleton.BoneId.XRHand_ThumbTip, (int)OVRSkeleton.BoneId.XRHand_IndexTip, (int)OVRSkeleton.BoneId.XRHand_MiddleTip,
            (int)OVRSkeleton.BoneId.XRHand_RingTip, (int)OVRSkeleton.BoneId.XRHand_LittleTip,
        };
        private static readonly OVRSkeleton[] Skeletons = new OVRSkeleton[2];

        public static OVRSkeleton Skeleton(bool right)
        {
            var i = right ? 1 : 0;
            if (Skeletons[i]) return Skeletons[i];
            var hand = right ? Lab.I.rightHand : Lab.I.leftHand;
            return Skeletons[i] = hand ? hand.GetComponent<OVRSkeleton>() : null;
        }

        public static IList<OVRBone> Bones(bool right)
        {
            var s = Skeleton(right);
            return s && s.IsInitialized && s.Bones != null && s.Bones.Count > 0 ? s.Bones : null;
        }

        /// <summary>finger: 0 thumb .. 4 little.</summary>
        public static bool TryTip(bool right, int finger, out Vector3 position)
        {
            position = default;
            var bones = Bones(right);
            if (bones == null) return false;
            var xr = Skeleton(right).GetSkeletonType() is OVRSkeleton.SkeletonType.XRHandLeft or OVRSkeleton.SkeletonType.XRHandRight;
            var id = xr ? XrTips[finger] : (int)OVRSkeleton.BoneId.Hand_ThumbTip + finger;
            if (id >= bones.Count || !bones[id].Transform) return false;
            position = bones[id].Transform.position;
            return true;
        }

        public static void Draw(bool right, Color color, bool direct, bool mirrored, float radius = 0.006f)
        {
            var bones = Bones(right);
            if (bones == null) return;
            foreach (var b in bones)
            {
                if (!b.Transform) continue;
                var p = b.Transform.position;
                Gfx.Sphere(p, radius, color, direct, mirrored);
                if (b.ParentBoneIndex >= 0 && b.ParentBoneIndex < bones.Count && bones[b.ParentBoneIndex].Transform)
                    Gfx.Line(bones[b.ParentBoneIndex].Transform.position, p, radius * 0.7f, Color.Lerp(color, Color.white, 0.35f), direct, mirrored);
            }
        }
    }

    /// <summary>Minimal grab: near by touch, or at a distance along the ray. Works with grip and with pinch.</summary>
    public class Grabbable : MonoBehaviour
    {
        public bool KeepUpright;
        public System.Action<Grabbable> Released;
        private static readonly List<Grabbable> All = new();
        private Pointer _holder;
        private Pose _offset;
        private Rigidbody _body;
        public Pointer Holder => _holder;

        private void OnEnable() { All.Add(this); _body = GetComponent<Rigidbody>(); }
        private void OnDisable()
        {
            All.Remove(this);
            if (_holder != null) { _holder.Held = null; _holder = null; }
        }

        public static void Tick(Pointer[] pointers)
        {
            foreach (var p in pointers)
            {
                if (p.Held)
                {
                    if (!p.Grab || !p.Valid && !p.IsHand) p.Held.Release(p);
                    else p.Held.Follow(p);
                    continue;
                }
                if (!p.GrabDown || !p.Valid) continue;
                Grabbable best = null;
                var bestDistance = 0.09f;
                foreach (var g in All)
                {
                    var col = g.GetComponentInChildren<Collider>();
                    if (!col) continue;
                    var near = Vector3.Distance(col.ClosestPoint(p.Grip), p.Grip);
                    if (near < bestDistance) { best = g; bestDistance = near; }
                }
                if (!best && Physics.Raycast(p.Ray, out var hit, 5)) best = hit.collider.GetComponentInParent<Grabbable>();
                if (best && best._holder == null) best.Hold(p);
            }
        }

        private Pose Hand(Pointer p) => new(p.Grip, p.IsHand ? p.Hand.transform.rotation : p.Rotation);

        private void Hold(Pointer p)
        {
            _holder = p;
            p.Held = this;
            p.Pulse();
            var inv = Quaternion.Inverse(Hand(p).rotation);
            _offset = new Pose(inv * (transform.position - p.Grip), inv * transform.rotation);
            if (_body) _body.isKinematic = true;
        }

        private void Follow(Pointer p)
        {
            var h = Hand(p);
            transform.position = h.position + h.rotation * _offset.position;
            if (KeepUpright) Lab.FaceHead(transform);
            else transform.rotation = h.rotation * _offset.rotation;
        }

        private void Release(Pointer p)
        {
            p.Held = null;
            _holder = null;
            if (_body)
            {
                _body.isKinematic = false;
                _body.linearVelocity = p.Velocity * 1.2f;
            }
            Released?.Invoke(this);
        }
    }
}
