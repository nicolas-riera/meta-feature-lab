using System.Collections.Generic;
using System.Linq;
using System.Text;
using Meta.XR.MRUtilityKit;
using UnityEngine;
using UnityEngine.AI;

namespace MetaLab
{
    /// <summary>Compares the predicted hand pose used for rendering with the last pose the cameras really measured.</summary>
    public class HandPredictionModule : LabModule
    {
        private readonly OVRPlugin.HandState[] _raw = new OVRPlugin.HandState[2];
        private readonly OVRPlugin.HandState[] _predicted = new OVRPlugin.HandState[2];
        private bool _available;
        private readonly float[] _gap = new float[2], _maxGap = new float[2], _ms = new float[2];

        public override void Setup()
        {
            Id = "prediction"; Title = "Prediction ghost"; Category = ModuleCatalog.Hands; Requires = new[] { "hands" };
            Info = "The headset predicts where your hands will be when the frame is shown. Orange is the last measured wrist pose, cyan the predicted one. Shake your hands and watch the gap: that is the latency being hidden from you.";
            Button("Reset maximum", () => _maxGap[0] = _maxGap[1] = 0);
        }

        public override void Tick()
        {
            for (var i = 0; i < 2; i++)
            {
                var hand = i == 0 ? OVRPlugin.Hand.HandLeft : OVRPlugin.Hand.HandRight;
                if (!L.Pointers[i].HandActive || !OVRPlugin.GetHandState(OVRPlugin.Step.Render, hand, ref _predicted[i]) || !OVRPlugin.GetUnextrapolatedHandState(hand, ref _raw[i]) || _raw[i].SampleTimeStamp <= 0) { _gap[i] = 0; continue; }
                _available = true;
                var a = Lab.Tracking.TransformPoint(_raw[i].RootPose.ToOVRPose().position);
                var b = Lab.Tracking.TransformPoint(_predicted[i].RootPose.ToOVRPose().position);
                _gap[i] = Vector3.Distance(a, b);
                _maxGap[i] = Mathf.Max(_maxGap[i], _gap[i]);
                _ms[i] = (float)((_predicted[i].RequestedTimeStamp - _raw[i].SampleTimeStamp) * 1000);
                Gfx.Sphere(a, 0.02f, Palette.Orange);
                Gfx.Sphere(b, 0.02f, Palette.Cyan);
                Gfx.Line(a, b, 0.004f, Palette.White);
            }
        }

        public override void Status(StringBuilder s)
        {
            if (!_available) { s.AppendLine("Waiting for a tracked hand. Older Horizon OS versions don't expose the measured pose."); return; }
            for (var i = 0; i < 2; i++) s.AppendLine($"{(i == 0 ? "Left" : "Right")}: {_gap[i] * 1000:0} mm now, {_maxGap[i] * 1000:0} mm max, {_ms[i]:0} ms ahead");
        }
    }

    /// <summary>MRUK queries: what am I pointing at, the key wall, seats, and the nearest surface.</summary>
    public class RoomQueryModule : LabModule
    {
        private TMPro.TextMeshPro _label;
        private string _under = "-", _near = "-";
        private int _seats;

        public override void Setup()
        {
            Id = "roomquery"; Title = "Room intelligence"; Category = ModuleCatalog.Space; Requires = new[] { "room" };
            Info = "Questions an app can ask about your room: what is this surface, where can someone sit, which wall is the main one, what is the closest object, and how content should be aligned on it.";
        }

        protected override void TurnOn() => _label = Own(Lab.Label("", Vector3.zero, 0.5f));

        public override void Tick()
        {
            var room = L.Get<RoomModule>().Room;
            _label.gameObject.SetActive(false);
            if (!room) return;

            _seats = 0;
            foreach (var pose in room.GetSeatPoses())
            {
                _seats++;
                Gfx.Cube(pose.position, pose.rotation, new Vector3(0.4f, 0.02f, 0.4f), Palette.Violet);
                Gfx.Line(pose.position, pose.position + pose.rotation * Vector3.forward * 0.3f, 0.006f, Palette.White);
            }

            var key = room.WallAnchors.Count > 0 ? room.GetKeyWall(out _) : null;
            if (key && key.PlaneRect.HasValue)
                Gfx.WireBox(key.transform.TransformPoint(key.PlaneRect.Value.center), key.transform.rotation, new Vector3(key.PlaneRect.Value.width, key.PlaneRect.Value.height, 0.01f), 0.008f, Palette.Orange);

            var distance = room.TryGetClosestSurfacePosition(Lab.HeadPosition, out var closest, out var nearest);
            if (nearest) _near = $"{Nice(nearest.Label.ToString().ToLowerInvariant())} at {distance:0.00} m";
            if (nearest) Gfx.Sphere(closest, 0.02f, Palette.Red);

            foreach (var p in L.Pointers)
            {
                if (!p.Valid || p.OverUi) continue;
                if (!room.Raycast(p.Ray, 10, new LabelFilter(), out var hit, out var anchor)) continue;
                var pose = room.GetBestPoseFromRaycast(p.Ray, 10, new LabelFilter(), out _);
                Gfx.Axes(pose.position, pose.rotation, 0.12f);
                Gfx.Line(p.Origin + p.Direction * 0.1f, hit.point, 0.0012f, Palette.Green);
                _under = Nice(anchor.Label.ToString().ToLowerInvariant());
                _label.gameObject.SetActive(true);
                _label.text = _under;
                _label.transform.position = hit.point + hit.normal * 0.05f + Vector3.up * 0.1f;
                Lab.FaceHead(_label.transform, false);
            }
        }

        public override void Status(StringBuilder s) => s.AppendLine($"Pointing at: {_under}").AppendLine($"Nearest to you: {_near}").AppendLine($"Seats found: {_seats} (violet)").AppendLine("Main wall: outlined in orange");
    }

    /// <summary>MRUK scene navigation: a small robot path-finds around the real furniture.</summary>
    public class RoomNavigationModule : LabModule
    {
        private SceneNavigation _navigation;
        private NavMeshAgent _agent;
        private bool _built;
        private string _state = "waiting for a room";

        public override void Setup()
        {
            Id = "navigation"; Title = "Robot in my room"; Category = ModuleCatalog.Space; Requires = new[] { "room" };
            Info = "Builds a navigation mesh from your floor and furniture, then a little robot finds its way around them. Point at the floor and press trigger or pinch to send it there.";
        }

        protected override void TurnOn()
        {
            _built = false;
            var go = Own(new GameObject("Navigation"));
            go.SetActive(false);
            _navigation = go.AddComponent<SceneNavigation>();
            _navigation.BuildOnSceneLoaded = MRUK.RoomFilter.None;
            _navigation.Agents = new List<NavMeshAgent>();
            _navigation.UseSceneData = true;
            _navigation.CustomAgent = true;
            _navigation.NavigableSurfaces = MRUKAnchor.SceneLabels.FLOOR;
            _navigation.SceneObstacles = MRUKAnchor.SceneLabels.TABLE | MRUKAnchor.SceneLabels.COUCH | MRUKAnchor.SceneLabels.BED | MRUKAnchor.SceneLabels.STORAGE | MRUKAnchor.SceneLabels.OTHER | MRUKAnchor.SceneLabels.PLANT;
            _navigation.AgentRadius = 0.12f;
            _navigation.AgentHeight = 0.3f;
            _navigation.Layers = ~0;
            go.SetActive(true);
        }

        protected override void TurnOff()
        {
            if (_navigation) _navigation.RemoveNavMeshData();
            _agent = null;
        }

        private void Build(MRUKRoom room)
        {
            _built = true;
            _navigation.BuildSceneNavMeshForRoom(room);
            if (!NavMesh.SamplePosition(room.FloorAnchors.Count > 0 ? room.FloorAnchors[0].GetAnchorCenter() : Lab.InFront(1), out var hit, 4, NavMesh.AllAreas)) { _state = "no walkable floor found"; return; }
            var go = Own(new GameObject("Robot"));
            go.transform.position = hit.position;
            _agent = go.AddComponent<NavMeshAgent>();
            var triangulation = NavMesh.GetSettingsCount();
            for (var i = 0; i < triangulation && !_agent.isOnNavMesh; i++)
            {
                _agent.enabled = false;
                _agent.agentTypeID = NavMesh.GetSettingsByIndex(i).agentTypeID;
                _agent.enabled = true;
            }
            _agent.radius = 0.12f;
            _agent.speed = 0.7f;
            _agent.angularSpeed = 360;
            _agent.acceleration = 3;
            _state = _agent.isOnNavMesh ? "ready" : "the robot could not reach the floor";
        }

        public override void Tick()
        {
            var room = L.Get<RoomModule>().Room;
            if (!_built && room) Build(room);
            if (!_agent) return;
            foreach (var p in L.Pointers)
                if (p.ClickDown && !p.OverUi && room && room.Raycast(p.Ray, 12, new LabelFilter(MRUKAnchor.SceneLabels.FLOOR), out var hit) && _agent.isOnNavMesh) { _agent.SetDestination(hit.point); p.Pulse(); }

            var t = _agent.transform;
            var bob = Mathf.Sin(Time.time * 14) * Mathf.Clamp01(_agent.velocity.magnitude) * 0.008f;
            Vector3 At(float x, float y, float z) => t.position + t.rotation * new Vector3(x, y + bob, z);
            Gfx.Ellipsoid(At(0, 0.12f, 0), t.rotation, new Vector3(0.17f, 0.17f, 0.17f), Palette.White);
            Gfx.Ellipsoid(At(0, 0.23f, 0.01f), t.rotation, new Vector3(0.12f, 0.09f, 0.11f), Palette.Cyan);
            Gfx.Sphere(At(-0.025f, 0.235f, 0.055f), 0.012f, Color.black);
            Gfx.Sphere(At(0.025f, 0.235f, 0.055f), 0.012f, Color.black);
            Gfx.Sphere(At(0, 0.04f, 0), 0.045f, Palette.Orange);
            if (!_agent.hasPath) return;
            var corners = _agent.path.corners;
            for (var i = 1; i < corners.Length; i++) Gfx.Line(corners[i - 1] + Vector3.up * 0.01f, corners[i] + Vector3.up * 0.01f, 0.006f, Palette.Green);
        }

        public override void Status(StringBuilder s) => s.AppendLine($"State: {_state}").AppendLine($"Speed: {(_agent ? _agent.velocity.magnitude : 0):0.00} m/s");
    }

    /// <summary>MRUK space map: a top-down distance field of the room, computed on the GPU.</summary>
    public class SpaceMapModule : LabModule
    {
        private SpaceMapGPU _map;
        private Material _material;
        private Transform _panel;
        private bool _started;

        public override void Setup()
        {
            Id = "spacemap"; Title = "Space map"; Category = ModuleCatalog.Space; Requires = new[] { "room" };
            Info = "A top-down map of your room, where color shows how far each spot is from walls and furniture. Apps use it to find free space or to spread effects across the floor.";
        }

        protected override void TurnOn()
        {
            _started = false;
            _map = Own(Instantiate(L.spaceMapPrefab)).GetComponent<SpaceMapGPU>();
            _map.CreateOnStart = MRUK.RoomFilter.None;
            _material = Lab.Unlit(Color.white);
            _panel = Own(Gfx.Quad("SpaceMapPanel", _material)).transform;
            _panel.position = Lab.InFront(1.1f, 0.85f, 0);
            _panel.localScale = Vector3.one * 0.45f;
            Lab.FaceHead(_panel);
            _panel.gameObject.AddComponent<BoxCollider>().size = new Vector3(1, 1, 0.02f);
            _panel.gameObject.AddComponent<Grabbable>().KeepUpright = true;
        }

        protected override void TurnOff() { if (_material) Destroy(_material); }

        public override void Tick()
        {
            var room = L.Get<RoomModule>().Room;
            _panel.gameObject.SetActive(_started);
            if (!room) return;
            if (!_started) { _started = true; _map.StartSpaceMap(room); return; }
            var texture = _map.GetSpaceMap(room);
            if (texture) _material.SetTexture("_BaseMap", texture);
        }

        public override void Status(StringBuilder s) => s.AppendLine($"Map ready: {YesNo(_started)}");
    }

    /// <summary>Controller meshes streamed from the headset itself, so they match whatever is connected.</summary>
    public class SystemControllerModelsModule : LabModule
    {
        private readonly List<GameObject> _models = new();

        public override void Setup()
        {
            Id = "rendermodels"; Title = "Models from the headset"; Category = ModuleCatalog.Controllers; Requires = new[] { "controllers" };
            Info = "Loads the 3D model of your actual controllers from the system at runtime, with animated buttons, instead of shipping them in the app. Works with controllers that didn't exist when the app was built.";
        }

        protected override void TurnOn()
        {
            foreach (var right in new[] { false, true })
            {
                var parent = right ? L.rig.rightHandAnchor : L.rig.leftHandAnchor;
                var go = Own(Instantiate(L.runtimeControllerPrefab));
                go.SetActive(false);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = Vector3.up * 0.12f; // Floats above the built-in model for comparison.
                var c = go.GetComponent<OVRRuntimeController>();
                c.m_controller = right ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch;
                c.m_controllerModelShader = Lab.FindShader("Universal Render Pipeline/Unlit");
                go.SetActive(true);
                _models.Add(go);
            }
        }

        protected override void TurnOff() => _models.Clear();

        public override void Status(StringBuilder s)
        {
            var paths = OVRPlugin.GetRenderModelPaths();
            s.AppendLine($"Models offered by the system: {paths?.Length ?? 0}");
            if (paths == null) return;
            foreach (var path in paths)
            {
                var p = new OVRPlugin.RenderModelProperties();
                if (OVRPlugin.GetRenderModelProperties(path, ref p) && p.ModelKey != 0) s.AppendLine($"{p.ModelName.Trim(' ', '\0')} v{p.ModelVersion}");
            }
        }
    }
}
