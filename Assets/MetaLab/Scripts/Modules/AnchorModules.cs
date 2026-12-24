using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Meta.XR.MRUtilityKit;
using UnityEngine;

namespace MetaLab
{
    public class AnchorsModule : LabModule
    {
        private const string Key = "lab.anchors";
        private readonly List<OVRSpatialAnchor> _anchors = new();
        private string _last = "-";
        public IReadOnlyList<OVRSpatialAnchor> Anchors => _anchors;

        public override void Setup()
        {
            Id = "anchors"; Title = "Spatial anchors"; Category = ModuleCatalog.Track; Requires = new[] { "passthrough" };
            Permissions = new[] { MetaLab.Permissions.Scene };
            Info = "Trigger or pinch drops an anchor pinned to a real spot. Save them, quit, come back tomorrow: they load in the same physical place.";
            Button("Save all", () => Run(SaveAll()));
            Button("Load saved", () => Run(LoadSaved()));
            Button("Erase all", () => Run(EraseAll()));
            Button("Hide (keep saved)", Clear);
        }

        protected override void TurnOn() { if (Saved().Count > 0) Run(LoadSaved()); }
        protected override void TurnOff() => Clear();
        private void Clear() { foreach (var a in _anchors) if (a) Destroy(a.gameObject); _anchors.Clear(); }

        private static List<Guid> Saved() => PlayerPrefs.GetString(Key, "").Split(',').Select(x => Guid.TryParse(x, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
        private static void Store(IEnumerable<Guid> ids) { PlayerPrefs.SetString(Key, string.Join(",", ids.Distinct())); PlayerPrefs.Save(); }

        private async void Run(Task task)
        {
            try { await task; }
            catch (Exception e) { Fail(e); }
        }

        public async Task<OVRSpatialAnchor> Create(Pose pose)
        {
            var go = new GameObject("Anchor");
            go.transform.SetPositionAndRotation(pose.position, pose.rotation);
            var anchor = go.AddComponent<OVRSpatialAnchor>();
            _anchors.Add(anchor);
            var ok = await anchor.WhenLocalizedAsync();
            _last = ok ? "created" : "creation failed";
            return ok ? anchor : null;
        }

        private async Task SaveAll()
        {
            var live = _anchors.Where(a => a && a.Localized).ToList();
            if (live.Count == 0) { _last = "nothing to save"; return; }
            var result = await OVRSpatialAnchor.SaveAnchorsAsync(live);
            _last = $"save: {result.Status}";
            if (result.Success) Store(Saved().Concat(live.Select(a => a.Uuid)));
        }

        private async Task LoadSaved()
        {
            var have = _anchors.Where(a => a).Select(a => a.Uuid).ToHashSet();
            var wanted = Saved().Where(g => !have.Contains(g)).ToList();
            if (wanted.Count == 0) { _last = "nothing saved"; return; }
            var unbound = new List<OVRSpatialAnchor.UnboundAnchor>();
            var result = await OVRSpatialAnchor.LoadUnboundAnchorsAsync(wanted, unbound);
            _last = $"load: {result.Status}, {unbound.Count} found";
            await Bind(unbound);
        }

        public async Task Bind(List<OVRSpatialAnchor.UnboundAnchor> unbound)
        {
            foreach (var u in unbound)
            {
                if (!await u.LocalizeAsync(10) || !On) continue;
                var go = new GameObject("Anchor " + u.Uuid);
                if (u.TryGetPose(out var pose)) go.transform.SetPositionAndRotation(pose.position, pose.rotation);
                var anchor = go.AddComponent<OVRSpatialAnchor>();
                u.BindTo(anchor);
                _anchors.Add(anchor);
            }
        }

        private async Task EraseAll()
        {
            var ids = Saved();
            if (ids.Count > 0) _last = $"erase: {(await OVRSpatialAnchor.EraseAnchorsAsync(null, ids)).Status}";
            Store(Array.Empty<Guid>());
            Clear();
        }

        public override void Tick()
        {
            foreach (var p in L.Pointers)
                if (p.ClickDown && !p.OverUi && !p.Held && _anchors.Count < 32) { p.Pulse(0.6f); Run(Create(new Pose(p.Tip, p.Rotation))); }
            _anchors.RemoveAll(a => !a);
            foreach (var a in _anchors)
            {
                Gfx.Axes(a.transform.position, a.transform.rotation, 0.12f, true);
                Gfx.Sphere(a.transform.position, 0.018f, a.IsTracked ? Palette.Green : Palette.Red, true, true);
            }
        }

        public override void Status(StringBuilder s) => s.AppendLine($"Visible: {_anchors.Count}   Saved: {Saved().Count}").AppendLine($"Tracked: {_anchors.Count(a => a && a.IsTracked)}").AppendLine($"Last action: {_last}");
    }

    public abstract class TrackableModule : LabModule
    {
        private readonly List<MRUKTrackable> _found = new();
        protected abstract OVRAnchor.TrackableType Type { get; }
        protected abstract void Configure(ref OVRAnchor.TrackerConfiguration config, bool on);

        protected override void TurnOn() => Apply(true);
        protected override void TurnOff() => Apply(false);

        private void Apply(bool on)
        {
            var c = L.mruk.SceneSettings.TrackerConfiguration;
            Configure(ref c, on);
            L.mruk.SceneSettings.TrackerConfiguration = c;
        }

        protected IEnumerable<MRUKTrackable> Found()
        {
            L.mruk.GetTrackables(_found);
            return _found.Where(t => t && t.TrackableType == Type);
        }

        public override void Tick()
        {
            foreach (var t in Found())
            {
                var color = t.IsTracked ? Palette.Green : Palette.Grey;
                if (t.PlaneRect.HasValue)
                    Gfx.WireBox(t.transform.TransformPoint(t.PlaneRect.Value.center), t.transform.rotation, new Vector3(t.PlaneRect.Value.width, t.PlaneRect.Value.height, 0.004f), 0.002f, color);
                if (t.VolumeBounds.HasValue)
                    Gfx.WireBox(t.transform.TransformPoint(t.VolumeBounds.Value.center), t.transform.rotation, t.VolumeBounds.Value.size, 0.003f, color);
                Gfx.Axes(t.transform.position, t.transform.rotation, 0.05f);
            }
        }
    }

    public class QrModule : TrackableModule
    {
        private readonly Dictionary<MRUKTrackable, TMPro.TextMeshPro> _labels = new();
        protected override OVRAnchor.TrackableType Type => OVRAnchor.TrackableType.QRCode;
        protected override void Configure(ref OVRAnchor.TrackerConfiguration c, bool on) => c.QRCodeTrackingEnabled = on;

        public override void Setup()
        {
            Id = "qr"; Title = "QR code tracking"; Category = ModuleCatalog.Track; Requires = new[] { "passthrough" };
            Permissions = new[] { MetaLab.Permissions.Scene };
            Info = "Look at any QR code, on paper or on a screen. The headset outlines it, reads it and follows it in 3D.";
        }

        public override string Unsupported() => L.mruk.QRCodeTrackingSupported ? null : "QR tracking is not available here";

        protected override void TurnOff()
        {
            base.TurnOff();
            foreach (var l in _labels.Values) if (l) Destroy(l.gameObject);
            _labels.Clear();
        }

        public override void Tick()
        {
            base.Tick();
            foreach (var t in Found())
            {
                if (!_labels.TryGetValue(t, out var label) || !label) _labels[t] = label = Lab.Label("", t.transform.position, 0.45f);
                label.text = string.IsNullOrEmpty(t.MarkerPayloadString) ? $"{t.MarkerPayloadBytes?.Length ?? 0} bytes" : t.MarkerPayloadString;
                label.transform.position = t.transform.position + Vector3.up * 0.09f;
                Lab.FaceHead(label.transform, false);
            }
            foreach (var gone in _labels.Keys.Where(k => !k).ToList()) { if (_labels[gone]) Destroy(_labels[gone].gameObject); _labels.Remove(gone); }
        }

        public override void Status(StringBuilder s)
        {
            var n = 0;
            foreach (var t in Found()) { n++; s.AppendLine($"<noparse>{t.MarkerPayloadString}</noparse>"); }
            s.AppendLine($"Codes in view: {n}");
        }
    }

    public class KeyboardTrackingModule : TrackableModule
    {
        protected override OVRAnchor.TrackableType Type => OVRAnchor.TrackableType.Keyboard;
        protected override void Configure(ref OVRAnchor.TrackerConfiguration c, bool on) => c.KeyboardTrackingEnabled = on;

        public override void Setup()
        {
            Id = "keyboard"; Title = "Keyboard tracking"; Category = ModuleCatalog.Track; Requires = new[] { "passthrough" }; Conflicts = new[] { "fastmotion" };
            Permissions = new[] { MetaLab.Permissions.Scene };
            Info = "Detects a physical keyboard on your desk, of any brand, and tracks its position and size.";
        }

        public override string Unsupported() => OVRAnchor.TrackerConfiguration.KeyboardTrackingSupported ? null : "keyboard tracking is not available here";
        public override void Status(StringBuilder s) => s.AppendLine($"Keyboards found: {Found().Count()}");
    }

    public class ColocationModule : LabModule
    {
        private readonly List<string> _log = new();
        private Guid _group;
        private bool _advertising, _discovering;

        public override void Setup()
        {
            Id = "colocation"; Title = "Colocation"; Category = ModuleCatalog.Track; Requires = new[] { "passthrough", "anchors" };
            Permissions = new[] { MetaLab.Permissions.Scene };
            Info = "Finds nearby headsets running this app over Bluetooth, then shares spatial anchors with them so both see content in the same place. Needs a second headset, and anchor sharing needs the app to be registered on the Meta dashboard.";
            Button("Host a session", () => Run(Host()));
            Button("Search for sessions", () => Run(Search()));
            Button("Share my anchors", () => Run(Share()));
            Button("Load shared anchors", () => Run(LoadShared()));
            Button("Share my room model", () => Run(ShareRoom()));
            Button("Load shared room", () => Run(LoadRoom()));
        }

        protected override void TurnOn() => OVRColocationSession.ColocationSessionDiscovered += Discovered;

        protected override void TurnOff()
        {
            OVRColocationSession.ColocationSessionDiscovered -= Discovered;
            Run(Stop());
        }

        private async void Run(Task t)
        {
            try { await t; }
            catch (Exception e) { Fail(e); }
        }

        private void Log(string line) { _log.Add(line); if (_log.Count > 9) _log.RemoveAt(0); }

        private void Discovered(OVRColocationSession.Data d)
        {
            _group = d.AdvertisementUuid;
            Log($"found \"{Encoding.UTF8.GetString(d.Metadata ?? Array.Empty<byte>())}\"");
        }

        private async Task Host()
        {
            if (!On) return;
            var bytes = Encoding.UTF8.GetBytes(SystemInfo.deviceName);
            var r = await OVRColocationSession.StartAdvertisementAsync(bytes.Take(OVRColocationSession.Data.MaxMetadataSize).ToArray());
            _advertising = r.Success;
            if (r.Success) _group = r.Value;
            Log($"host: {r.Status}");
        }

        private async Task Search()
        {
            if (!On) return;
            var r = await OVRColocationSession.StartDiscoveryAsync();
            _discovering = r.Success;
            Log($"search: {r.Status}");
        }

        private async Task Stop()
        {
            if (_advertising) await OVRColocationSession.StopAdvertisementAsync();
            if (_discovering) await OVRColocationSession.StopDiscoveryAsync();
            _advertising = _discovering = false;
        }

        private async Task Share()
        {
            var anchors = L.Get<AnchorsModule>().Anchors.Where(a => a && a.Localized).ToList();
            if (_group == Guid.Empty || anchors.Count == 0) { Log("host a session and drop an anchor first"); return; }
            var r = await OVRSpatialAnchor.ShareAsync(anchors, _group);
            Log($"share: {r.Status}");
        }

        private async Task ShareRoom()
        {
            if (_group == Guid.Empty || L.mruk.Rooms.Count == 0) { Log("host a session and load your room first"); return; }
            Log($"share room: {(await L.mruk.ShareRoomsAsync(L.mruk.Rooms, _group)).Status}");
        }

        private async Task LoadRoom()
        {
            if (_group == Guid.Empty) { Log("find a session first"); return; }
            Log($"load room: {await L.mruk.LoadSceneFromSharedRooms(_group, null)}");
        }

        private async Task LoadShared()
        {
            if (_group == Guid.Empty) { Log("find a session first"); return; }
            var list = new List<OVRSpatialAnchor.UnboundAnchor>();
            var r = await OVRSpatialAnchor.LoadUnboundSharedAnchorsAsync(_group, list);
            Log($"load: {r.Status}, {list.Count} anchors");
            await L.Get<AnchorsModule>().Bind(list);
        }

        public override void Status(StringBuilder s)
        {
            s.AppendLine($"Hosting: {YesNo(_advertising)}   Searching: {YesNo(_discovering)}");
            foreach (var l in _log) s.AppendLine(l);
        }
    }
}
