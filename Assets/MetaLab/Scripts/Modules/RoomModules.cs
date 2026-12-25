using System.Collections.Generic;
using System.Linq;
using System.Text;
using Meta.XR;
using Meta.XR.EnvironmentDepth;
using Meta.XR.MRUtilityKit;
using UnityEngine;

namespace MetaLab
{
    /// <summary>The depth manager is shared: it runs while at least one module needs it.</summary>
    public static class DepthUse
    {
        private static readonly HashSet<string> Users = new();
        /// <summary>Set by the smoke test, which injects a synthetic depth texture.</summary>
        public static bool Synthetic;
        public static bool Available => Synthetic || Lab.I.depth.IsDepthAvailable;
        public static void Set(string id, bool on)
        {
            if (on) Users.Add(id); else Users.Remove(id);
            var d = Lab.I.depth;
            if (d.enabled != Users.Count > 0) d.enabled = Users.Count > 0;
        }
    }

    public class OcclusionModule : LabModule
    {
        private OcclusionShadersMode _mode = OcclusionShadersMode.SoftOcclusion;
        private bool _models = true;
        private float _nextSwap;

        public override void Setup()
        {
            Id = "occlusion"; Title = "Dynamic occlusion"; Category = ModuleCatalog.Space;
            Requires = new[] { "passthrough" }; Permissions = new[] { MetaLab.Permissions.Scene };
            Info = "Real objects, people and your own hands hide virtual objects correctly, using the live depth sensor. Walk around the floating orbs or put your hand in front of them, of this menu, or of a controller.";
            Choice("Edges", new[] { OcclusionShadersMode.SoftOcclusion, OcclusionShadersMode.HardOcclusion }, () => _mode, v => { _mode = v; if (On) L.depth.OcclusionShadersMode = v; });
            Toggle("Hide the menu too", () => Occluded.Menu, v => Occluded.Menu = v);
            Toggle("Hide controllers and hands", () => _models, v => { _models = v; _nextSwap = 0; if (!v) Occluded.RestoreModels(); });
            Toggle("Remove hands from depth", () => L.depth.RemoveHands, v => L.depth.RemoveHands = v);
        }

        public override string Unsupported() => EnvironmentDepthManager.IsSupported ? null : "Depth API is not available here";
        protected override void TurnOn() { L.depth.OcclusionShadersMode = _mode; DepthUse.Set(Id, true); _nextSwap = 0; }
        protected override void TurnOff() { L.depth.OcclusionShadersMode = OcclusionShadersMode.None; DepthUse.Set(Id, false); Occluded.RestoreModels(); }

        public override void Tick()
        {
            if (_models && Time.unscaledTime > _nextSwap)
            {
                _nextSwap = Time.unscaledTime + 0.5f;
                Occluded.SwapModels();
            }
            for (var i = 0; i < 10; i++)
            {
                var a = i / 10f * Mathf.PI * 2 + Time.time * 0.12f;
                Gfx.Sphere(new Vector3(Mathf.Cos(a) * 1.5f, 1.05f + Mathf.Sin(a * 3 + Time.time) * 0.3f, Mathf.Sin(a) * 1.5f), 0.09f, Palette.Cycle[i % 6]);
            }
        }

        public override void Status(StringBuilder s) => s.AppendLine($"Depth available: {YesNo(L.depth.IsDepthAvailable)}");
    }

    public class DepthScanModule : LabModule
    {
        private enum View { HeatMap, Contours, SonarPulse }
        private View _view = View.SonarPulse;
        private float _range = 4;
        private Material _around, _panel;
        private Transform _sphere;

        public override void Setup()
        {
            Id = "depthscan"; Title = "Depth sensor view"; Category = ModuleCatalog.Space;
            Requires = new[] { "passthrough" }; Permissions = new[] { MetaLab.Permissions.Scene };
            Info = "See what the depth sensor sees: painted over the real world as a heat map, contour lines or a sonar pulse, plus the raw depth image on a floating panel.";
            EnumChoice("Style", () => _view, v => _view = v);
            Slider("Range (m)", () => _range, v => _range = v, 1, 10, 0.5f, "0.0");
        }

        public override string Unsupported() => EnvironmentDepthManager.IsSupported ? null : "Depth API is not available here";

        protected override void TurnOn()
        {
            DepthUse.Set(Id, true);
            var shader = Lab.FindShader("MetaLab/DepthScan");
            _around = new Material(shader);
            _panel = new Material(shader) { renderQueue = 3050 };
            _panel.SetFloat("_Panel", 1);
            var go = Own(new GameObject("ScanSphere", typeof(MeshFilter), typeof(MeshRenderer)));
            go.GetComponent<MeshFilter>().sharedMesh = Gfx.SphereMesh;
            go.GetComponent<MeshRenderer>().sharedMaterial = _around;
            go.transform.localScale = Vector3.one * 16;
            _sphere = go.transform;
            var quad = Own(Gfx.Quad("DepthPanel", _panel));
            quad.transform.position = Lab.InFront(1.1f, 0.85f, 0);
            quad.transform.localScale = Vector3.one * 0.45f;
            Lab.FaceHead(quad.transform);
            quad.AddComponent<BoxCollider>().size = new Vector3(1, 1, 0.02f);
            quad.AddComponent<Grabbable>().KeepUpright = true;
        }

        protected override void TurnOff()
        {
            DepthUse.Set(Id, false);
            if (_around) Destroy(_around);
            if (_panel) Destroy(_panel);
        }

        public override void Tick()
        {
            var ready = DepthUse.Available;
            _sphere.gameObject.SetActive(ready);
            _sphere.position = Lab.HeadPosition;
            foreach (var m in new[] { _around, _panel }) { m.SetFloat("_MaxDepth", _range); m.SetFloat("_Alpha", 0.8f); }
            _around.SetFloat("_Mode", (int)_view);
            _panel.SetFloat("_Mode", 0);
        }

        public override void Status(StringBuilder s) => s.AppendLine($"Depth available: {YesNo(L.depth.IsDepthAvailable)}");
    }

    public class EnvironmentRaycastModule : LabModule
    {
        private readonly List<(Pose pose, Vector3 size, Color color)> _placed = new();
        private string _last = "no hit yet";
        private float _size = 0.15f;

        public override void Setup()
        {
            Id = "envraycast"; Title = "Instant raycast"; Category = ModuleCatalog.Space;
            Requires = new[] { "passthrough" }; Permissions = new[] { MetaLab.Permissions.Scene };
            Info = "Point at any real surface: the ray lands on it and shows its normal, with no room scan. Trigger or pinch places a box, only where it fits.";
            Slider("Box size (m)", () => _size, v => _size = v, 0.05f, 0.5f, 0.05f);
            Button("Clear boxes", () => _placed.Clear());
        }

        public override string Unsupported() => EnvironmentRaycastManager.IsSupported ? null : "environment raycasting is not available here";
        protected override void TurnOn() => L.raycaster.enabled = true;
        protected override void TurnOff() { L.raycaster.enabled = false; _placed.Clear(); }

        public override void Tick()
        {
            foreach (var (pose, size, color) in _placed) Gfx.Cube(pose.position, pose.rotation, size, color);
            foreach (var p in L.Pointers)
            {
                if (!p.Valid || p.OverUi || p.Held) continue;
                if (!L.raycaster.Raycast(p.Ray, out var hit))
                {
                    _last = hit.status.ToString();
                    continue;
                }
                _last = $"{Vector3.Distance(p.Origin, hit.point):0.00} m, normal confidence {hit.normalConfidence:0.00}";
                Gfx.Line(p.Origin + p.Direction * 0.1f, hit.point, 0.0015f, Palette.Green);
                Gfx.Sphere(hit.point, 0.012f, Palette.Green);
                Gfx.Line(hit.point, hit.point + hit.normal * 0.15f, 0.003f, Palette.Orange);
                if (!p.ClickDown) continue;
                var box = Vector3.one * _size;
                if (L.raycaster.PlaceBox(p.Ray, box, Vector3.up, out var placed))
                {
                    var flat = Mathf.Abs(placed.normal.y) > 0.7f;
                    var rot = flat ? Quaternion.LookRotation(Vector3.ProjectOnPlane(p.Direction, Vector3.up), Vector3.up) : Quaternion.LookRotation(placed.normal, Vector3.up);
                    _placed.Add((new Pose(placed.point + placed.normal * (_size / 2), rot), box, Palette.Cycle[_placed.Count % 6]));
                    p.Pulse(0.6f);
                }
                else Lab.Toast("The box doesn't fit there.");
            }
        }

        public override void Status(StringBuilder s) => s.AppendLine($"Supported: {YesNo(EnvironmentRaycastManager.IsSupported)}").AppendLine($"Last hit: {_last}").AppendLine($"Boxes placed: {_placed.Count}");
    }

    public class RoomModule : LabModule
    {
        private bool _labels = true, _mesh = true, _busy;
        private string _result = "not loaded";
        private Material _material;
        private readonly List<(MRUKAnchor anchor, TMPro.TextMeshPro label)> _labelObjects = new();
        private readonly List<GameObject> _meshes = new();
        private readonly List<(Vector3 p, Vector3 n)> _spawned = new();
        private int _sample;

        public MRUKRoom Room => L.mruk && L.mruk.Rooms.Count > 0 ? L.mruk.GetCurrentRoom() : null;
        public bool Loaded => Room != null;

        public override void Setup()
        {
            Id = "room"; Title = "Room model"; Category = ModuleCatalog.Space;
            Permissions = new[] { MetaLab.Permissions.Scene };
            Info = "Loads your scanned room: walls, floor, tables, doors, windows, sofas and the full triangle mesh, each with its label. World lock keeps virtual content aligned with it.";
            Button("Scan or edit my room", async () =>
            {
                await OVRScene.RequestSpaceSetup();
                if (On) LoadDevice();
            });
            Button("Reload from headset", LoadDevice);
            Button("Load a sample room", LoadSample);
            Button("Scatter objects on surfaces", Scatter);
            Toggle("Labels", () => _labels, v => { _labels = v; if (On) Build(); });
            Toggle("Surfaces", () => _mesh, v => { _mesh = v; if (On) Build(); });
            Toggle("World lock", () => L.mruk.EnableWorldLock, v => L.mruk.EnableWorldLock = v);
        }

        protected override void TurnOn()
        {
            _material = new Material(Lab.FindShader("MetaLab/Grid"));
            _material.SetColor("_BaseColor", new Color(0.05f, 0.25f, 0.4f, 0.12f));
            L.mruk.RegisterSceneLoadedCallback(Build);
            if (Loaded) Build(); else LoadDevice();
        }

        protected override void TurnOff()
        {
            L.mruk.SceneLoadedEvent.RemoveListener(Build);
            Clear();
            _spawned.Clear();
            L.mruk.ClearScene();
            _result = "not loaded";
            if (_material) Destroy(_material);
        }

        private async void LoadDevice()
        {
            if (!On && !L) return;
            if (_busy) return;
            _busy = true;
            _result = "loading...";
            try { _result = Nice((await L.mruk.LoadSceneFromDevice(requestSceneCaptureIfNoDataFound: false)).ToString()); }
            catch (System.Exception e) { Fail(e); }
            _busy = false;
            if (On && !Loaded) Lab.Toast("No room found. Use \"Scan or edit my room\", or load a sample room.");
        }

        public bool Busy => _busy;

        public async void LoadSample()
        {
            if (!On) { Lab.Toast("Turn the room model on first."); return; }
            if (_busy) { Lab.Toast("Still loading, try again in a few seconds."); return; }
            if (L.sampleRooms.Length == 0) return;
            _busy = true;
            try { _result = "sample: " + Nice((await L.mruk.LoadSceneFromJsonString(L.sampleRooms[_sample++ % L.sampleRooms.Length].text)).ToString()); }
            catch (System.Exception e) { Fail(e); }
            _busy = false;
        }

        private void Clear()
        {
            foreach (var g in _meshes) if (g) Destroy(g);
            foreach (var (_, l) in _labelObjects) if (l) Destroy(l.gameObject);
            _meshes.Clear();
            _labelObjects.Clear();
        }

        /// <summary>Creates a collider (always) and an optional visual for every plane, volume and mesh of the room.</summary>
        private void Build()
        {
            Clear();
            if (!On || Room == null) return;
            foreach (var a in Room.Anchors)
            {
                if (a.PlaneRect.HasValue)
                {
                    var r = a.PlaneRect.Value;
                    Surface(a, Gfx.BuildQuad(), new Vector3(r.center.x, r.center.y, 0), new Vector3(r.width, r.height, 0.01f), false);
                }
                if (a.VolumeBounds.HasValue) Surface(a, Gfx.CubeMesh, a.VolumeBounds.Value.center, a.VolumeBounds.Value.size, false);
                if (a.HasAnyLabel(MRUKAnchor.SceneLabels.GLOBAL_MESH) && a.GlobalMesh) Surface(a, a.GlobalMesh, Vector3.zero, Vector3.one, true);
                if (!_labels || a.HasAnyLabel(MRUKAnchor.SceneLabels.GLOBAL_MESH)) continue;
                _labelObjects.Add((a, Lab.Label(Nice(a.Label.ToString().ToLowerInvariant()), a.GetAnchorCenter(), 0.9f)));
            }
        }

        private void Surface(MRUKAnchor anchor, Mesh mesh, Vector3 position, Vector3 scale, bool isMesh)
        {
            var go = new GameObject("Surface " + anchor.Label, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(anchor.transform, false);
            go.transform.localPosition = position;
            go.transform.localScale = scale;
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = _material;
            renderer.enabled = _mesh;
            if (isMesh) go.AddComponent<MeshCollider>().sharedMesh = mesh;
            else go.AddComponent<BoxCollider>().size = Vector3.one;
            _meshes.Add(go);
        }

        private void Scatter()
        {
            _spawned.Clear();
            if (Room == null) { Lab.Toast("Load a room first."); return; }
            for (var i = 0; i < 40; i++)
                if (Room.GenerateRandomPositionOnSurface(MRUK.SurfaceType.FACING_UP, 0.08f, new LabelFilter(), out var p, out var n))
                    _spawned.Add((p, n));
            Lab.Toast($"{_spawned.Count} objects placed on horizontal surfaces.");
        }

        public override void Tick()
        {
            foreach (var (_, l) in _labelObjects) if (l) Lab.FaceHead(l.transform, false);
            for (var i = 0; i < _spawned.Count; i++)
            {
                var (p, n) = _spawned[i];
                Gfx.Line(p, p + n * 0.09f, 0.006f, Palette.Green);
                Gfx.Sphere(p + n * 0.11f, 0.025f, Palette.Cycle[i % 6]);
            }
        }

        public override void Status(StringBuilder s)
        {
            s.AppendLine($"Load result: {_result}").AppendLine($"World lock active: {YesNo(L.mruk.IsWorldLockActive)}");
            var room = Room;
            if (room == null) return;
            var b = room.GetRoomBounds().size;
            s.AppendLine($"Rooms: {L.mruk.Rooms.Count}   size {b.x:0.0} x {b.y:0.0} x {b.z:0.0} m");
            s.AppendLine($"You are inside: {YesNo(room.IsPositionInRoom(Lab.HeadPosition))}");
            foreach (var g in room.Anchors.GroupBy(a => a.Label)) s.AppendLine($"  {Nice(g.Key.ToString().ToLowerInvariant())}: {g.Count()}");
        }
    }

    public class RoomPhysicsModule : LabModule
    {
        private readonly List<Rigidbody> _balls = new();
        private bool _zeroG;
        private PhysicsMaterial _bouncy;

        public override void Setup()
        {
            Id = "physics"; Title = "Balls in my room"; Category = ModuleCatalog.Space; Requires = new[] { "room" };
            Info = "Trigger or pinch throws balls that bounce on your real walls, floor and furniture. Grab one with grip or pinch and throw it.";
            Toggle("Zero gravity", () => _zeroG, v => { _zeroG = v; foreach (var b in _balls) if (b) b.useGravity = !v; });
            Button("Remove balls", ClearBalls);
        }

        protected override void TurnOn() => _bouncy = new PhysicsMaterial { bounciness = 0.75f, bounceCombine = PhysicsMaterialCombine.Maximum };
        protected override void TurnOff() { ClearBalls(); if (_bouncy) Destroy(_bouncy); }
        private void ClearBalls() { foreach (var b in _balls) if (b) Destroy(b.gameObject); _balls.Clear(); }

        public override void Tick()
        {
            foreach (var p in L.Pointers)
            {
                if (!p.ClickDown || p.OverUi || p.Held) continue;
                var go = new GameObject("Ball");
                go.transform.position = p.Tip + p.Direction * 0.08f;
                var col = go.AddComponent<SphereCollider>();
                col.radius = 0.05f;
                col.sharedMaterial = _bouncy;
                var body = go.AddComponent<Rigidbody>();
                body.mass = 0.2f;
                body.useGravity = !_zeroG;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                body.linearVelocity = p.Direction * 4;
                go.AddComponent<Grabbable>();
                _balls.Add(body);
                p.Pulse(0.7f, 0.03f);
                if (_balls.Count <= 60) continue;
                if (_balls[0]) Destroy(_balls[0].gameObject);
                _balls.RemoveAt(0);
            }
            for (var i = _balls.Count - 1; i >= 0; i--)
            {
                if (!_balls[i]) { _balls.RemoveAt(i); continue; }
                if (_balls[i].position.y < -8) { Destroy(_balls[i].gameObject); _balls.RemoveAt(i); continue; }
                Gfx.Sphere(_balls[i].position, 0.05f, Palette.Cycle[i % 6], true, true);
            }
        }

        public override void Status(StringBuilder s) => s.AppendLine($"Balls: {_balls.Count}");
    }

    /// <summary>
    /// Breakable room mesh. MRUK has DestructibleGlobalMeshSpawner for this, but its native segmentation corrupts the heap
    /// in v210 (reproducible in the editor with MRUK's own sample rooms), so the mesh is cut into cells in C# instead.
    /// </summary>
    public class DestructibleRoomModule : LabModule
    {
        private const float Cell = 0.55f; // About 300 chunks for a typical room, each one a draw call.
        private GameObject _root;
        private MRUKRoom _room;
        private Material _material;
        private readonly List<Mesh> _meshes = new();
        private int _broken;

        public override void Setup()
        {
            Id = "destructible"; Title = "Break my walls"; Category = ModuleCatalog.Space; Requires = new[] { "passthrough", "room" }; Conflicts = new[] { "vrworld", "window" };
            Info = "Covers your scanned room with a virtual skin cut into chunks. Shoot it with trigger or pinch to blow holes in it and see the real room behind.";
            Button("Rebuild walls", Remove);
        }

        protected override void TurnOn()
        {
            _broken = 0;
            _material = new Material(Lab.FindShader("MetaLab/Grid"));
            _material.SetColor("_BaseColor", new Color(0.10f, 0.12f, 0.2f, 1));
            _material.SetFloat("_Cell", 0.2f);
            _material.SetFloat("_ZWrite", 1);
        }

        protected override void TurnOff() { Remove(); if (_material) Destroy(_material); }

        private void Remove()
        {
            if (_root) Destroy(_root);
            foreach (var m in _meshes) if (m) Destroy(m);
            _meshes.Clear();
            _root = null;
            _room = null;
        }

        private void Build(MRUKRoom room, Mesh source)
        {
            _room = room;
            _root = new GameObject("BreakableRoom");
            _root.transform.SetParent(room.GlobalMeshAnchor.transform, false);
            var vertices = source.vertices;
            var triangles = source.triangles;
            var cells = new Dictionary<Vector3Int, List<Vector3>>();
            for (var i = 0; i + 2 < triangles.Length; i += 3)
            {
                Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                var key = Vector3Int.FloorToInt((a + b + c) / (3 * Cell));
                if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<Vector3>();
                list.Add(a); list.Add(b); list.Add(c);
            }
            foreach (var points in cells.Values)
            {
                var mesh = new Mesh { name = "Chunk", indexFormat = points.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
                mesh.SetVertices(points);
                mesh.SetTriangles(Enumerable.Range(0, points.Count).ToArray(), 0);
                mesh.RecalculateNormals();
                _meshes.Add(mesh);
                var go = new GameObject("Chunk", typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider));
                go.transform.SetParent(_root.transform, false);
                go.GetComponent<MeshFilter>().sharedMesh = mesh;
                go.GetComponent<MeshRenderer>().sharedMaterial = _material;
                go.GetComponent<MeshCollider>().sharedMesh = mesh;
            }
        }

        public override void Tick()
        {
            var room = L.Get<RoomModule>().Room;
            if (_root && _room != room) Remove();
            if (!_root)
            {
                var mesh = room && room.GlobalMeshAnchor ? room.GlobalMeshAnchor.GlobalMesh : null;
                if (!mesh) return;
                Build(room, mesh);
            }
            foreach (var p in L.Pointers)
            {
                if (!p.ClickDown || p.OverUi) continue;
                foreach (var hit in Physics.RaycastAll(p.Ray, 12).OrderBy(h => h.distance))
                {
                    if (hit.collider.transform.parent != _root.transform) continue;
                    Break(hit.point, 0.3f);
                    p.Pulse(1, 0.06f);
                    break;
                }
            }
        }

        public int Break(Vector3 point, float radius)
        {
            var n = 0;
            foreach (var near in Physics.OverlapSphere(point, radius))
            {
                if (!_root || near.transform.parent != _root.transform) continue;
                Destroy(near.gameObject);
                n++;
            }
            _broken += n;
            return n;
        }

        public override void Status(StringBuilder s)
        {
            var room = L.Get<RoomModule>().Room;
            s.AppendLine($"Room mesh present: {YesNo(room && room.GlobalMeshAnchor)}");
            s.AppendLine($"Chunks left: {(_root ? _root.transform.childCount : 0)}").AppendLine($"Chunks destroyed: {_broken}");
        }
    }

    public class RoomGuardianModule : LabModule
    {
        private RoomGuardian _guardian;
        private EffectMesh _effect;

        public override void Setup()
        {
            Id = "guardian"; Title = "Room-shaped guardian"; Category = ModuleCatalog.Space; Requires = new[] { "room" };
            Info = "A safety grid shaped like your actual room and furniture instead of a drawn circle. It fades in as you get close. Best with the virtual world on.";
            Slider("Appears at (m)", () => _guardian ? _guardian.GuardianDistance : 1, v => { if (_guardian) _guardian.GuardianDistance = v; }, 0.3f, 3, 0.1f, "0.0");
        }

        protected override void TurnOn()
        {
            var go = Own(new GameObject("RoomGuardian"));
            go.SetActive(false);
            _effect = go.AddComponent<EffectMesh>();
            _effect.SpawnOnStart = MRUK.RoomFilter.None;
            _effect.MeshMaterial = L.guardianMaterial;
            _effect.Labels = ~MRUKAnchor.SceneLabels.GLOBAL_MESH;
            _guardian = go.AddComponent<RoomGuardian>();
            _guardian.GuardianMaterial = L.guardianMaterial;
            go.SetActive(true);
            _built = false;
        }

        private bool _built;
        public override void Tick()
        {
            if (_built || !L.Get<RoomModule>().Loaded) return;
            _built = true;
            _effect.CreateMesh();
        }

        protected override void TurnOff() { if (_effect) _effect.DestroyMesh(); }
        public override void Status(StringBuilder s) => s.AppendLine($"Built: {YesNo(_built)}");
    }
}
