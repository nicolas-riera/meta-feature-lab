using System.Linq;
using System.Text;
using UnityEngine;

namespace MetaLab
{
    public class MirrorModule : LabModule
    {
        private float _width = 1.0f, _height = 1.9f;
        private Transform _mirror;
        private Material _glass, _depth;

        public override void Setup()
        {
            Id = "mirror"; Title = "Mirror"; Category = ModuleCatalog.Body;
            Info = "A mirror you can grab and place anywhere. It reflects your tracked body, hands, face, controllers and drawings. Turn on Body tracking and Face tracking to see all of you.";
            Slider("Width (m)", () => _width, v => { _width = v; Resize(); }, 0.3f, 3, 0.1f, "0.0");
            Slider("Height (m)", () => _height, v => { _height = v; Resize(); }, 0.3f, 2.5f, 0.1f, "0.0");
            Button("Bring it in front of me", Place);
        }

        protected override void TurnOn()
        {
            _glass = new Material(Lab.FindShader("MetaLab/MirrorGlass"));
            var go = Own(Gfx.Quad("Mirror", _glass));
            go.AddComponent<BoxCollider>().size = new Vector3(1, 1, 0.02f);
            go.AddComponent<Grabbable>().KeepUpright = true;
            _mirror = go.transform;
            _depth = new Material(Lab.FindShader("MetaLab/DepthOnly"));
            Gfx.Quad("MirrorDepth", _depth, _mirror);
            Resize();
            Place();
            Gfx.Mirror = _mirror;
        }

        protected override void TurnOff() { Gfx.Mirror = null; if (_glass) Destroy(_glass); if (_depth) Destroy(_depth); }
        private void Resize() { if (_mirror) _mirror.localScale = new Vector3(_width, _height, 1); }

        private void Place()
        {
            if (!_mirror) return;
            var p = Lab.InFront(1.5f, 1.45f, 0);
            p.y = Lab.Tracking.position.y + _height * 0.5f + 0.02f;
            _mirror.position = p;
            Lab.FaceHead(_mirror);
        }

        public override void Tick()
        {
            float w = _width / 2 + 0.012f, h = _height / 2 + 0.012f;
            Vector3 P(float x, float y) => _mirror.position + _mirror.rotation * new Vector3(x, y, 0);
            Gfx.Line(P(-w, -h), P(w, -h), 0.014f, Palette.Orange);
            Gfx.Line(P(-w, h), P(w, h), 0.014f, Palette.Orange);
            Gfx.Line(P(-w, -h), P(-w, h), 0.014f, Palette.Orange);
            Gfx.Line(P(w, -h), P(w, h), 0.014f, Palette.Orange);
        }

        public override void Status(StringBuilder s)
        {
            s.AppendLine($"Body: {(L.IsOn("body") ? $"{AvatarView.ValidJoints} joints" : "off (hands and head only)")}");
            s.AppendLine($"Face: {(L.IsOn("face") ? "live" : "off")}");
        }
    }

    public class BodyModule : LabModule
    {
        public enum ViewMode { MirrorOnly, OnMe, Clone }
        public ViewMode View = ViewMode.Clone;
        public bool Skeleton, Axes;
        public OVRBody Body { get; private set; }
        public Matrix4x4 CloneMatrix { get; private set; } = Matrix4x4.identity;
        private OVRPlugin.BodyJointSet _set = OVRPlugin.BodyJointSet.FullBody;
        private OVRPlugin.BodyTrackingFidelity2 _fidelity = OVRPlugin.BodyTrackingFidelity2.High;
        private float _height = 1.75f;

        public override void Setup()
        {
            Id = "body"; Title = "Body tracking"; Category = ModuleCatalog.Body; Conflicts = new[] { "multimodal", "fastmotion" };
            Permissions = new[] { MetaLab.Permissions.Body };
            Info = "Up to 84 joints. High fidelity (Inside-Out Body Tracking) really sees your elbows, shoulders and torso through the side cameras. Full body adds generated legs that crouch and step with you.";
            EnumChoice("Show", () => View, v => { View = v; if (v == ViewMode.Clone) PlaceClone(); });
            Choice("Joints", new[] { OVRPlugin.BodyJointSet.FullBody, OVRPlugin.BodyJointSet.UpperBody }, () => _set, v => { _set = v; if (On) Restart(); });
            Choice("Fidelity", new[] { OVRPlugin.BodyTrackingFidelity2.High, OVRPlugin.BodyTrackingFidelity2.Low }, () => _fidelity,
                v => { _fidelity = v; OVRBody.Fidelity = v; }, v => v == OVRPlugin.BodyTrackingFidelity2.High ? "High (inside-out)" : "Low (head + hands)");
            Toggle("Thin skeleton", () => Skeleton, v => Skeleton = v);
            Toggle("Joint axes", () => Axes, v => Axes = v);
            Slider("My height (m)", () => _height, v => _height = v, 1.2f, 2.2f, 0.01f);
            Button("Calibrate with my height", () => Lab.Toast(OVRBody.SuggestBodyTrackingCalibrationOverride(_height) ? "Height sent to the tracker." : "Calibration refused. Turn body tracking on first."));
            Button("Reset calibration", () => Lab.Toast(OVRBody.ResetBodyTrackingCalibration() ? "Calibration reset." : "Reset refused."));
        }

        public override string Unsupported() => OVRPlugin.bodyTrackingSupported ? null : "not available. Check Settings > Movement tracking";

        protected override void TurnOn()
        {
            Restart();
            PlaceClone();
        }

        private void Restart()
        {
            if (Body) DestroyImmediate(Body.gameObject);
            var settings = OVRRuntimeSettings.GetRuntimeSettings();
            settings.BodyTrackingJointSet = _set;
            settings.BodyTrackingFidelity = _fidelity;
            var go = Own(new GameObject("Body"));
            go.SetActive(false);
            Body = go.AddComponent<OVRBody>();
            Body.ProvidedSkeletonType = _set;
            go.SetActive(true);
            if (!Body.enabled) throw new System.InvalidOperationException("body tracking did not start");
        }

        /// <summary>The clone stands two metres ahead and is turned to face you.</summary>
        private void PlaceClone()
        {
            var ahead = Lab.InFront(2.0f, -0.9f, 0);
            var head = Lab.HeadPosition;
            ahead.y = head.y;
            CloneMatrix = Matrix4x4.Translate(ahead) * Matrix4x4.Rotate(Quaternion.Euler(0, 180, 0)) * Matrix4x4.Translate(-head);
        }

        public override void Status(StringBuilder s)
        {
            var state = Body ? Body.BodyState : null;
            s.AppendLine($"Data: {YesNo(state.HasValue)}   valid joints: {AvatarView.ValidJoints}");
            if (!state.HasValue) return;
            s.AppendLine($"Confidence {Bar(state.Value.Confidence)}");
            s.AppendLine($"Fidelity now: {state.Value.Fidelity}");
            s.AppendLine($"Calibration: {state.Value.CalibrationStatus}");
        }
    }

    public class FaceModule : LabModule
    {
        public OVRFaceExpressions Expressions { get; private set; }
        private bool _mask = true;
        private Vector3 _at;

        public override void Setup()
        {
            Id = "face"; Title = "Face from voice"; Category = ModuleCatalog.Body;
            Permissions = new[] { MetaLab.Permissions.Face, MetaLab.Permissions.Mic };
            Info = "Audio To Expression: the headset animates 70 facial blendshapes and 15 visemes from your voice alone, no face cameras needed. Talk, laugh or hum and watch the mask, or the mirror.";
            Toggle("Floating mask", () => _mask, v => _mask = v);
            Button("Bring the mask here", () => _at = Lab.InFront(0.9f, -0.7f, 0));
        }

        public override string Unsupported() => OVRPlugin.faceTracking2Supported ? null : "not available. Check Settings > Movement tracking";

        protected override void TurnOn()
        {
            var settings = OVRRuntimeSettings.GetRuntimeSettings();
            settings.RequestsAudioFaceTracking = true;
            settings.RequestsVisualFaceTracking = false;
            settings.EnableFaceTrackingVisemesOutput = true;
            Expressions = Own(new GameObject("Face")).AddComponent<OVRFaceExpressions>();
            _at = Lab.InFront(0.9f, -0.7f, 0);
        }

        public override void Tick()
        {
            if (!_mask) return;
            var d = Lab.HeadPosition - _at;
            FaceView.Draw(_at, Quaternion.LookRotation(d), Expressions, true, false, 1.3f);
        }

        public override void Status(StringBuilder s)
        {
            if (!Expressions) return;
            s.AppendLine($"Running: {YesNo(Expressions.FaceTrackingEnabled)}  expressions: {YesNo(Expressions.ValidExpressions)}  visemes: {YesNo(Expressions.AreVisemesValid)}");
            if (Expressions.TryGetFaceTrackingDataSource(out var source)) s.AppendLine($"Source: {source}");
            if (Expressions.ValidExpressions)
            {
                var top = Enumerable.Range(0, (int)OVRFaceExpressions.FaceExpression.Max).Select(i => ((OVRFaceExpressions.FaceExpression)i, Expressions[(OVRFaceExpressions.FaceExpression)i]))
                    .OrderByDescending(x => x.Item2).Take(8);
                foreach (var (e, w) in top) s.AppendLine($"{Bar(w, 10)} {Nice(e.ToString())}");
            }
            if (!Expressions.AreVisemesValid) return;
            var best = Enumerable.Range(0, (int)OVRFaceExpressions.FaceViseme.Count).Select(i => (OVRFaceExpressions.FaceViseme)i).OrderByDescending(v => Expressions.GetViseme(v)).First();
            s.AppendLine($"Viseme: <b>{best}</b>");
        }
    }
}
