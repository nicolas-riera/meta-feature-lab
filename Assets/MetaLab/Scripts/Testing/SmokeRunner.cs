#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace MetaLab
{
    /// <summary>Editor-only driver for the smoke test. See SmokeTest.</summary>
    public class SmokeRunner : MonoBehaviour
    {
        public string Folder;
        private readonly StringBuilder _report = new();
        private readonly List<string> _problems = new();
        private Camera _spectator;
        private RenderTexture _target;
        private string _phase = "startup";

        private IEnumerator Start()
        {
            DontDestroyOnLoad(gameObject);
            Directory.CreateDirectory(Folder);
            Application.runInBackground = true;
            Application.logMessageReceived += OnLog;
            for (var t = 0f; t < 20 && !(OVRPlugin.userPresent && OVRManager.hasVrFocus); t += Time.unscaledDeltaTime) yield return null;
            yield return new WaitForSeconds(2);
            var lab = Lab.I;
            Lab.I.Panel.Summon();
            Line($"XR running: {UnityEngine.XR.XRSettings.isDeviceActive} device '{UnityEngine.XR.XRSettings.loadedDeviceName}' headset {OVRPlugin.GetSystemHeadsetType()} runtime {OVRPlugin.version} head {Lab.HeadPosition}");
            Line($"OpenXR {UnityEngine.XR.OpenXR.OpenXRRuntime.name} {UnityEngine.XR.OpenXR.OpenXRRuntime.version} api {UnityEngine.XR.OpenXR.OpenXRRuntime.apiVersion}");
            Line($"Modules: {lab.Modules.Count}  spatializer '{AudioSettings.GetSpatializerPluginName()}' of [{string.Join(", ", AudioSettings.GetSpatializerPluginNames())}]  focus {OVRManager.hasVrFocus} worn {OVRPlugin.userPresent}");
            MakeSpectator();
            var only = (Environment.GetEnvironmentVariable("LAB_TEST_ONLY") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
            foreach (var category in lab.Panel.Categories.ToList())
            {
                if (only.Length > 0) break;
                _phase = "panel " + category;
                lab.Panel.ShowCategory(category);
                yield return Shot("panel_" + category.Replace(" ", "").Replace("&", "and"));
            }

            foreach (var m in only.Length > 0 ? only.Select(lab.Get).ToList() : lab.Modules.ToList())
            {
                _phase = m.Id;
                var before = _problems.Count;
                lab.Panel.ShowCategory(m.Category);
                lab.Panel.Select(m);
                var reason = m.Unsupported();
                if (m.Kind == ModuleKind.Toggle && !m.On) lab.SetOn(m, true);
                yield return new WaitForSeconds(m.Id is "room" or "navigation" or "guardian" or "spacemap" or "destructible" ? 2f : 0.4f);
                var on = m.On;
                // Every option once, forward and (for steppers) back again. Actions that leave the app are skipped.
                foreach (var o in m.Options)
                {
                    if (o.Label.Contains("Quit") || o.Label.Contains("Scan or edit") || o.Label.Contains("Reload from") || o.Label.Contains("sample room")) continue;
                    try { o.Change(1); if (o.Value != null) { o.Value(); o.Change(-1); } }
                    catch (Exception e) { _problems.Add($"[{_phase}] option '{o.Label}': {e.GetType().Name} {e.Message}"); }
                    yield return null;
                    yield return null;
                }
                if (m is RoomModule room)
                {
                    for (var t = 0f; t < 9 && room.Busy; t += Time.unscaledDeltaTime) yield return null;
                    room.LoadSample();
                    for (var t = 0f; t < 9 && !room.Loaded; t += Time.unscaledDeltaTime) yield return null;
                    yield return new WaitForSeconds(0.5f);
                    if (!room.Loaded) _problems.Add("[room] sample room did not load");
                }
                yield return new WaitForSeconds(0.15f);
                if (m is DestructibleRoomModule walls && Physics.Raycast(Lab.HeadPosition, Quaternion.Euler(0, 40, 0) * Lab.Head.forward, out var wall, 12) && walls.Break(wall.point, 0.4f) == 0)
                    _problems.Add("[destructible] nothing broke");
                yield return Shot($"module_{m.Id}");
                var status = new StringBuilder();
                m.Status(status);
                var error = m.Error;
                if (m.Kind == ModuleKind.Toggle && !m.OnByDefault && m.Id != "room") lab.SetOn(m, false);
                yield return null;
                Line($"{m.Id,-16} {(m.Kind == ModuleKind.Settings ? "settings" : on ? "ON" : "off"),-9} {(reason != null ? "unsupported: " + reason : ""),-45} {(error != null ? "ERROR " + error : "")} {(_problems.Count > before ? $"{_problems.Count - before} log problem(s)" : "")}");
                Line("      | " + System.Text.RegularExpressions.Regex.Replace(status.ToString().Trim(), "<[^>]*>", "").Replace("\r", "").Replace("\n", " / "));
            }

            _phase = "synthetic depth";
            yield return DepthTest(lab);

            _phase = "ui";
            yield return ClickTest(lab);

            _phase = "conflicts";
            foreach (var a in lab.Modules)
            foreach (var b in lab.Modules.Where(b => b != a && Lab.Conflict(a, b)))
                if (a.On && b.On) _problems.Add($"conflict not enforced: {a.Id} + {b.Id}");

            _phase = "mirror scene";
            lab.SetOn(lab.Get("mirror"), true);
            lab.SetOn(lab.Get("body"), true);
            lab.SetOn(lab.Get("face"), true);
            yield return new WaitForSeconds(1.5f);
            yield return Shot("mirror_scene");
            _spectator.transform.rotation *= Quaternion.Euler(0, 32, 0);
            yield return Shot("mirror_scene_right", false);

            Line("");
            Line($"PROBLEMS: {_problems.Count}");
            foreach (var g in _problems.GroupBy(p => p)) Line($"  x{g.Count()} {g.Key}");
            File.WriteAllText(Path.Combine(Folder, "report.txt"), _report.ToString());
            UnityEditor.EditorApplication.isPlaying = false;
        }

        /// <summary>
        /// The simulator has no depth sensor. This feeds the shaders a hand-made depth image: a wall 1 m away on the left
        /// half of the view and 4 m away on the right, so orbs at 1.5 m must vanish on the left and stay on the right.
        /// </summary>
        private IEnumerator DepthTest(Lab lab)
        {
            const float near = 0.1f;
            // The spectator camera is not stereo, so the shader samples a plain 2D texture instead of the headset's array.
            var depth = new Texture2D(64, 64, TextureFormat.RFloat, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
            var pixels = new float[64 * 64];
            for (var i = 0; i < pixels.Length; i++) pixels[i] = 1 - near / (i % 64 < 32 ? 1f : 4f);
            depth.SetPixelData(pixels, 0);
            depth.Apply(false);
            var head = Lab.Head.position;
            var yaw = Quaternion.Euler(0, Lab.Head.eulerAngles.y, 0);
            var view = Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(head, yaw, Vector3.one).inverse;
            var projection = new Matrix4x4();
            projection.SetRow(0, new Vector4(1, 0, 0, 0));
            projection.SetRow(1, new Vector4(0, 1, 0, 0));
            projection.SetRow(2, new Vector4(0, 0, -1, -2 * near));
            projection.SetRow(3, new Vector4(0, 0, -1, 0));
            Shader.SetGlobalTexture("_EnvironmentDepthTexture", depth);
            Shader.SetGlobalMatrixArray("_EnvironmentDepthReprojectionMatrices", new[] { projection * view, projection * view });
            Shader.SetGlobalVector("_EnvironmentDepthZBufferParams", new Vector4(-2 * near, -1, 0, 0));
            Shader.EnableKeyword("HARD_OCCLUSION");
            DepthUse.Synthetic = true;
            lab.Panel.gameObject.SetActive(false);
            yield return ShotNow("depth_occlusion");
            Shader.DisableKeyword("HARD_OCCLUSION");
            var scan = lab.Get("depthscan");
            scan.Switch(true);
            foreach (var style in new[] { "heat", "contours", "sonar" })
            {
                yield return Shot("depth_" + style);
                scan.Options[0].Change(1);
            }
            scan.Switch(false);
            DepthUse.Synthetic = false;
            lab.Panel.gameObject.SetActive(true);
            Destroy(depth);
        }

        private IEnumerator ShotNow(string shotName)
        {
            _spectator.transform.SetPositionAndRotation(Lab.Head.position, Quaternion.Euler(0, Lab.Head.eulerAngles.y, 0));
            for (var i = 0; i < 8; i++)
            {
                yield return null;
                // Queued every frame, including the one that gets captured.
                for (var x = -4; x <= 4; x++) Gfx.Sphere(Lab.Head.position + _spectator.transform.rotation * new Vector3(x * 0.28f, 0, 1.5f), 0.1f, Palette.Orange);
            }
            yield return Save(shotName);
        }

        /// <summary>Drives the panel with fake pointers: one ray click and one poke must each flip a module.</summary>
        private IEnumerator ClickTest(Lab lab)
        {
            var target = lab.Get("vrworld");
            lab.Panel.ShowCategory(target.Category);
            lab.Panel.Select(target);
            yield return null;
            var before = target.On;
            var forward = lab.Panel.transform.forward;
            var at = lab.Panel.TogglePosition;
            var ray = new Pointer(true) { Valid = true, Origin = at - forward * 0.6f, Direction = forward, Tip = at - forward * 0.5f, ClickDown = true };
            lab.Panel.Tick(new[] { ray });
            Line($"UI ray click: {(target.On != before ? "ok" : "FAILED")}");
            if (target.On == before) _problems.Add("ray click did not reach the toggle");
            before = target.On;
            var poke = new Pointer(true) { Valid = true, IsHand = true, Origin = at, Direction = -forward, Tip = at - forward * 0.03f };
            lab.Panel.Tick(new[] { poke });
            poke.Tip = at + forward * 0.002f;
            lab.Panel.Tick(new[] { poke });
            Line($"UI poke: {(target.On != before ? "ok" : "FAILED")}");
            if (target.On == before) _problems.Add("poke did not reach the toggle");
            foreach (var pair in new[] { ("body", "multimodal"), ("fastmotion", "keyboard"), ("vrworld", "boundary") })
            {
                lab.SetOn(lab.Get(pair.Item1), true);
                lab.SetOn(lab.Get(pair.Item2), true);
                if (lab.IsOn(pair.Item1) && lab.IsOn(pair.Item2)) _problems.Add($"conflict not enforced: {pair}");
                lab.SetOn(lab.Get(pair.Item1), false);
                lab.SetOn(lab.Get(pair.Item2), false);
            }
            var side = lab.Pointers.Select(p => $"{(p.Right ? "R" : "L")} controller {p.ControllerActive} hand {p.HandActive} valid {p.Valid}");
            Line("Pointers: " + string.Join(" | ", side));
        }

        private void Line(string s) { _report.AppendLine(s); File.WriteAllText(Path.Combine(Folder, "report.txt"), _report.ToString()); }

        private void OnLog(string message, string stack, LogType type)
        {
            if (type is LogType.Log or LogType.Warning) return;
            _problems.Add($"[{_phase}] {type}: {message.Split('\n')[0]} @ {stack?.Split('\n').FirstOrDefault(l => l.Contains("MetaLab") || l.Contains("OVR") || l.Contains("MRUK"))?.Trim()}");
        }

        private void MakeSpectator()
        {
            _target = new RenderTexture(1600, 1100, 24, RenderTextureFormat.ARGB32);
            _spectator = new GameObject("Spectator").AddComponent<Camera>();
            _spectator.stereoTargetEye = StereoTargetEyeMask.None;
            _spectator.targetTexture = _target;
            _spectator.fieldOfView = 78;
            _spectator.nearClipPlane = 0.05f;
            _spectator.clearFlags = CameraClearFlags.SolidColor;
            _spectator.backgroundColor = new Color(0.16f, 0.2f, 0.24f, 1);
            _spectator.GetUniversalAdditionalCameraData().allowXRRendering = false;
        }

        private IEnumerator Shot(string shotName, bool follow = true)
        {
            if (follow) _spectator.transform.SetPositionAndRotation(Lab.Head.position, Quaternion.Euler(0, Lab.Head.eulerAngles.y, 0));
            for (var i = 0; i < 4; i++) yield return null;
            yield return new WaitForSeconds(0.08f);
            yield return Save(shotName);
        }

        private IEnumerator Save(string shotName)
        {
            yield return new WaitForEndOfFrame();
            var previous = RenderTexture.active;
            RenderTexture.active = _target;
            var t = new Texture2D(_target.width, _target.height, TextureFormat.RGB24, false);
            t.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0);
            RenderTexture.active = previous;
            File.WriteAllBytes(Path.Combine(Folder, shotName + ".jpg"), t.EncodeToJPG(80));
            Destroy(t);
        }
    }
}
#endif
