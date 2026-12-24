using UnityEngine;

namespace MetaLab
{
    /// <summary>
    /// Draws "you" from whatever tracking is active: body joints, hand joints, controllers and face weights.
    /// The mirror always shows it; it is drawn directly only when the matching module asks for it.
    /// </summary>
    public static class AvatarView
    {
        private const int Head = (int)OVRPlugin.BoneId.Body_Head;
        // parent, child, radius (cm)
        private static readonly int[,] Bones =
        {
            {1, 2, 9}, {2, 3, 9}, {3, 4, 10}, {4, 5, 11}, {5, 6, 5}, {6, 7, 5},
            {5, 8, 5}, {8, 10, 5}, {10, 11, 4}, {11, 19, 3}, {5, 13, 5}, {13, 15, 5}, {15, 16, 4}, {16, 45, 3},
            {1, 70, 8}, {70, 71, 7}, {71, 73, 5}, {73, 76, 4}, {1, 77, 8}, {77, 78, 7}, {78, 80, 5}, {80, 83, 4},
        };
        private static readonly Vector3[] Joint = new Vector3[84];
        private static readonly Quaternion[] JointRotation = new Quaternion[84];
        private static readonly bool[] Valid = new bool[84];
        public static int ValidJoints { get; private set; }

        public static void Tick(Lab lab)
        {
            var mirror = Gfx.Mirror != null;
            var body = lab.Get<BodyModule>();
            var bodyShown = body && body.On && ReadBody(body);
            if (bodyShown) DrawBody(body, mirror);

            for (var i = 0; i < 2; i++)
            {
                var p = lab.Pointers[i];
                if (!bodyShown && mirror && p.HandActive) HandBones.Draw(p.Right, Palette.Skin, false, true, 0.009f);
                if (mirror && OVRInput.IsControllerConnected(p.Controller) && OVRInput.GetControllerPositionTracked(p.Controller))
                    DrawController(p.Anchor.position, p.Anchor.rotation, p.Right);
            }
            if (!mirror) return;

            var face = lab.Get<FaceModule>();
            var headRotation = Lab.Head.rotation;
            FaceView.Draw(Lab.Head.position - Lab.Head.forward * 0.085f - Lab.Head.up * 0.01f, headRotation,
                face && face.On ? face.Expressions : null, false, true);
            if (!bodyShown)
                Gfx.Line(Lab.Head.position + Vector3.down * 0.18f - Lab.Head.forward * 0.09f, Lab.Head.position + Vector3.down * 0.55f - Lab.Head.forward * 0.1f, 0.1f, Palette.Grey, false, true);
        }

        private static bool ReadBody(BodyModule module)
        {
            var state = module.Body ? module.Body.BodyState : null;
            ValidJoints = 0;
            if (state?.JointLocations == null) return false;
            var joints = state.Value.JointLocations;
            for (var i = 0; i < Joint.Length; i++)
            {
                Valid[i] = i < joints.Length && joints[i].PositionValid;
                if (!Valid[i]) continue;
                var pose = joints[i].Pose.ToOVRPose();
                Joint[i] = Lab.Tracking.TransformPoint(pose.position);
                JointRotation[i] = Lab.Tracking.rotation * pose.orientation;
                ValidJoints++;
            }
            return ValidJoints > 10;
        }

        private static void DrawBody(BodyModule module, bool mirror)
        {
            var direct = module.View == BodyModule.ViewMode.OnMe;
            Emit(module, Matrix4x4.identity, direct, mirror);
            if (module.View == BodyModule.ViewMode.Clone) Emit(module, module.CloneMatrix, true, false);
        }

        private static void Emit(BodyModule module, Matrix4x4 m, bool direct, bool mirrored)
        {
            if (!direct && !mirrored) return;
            for (var i = 0; i < Bones.GetLength(0); i++)
            {
                int a = Bones[i, 0], b = Bones[i, 1];
                if (!Valid[a] || !Valid[b]) continue;
                var r = Bones[i, 2] * 0.01f * (module.Skeleton ? 0.12f : 1);
                var side = b is >= 8 and <= 12 or 19 or >= 70 and <= 76 ? Palette.Cyan : b is >= 13 and <= 17 or 45 or >= 77 ? Palette.Orange : Palette.Violet;
                var color = module.Skeleton ? side : Color.Lerp(side, Palette.Grey, 0.45f);
                Vector3 pa = m.MultiplyPoint3x4(Joint[a]), pb = m.MultiplyPoint3x4(Joint[b]);
                Gfx.Line(pa, pb, r, color, direct, mirrored);
                Gfx.Sphere(pb, r * (module.Skeleton ? 1.8f : 1.02f), color, direct, mirrored);
            }
            // Fingers: wrist -> five chains, joint indices as laid out in OVRPlugin.BoneId.
            foreach (var wrist in new[] { 19, 45 })
            {
                if (!Valid[wrist]) continue;
                var chain = wrist + 1;
                for (var f = 0; f < 5; f++)
                {
                    var previous = wrist;
                    var count = f == 0 ? 4 : 5;
                    for (var k = 0; k < count; k++, chain++)
                    {
                        if (!Valid[chain]) continue;
                        Vector3 pa = m.MultiplyPoint3x4(Joint[previous]), pb = m.MultiplyPoint3x4(Joint[chain]);
                        Gfx.Line(pa, pb, 0.007f, Palette.Skin, direct, mirrored);
                        Gfx.Sphere(pb, 0.008f, Palette.Skin, direct, mirrored);
                        previous = chain;
                    }
                }
            }
            if (module.Axes)
                for (var i = 0; i < Joint.Length; i++)
                    if (Valid[i] && (i < 18 || i >= 70)) Gfx.Axes(m.MultiplyPoint3x4(Joint[i]), m.rotation * JointRotation[i], 0.06f, mirrored);
            if (direct && module.View == BodyModule.ViewMode.Clone && Valid[Head])
            {
                var face = Lab.I.Get<FaceModule>();
                FaceView.Draw(m.MultiplyPoint3x4(Lab.Head.position - Lab.Head.forward * 0.085f), m.rotation * Lab.Head.rotation,
                    face && face.On ? face.Expressions : null, true, false);
            }
        }

        private static void DrawController(Vector3 p, Quaternion r, bool right)
        {
            var c = right ? Palette.Orange : Palette.Cyan;
            Gfx.Line(p + r * new Vector3(0, -0.02f, -0.10f), p + r * new Vector3(0, 0, -0.02f), 0.018f, Palette.White, false, true);
            Gfx.Ellipsoid(p, r, new Vector3(0.05f, 0.035f, 0.06f), Palette.White, false, true);
            Gfx.Sphere(p + r * new Vector3(0, 0.018f, 0.005f), 0.008f, c, false, true);
        }
    }

    /// <summary>Stylised face whose brows, eyelids, jaw and lips follow the face-tracking blendshapes.</summary>
    public static class FaceView
    {
        public static void Draw(Vector3 center, Quaternion rot, OVRFaceExpressions expressions, bool direct, bool mirrored, float scale = 1)
        {
            float W(OVRFaceExpressions.FaceExpression e) =>
                expressions && expressions.ValidExpressions && expressions.TryGetFaceExpressionWeight(e, out var w) ? w : 0;

            Vector3 P(float x, float y, float z) => center + rot * (new Vector3(x, y, z) * scale);

            var jaw = W(OVRFaceExpressions.FaceExpression.JawDrop);
            Gfx.Ellipsoid(P(0, 0.01f, 0), rot, new Vector3(0.155f, 0.225f, 0.185f) * scale, Palette.Skin, direct, mirrored);
            Gfx.Ellipsoid(P(0, -0.075f - jaw * 0.02f, 0.03f), rot, new Vector3(0.10f, 0.075f, 0.10f) * scale, Palette.Skin, direct, mirrored);
            Gfx.Ellipsoid(P(0, -0.012f, 0.095f), rot, new Vector3(0.022f, 0.04f, 0.03f) * scale, Palette.Skin * 0.95f, direct, mirrored);

            for (var s = -1; s <= 1; s += 2)
            {
                var left = s < 0;
                var closed = Mathf.Clamp01(W(left ? OVRFaceExpressions.FaceExpression.EyesClosedL : OVRFaceExpressions.FaceExpression.EyesClosedR));
                var wide = W(left ? OVRFaceExpressions.FaceExpression.UpperLidRaiserL : OVRFaceExpressions.FaceExpression.UpperLidRaiserR);
                var open = Mathf.Clamp(1 - closed + wide * 0.3f, 0.08f, 1.3f);
                Gfx.Ellipsoid(P(s * 0.032f, 0.02f, 0.083f), rot, new Vector3(0.032f, 0.022f * open, 0.014f) * scale, Color.white, direct, mirrored);
                if (open > 0.3f) Gfx.Ellipsoid(P(s * 0.032f, 0.02f, 0.0895f), rot, new Vector3(0.013f, 0.013f * Mathf.Min(1, open), 0.008f) * scale, new Color(0.05f, 0.1f, 0.25f), direct, mirrored);
                var inner = W(left ? OVRFaceExpressions.FaceExpression.InnerBrowRaiserL : OVRFaceExpressions.FaceExpression.InnerBrowRaiserR);
                var outer = W(left ? OVRFaceExpressions.FaceExpression.OuterBrowRaiserL : OVRFaceExpressions.FaceExpression.OuterBrowRaiserR);
                var lower = W(left ? OVRFaceExpressions.FaceExpression.BrowLowererL : OVRFaceExpressions.FaceExpression.BrowLowererR);
                Gfx.Line(P(s * 0.013f, 0.046f + inner * 0.014f - lower * 0.01f, 0.092f), P(s * 0.05f, 0.048f + outer * 0.014f - lower * 0.004f, 0.078f), 0.0035f * scale, new Color(0.2f, 0.16f, 0.2f), direct, mirrored);
            }

            var pucker = (W(OVRFaceExpressions.FaceExpression.LipPuckerL) + W(OVRFaceExpressions.FaceExpression.LipPuckerR)) * 0.5f;
            var stretch = (W(OVRFaceExpressions.FaceExpression.LipStretcherL) + W(OVRFaceExpressions.FaceExpression.LipStretcherR)) * 0.5f;
            var funnel = W(OVRFaceExpressions.FaceExpression.LipFunnelerLB);
            var half = Mathf.Clamp(0.028f + stretch * 0.01f - pucker * 0.012f - funnel * 0.006f, 0.01f, 0.045f);
            var upper = 0.002f + (W(OVRFaceExpressions.FaceExpression.UpperLipRaiserL) + W(OVRFaceExpressions.FaceExpression.UpperLipRaiserR)) * 0.005f + funnel * 0.004f;
            var lowerLip = 0.002f + jaw * 0.034f + (W(OVRFaceExpressions.FaceExpression.LowerLipDepressorL) + W(OVRFaceExpressions.FaceExpression.LowerLipDepressorR)) * 0.005f;
            float smileL = W(OVRFaceExpressions.FaceExpression.LipCornerPullerL) - W(OVRFaceExpressions.FaceExpression.LipCornerDepressorL);
            float smileR = W(OVRFaceExpressions.FaceExpression.LipCornerPullerR) - W(OVRFaceExpressions.FaceExpression.LipCornerDepressorR);
            const int n = 7;
            var y0 = -0.056f;
            var lip = new Color(0.86f, 0.32f, 0.42f);
            Gfx.Ellipsoid(P(0, y0 + (upper - lowerLip) * 0.5f, 0.078f), rot, new Vector3(half * 1.8f, (upper + lowerLip) * 0.95f, 0.02f) * scale, new Color(0.16f, 0.03f, 0.06f), direct, mirrored);
            for (var row = 0; row < 2; row++)
            {
                var previous = Vector3.zero;
                for (var i = 0; i <= n; i++)
                {
                    var t = i / (float)n * 2 - 1;
                    var arc = Mathf.Sqrt(Mathf.Max(0, 1 - t * t));
                    var corner = Mathf.Abs(t) * Mathf.Abs(t) * 0.014f * (t < 0 ? smileL : smileR);
                    var point = P(t * half, y0 + corner + (row == 0 ? upper * arc + 0.001f : -lowerLip * arc - 0.001f), 0.089f + pucker * 0.008f - t * t * 0.007f);
                    if (i > 0) Gfx.Line(previous, point, 0.0036f * scale, lip, direct, mirrored);
                    previous = point;
                }
            }
        }
    }
}
