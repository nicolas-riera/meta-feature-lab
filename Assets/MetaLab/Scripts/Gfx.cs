using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MetaLab
{
    /// <summary>
    /// Immediate-mode instanced primitives. Anything drawn with mirrored = true is also reflected in the
    /// <see cref="MirrorModule"/>, which gives a stereo-correct mirror without a second camera.
    /// </summary>
    public static class Gfx
    {
        private const int ChunkSize = 250;

        private class Batch
        {
            public Mesh Mesh;
            public readonly List<Matrix4x4> Matrices = new();
            public readonly List<Vector4> Colors = new();
        }

        private static readonly Dictionary<Mesh, Batch> Direct = new();
        private static readonly Dictionary<Mesh, Batch> Reflected = new();
        private static readonly Matrix4x4[] MatrixChunk = new Matrix4x4[ChunkSize];
        private static readonly Vector4[] ColorChunk = new Vector4[ChunkSize];
        private static readonly int ColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int MirrorMatrixId = Shader.PropertyToID("_MirrorWorldToLocal");
        private static MaterialPropertyBlock _block;
        private static Material _material, _mirrorMaterial;

        public static Mesh SphereMesh { get; private set; }
        public static Mesh CylinderMesh { get; private set; }
        public static Mesh CubeMesh { get; private set; }

        /// <summary>Set by the mirror while it is visible.</summary>
        public static Transform Mirror;
        public static int LastInstanceCount { get; private set; }

        public static void Init()
        {
            _block = new MaterialPropertyBlock();
            var shader = Lab.FindShader("MetaLab/Surface");
            _material = new Material(shader) { enableInstancing = true };
            _mirrorMaterial = new Material(shader) { enableInstancing = true, renderQueue = 1990 };
            _mirrorMaterial.SetFloat("_MirrorClip", 1);
            SphereMesh = BuildSphere(12, 8);
            CylinderMesh = BuildCylinder(10);
            CubeMesh = BuildCube();
            Direct.Clear();
            Reflected.Clear();
        }

        public static void Draw(Mesh mesh, Matrix4x4 matrix, Color color, bool direct = true, bool mirrored = false)
        {
            if (direct) Add(Direct, mesh, matrix, color);
            if (mirrored && Mirror) Add(Reflected, mesh, matrix, color);
        }

        public static void Sphere(Vector3 p, float radius, Color c, bool direct = true, bool mirrored = false) =>
            Draw(SphereMesh, Matrix4x4.TRS(p, Quaternion.identity, Vector3.one * (radius * 2)), c, direct, mirrored);

        public static void Ellipsoid(Vector3 p, Quaternion r, Vector3 size, Color c, bool direct = true, bool mirrored = false) =>
            Draw(SphereMesh, Matrix4x4.TRS(p, r, size), c, direct, mirrored);

        public static void Cube(Vector3 p, Quaternion r, Vector3 size, Color c, bool direct = true, bool mirrored = false) =>
            Draw(CubeMesh, Matrix4x4.TRS(p, r, size), c, direct, mirrored);

        public static void Line(Vector3 a, Vector3 b, float radius, Color c, bool direct = true, bool mirrored = false)
        {
            if (TryLineMatrix(a, b, radius, out var m)) Draw(CylinderMesh, m, c, direct, mirrored);
        }

        public static bool TryLineMatrix(Vector3 a, Vector3 b, float radius, out Matrix4x4 m)
        {
            var d = b - a;
            var len = d.magnitude;
            m = default;
            if (len < 1e-5f || float.IsNaN(len)) return false;
            m = Matrix4x4.TRS((a + b) * 0.5f, Quaternion.FromToRotation(Vector3.up, d / len), new Vector3(radius * 2, len, radius * 2));
            return true;
        }

        public static void Axes(Vector3 p, Quaternion r, float size, bool mirrored = false)
        {
            Line(p, p + r * Vector3.right * size, size * 0.04f, Palette.Red, true, mirrored);
            Line(p, p + r * Vector3.up * size, size * 0.04f, Palette.Green, true, mirrored);
            Line(p, p + r * Vector3.forward * size, size * 0.04f, Palette.Blue, true, mirrored);
        }

        public static void WireBox(Vector3 center, Quaternion r, Vector3 size, float radius, Color c)
        {
            var h = size * 0.5f;
            for (var axis = 0; axis < 3; axis++)
            for (var i = 0; i < 4; i++)
            {
                var a = Vector3.zero;
                a[axis] = -h[axis];
                a[(axis + 1) % 3] = (i & 1) == 0 ? -h[(axis + 1) % 3] : h[(axis + 1) % 3];
                a[(axis + 2) % 3] = (i & 2) == 0 ? -h[(axis + 2) % 3] : h[(axis + 2) % 3];
                var b = a;
                b[axis] = h[axis];
                Line(center + r * a, center + r * b, radius, c);
            }
        }

        private static void Add(Dictionary<Mesh, Batch> set, Mesh mesh, Matrix4x4 matrix, Color color)
        {
            if (float.IsNaN(matrix.m03) || float.IsNaN(matrix.m00)) return;
            if (!set.TryGetValue(mesh, out var b)) set[mesh] = b = new Batch { Mesh = mesh };
            b.Matrices.Add(matrix);
            b.Colors.Add(color.linear);
        }

        /// <summary>Submits everything queued this frame. Called once at the very end of LateUpdate.</summary>
        public static void Flush()
        {
            LastInstanceCount = 0;
            Submit(Direct, _material, null);
            if (Mirror)
            {
                var toLocal = Mirror.worldToLocalMatrix;
                _mirrorMaterial.SetMatrix(MirrorMatrixId, toLocal);
                Submit(Reflected, _mirrorMaterial, Mirror.localToWorldMatrix * Matrix4x4.Scale(new Vector3(1, 1, -1)) * toLocal);
            }
            foreach (var b in Reflected.Values) { b.Matrices.Clear(); b.Colors.Clear(); }
        }

        private static void Submit(Dictionary<Mesh, Batch> set, Material material, Matrix4x4? pre)
        {
            foreach (var b in set.Values)
            {
                for (var start = 0; start < b.Matrices.Count; start += ChunkSize)
                {
                    var n = Mathf.Min(ChunkSize, b.Matrices.Count - start);
                    for (var i = 0; i < n; i++)
                    {
                        MatrixChunk[i] = pre.HasValue ? pre.Value * b.Matrices[start + i] : b.Matrices[start + i];
                        ColorChunk[i] = b.Colors[start + i];
                    }
                    _block.Clear();
                    _block.SetVectorArray(ColorId, ColorChunk);
                    var rp = new RenderParams(material)
                    {
                        matProps = _block,
                        worldBounds = new Bounds(Lab.HeadPosition, Vector3.one * 200),
                        shadowCastingMode = ShadowCastingMode.Off,
                        receiveShadows = false,
                    };
                    Graphics.RenderMeshInstanced(rp, b.Mesh, 0, MatrixChunk, n);
                    LastInstanceCount += n;
                }
                b.Matrices.Clear();
                b.Colors.Clear();
            }
        }

        private static Mesh BuildSphere(int seg, int rings)
        {
            var v = new List<Vector3>();
            var t = new List<int>();
            for (var y = 0; y <= rings; y++)
            for (var x = 0; x <= seg; x++)
            {
                float a = Mathf.PI * y / rings, b = 2 * Mathf.PI * x / seg;
                v.Add(new Vector3(Mathf.Sin(a) * Mathf.Cos(b), Mathf.Cos(a), Mathf.Sin(a) * Mathf.Sin(b)));
            }
            for (var y = 0; y < rings; y++)
            for (var x = 0; x < seg; x++)
            {
                int i = y * (seg + 1) + x, j = i + seg + 1;
                t.AddRange(new[] { i, i + 1, j, j, i + 1, j + 1 });
            }
            var m = new Mesh { name = "LabSphere" };
            m.SetVertices(v.ConvertAll(p => p * 0.5f));
            m.SetNormals(v);
            m.SetTriangles(t, 0);
            return m;
        }

        private static Mesh BuildCylinder(int seg)
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var t = new List<int>();
            for (var x = 0; x <= seg; x++)
            {
                var a = 2 * Mathf.PI * x / seg;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                v.Add(d * 0.5f - Vector3.up * 0.5f); n.Add(d);
                v.Add(d * 0.5f + Vector3.up * 0.5f); n.Add(d);
                if (x == seg) break;
                var i = x * 2;
                t.AddRange(new[] { i, i + 1, i + 2, i + 2, i + 1, i + 3 });
            }
            foreach (var s in new[] { -1f, 1f })
            {
                var c = v.Count;
                v.Add(Vector3.up * (0.5f * s)); n.Add(Vector3.up * s);
                for (var x = 0; x <= seg; x++)
                {
                    var a = 2 * Mathf.PI * x / seg;
                    v.Add(new Vector3(Mathf.Cos(a) * 0.5f, 0.5f * s, Mathf.Sin(a) * 0.5f)); n.Add(Vector3.up * s);
                    if (x < seg) t.AddRange(new[] { c, c + 1 + x, c + 2 + x });
                }
            }
            var m = new Mesh { name = "LabCylinder" };
            m.SetVertices(v); m.SetNormals(n); m.SetTriangles(t, 0);
            return m;
        }

        private static Mesh BuildCube()
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var t = new List<int>();
            for (var axis = 0; axis < 3; axis++)
            foreach (var s in new[] { -1f, 1f })
            {
                Vector3 d = Vector3.zero, u = Vector3.zero, w = Vector3.zero;
                d[axis] = s; u[(axis + 1) % 3] = 1; w[(axis + 2) % 3] = 1;
                var i = v.Count;
                v.Add((d - u - w) * 0.5f); v.Add((d + u - w) * 0.5f); v.Add((d + u + w) * 0.5f); v.Add((d - u + w) * 0.5f);
                for (var k = 0; k < 4; k++) n.Add(d);
                t.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            }
            var m = new Mesh { name = "LabCube" };
            m.SetVertices(v); m.SetNormals(n); m.SetTriangles(t, 0);
            return m;
        }

        /// <summary>Unit quad in XY, readable from its -Z side, with vertex colours and normals.</summary>
        public static Mesh BuildQuad()
        {
            var m = new Mesh { name = "LabQuad" };
            m.vertices = new[] { new Vector3(-.5f, -.5f), new Vector3(.5f, -.5f), new Vector3(.5f, .5f), new Vector3(-.5f, .5f) };
            m.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            m.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            return m;
        }

        public static GameObject Quad(string name, Material material, Transform parent = null)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = BuildQuad();
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }
    }

    public static class Palette
    {
        public static readonly Color Red = new(1f, 0.32f, 0.35f);
        public static readonly Color Green = new(0.35f, 0.92f, 0.52f);
        public static readonly Color Blue = new(0.33f, 0.62f, 1f);
        public static readonly Color Cyan = new(0.30f, 0.88f, 1f);
        public static readonly Color Orange = new(1f, 0.66f, 0.26f);
        public static readonly Color Violet = new(0.72f, 0.5f, 1f);
        public static readonly Color White = new(0.94f, 0.96f, 1f);
        public static readonly Color Grey = new(0.55f, 0.60f, 0.70f);
        public static readonly Color Skin = new(0.62f, 0.72f, 0.92f);
        public static readonly Color[] Cycle = { Cyan, Orange, Violet, Green, Red, Blue };
    }
}
