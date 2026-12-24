using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace MetaLab
{
    public enum ModuleKind { Toggle, Settings }

    public class Option
    {
        public string Label;
        public Func<string> Value;   // null for a plain button
        public Action<int> Change;   // -1 / +1 for steppers, +1 for buttons
    }

    /// <summary>One feature of the SDK: what it is, what it conflicts with, its live status and its options.</summary>
    public abstract class LabModule : MonoBehaviour
    {
        public string Id = "", Title = "", Category = "", Info = "";
        public string[] Conflicts = Array.Empty<string>();
        public string[] Requires = Array.Empty<string>();
        public string[] Permissions = Array.Empty<string>();
        public ModuleKind Kind = ModuleKind.Toggle;
        public bool OnByDefault;
        public string Error;
        public readonly List<Option> Options = new();
        public bool On { get; private set; }

        private readonly List<GameObject> _owned = new();
        protected static Lab L => Lab.I;

        public abstract void Setup();
        /// <summary>Returns null when the running device supports the feature, otherwise a short reason.</summary>
        public virtual string Unsupported() => null;
        protected virtual void TurnOn() { }
        protected virtual void TurnOff() { }
        public virtual void Tick() { }
        public virtual void Status(StringBuilder s) { }

        public void Switch(bool on)
        {
            On = on;
            try
            {
                if (on) { Error = null; TurnOn(); }
                else TurnOff();
            }
            catch (Exception e)
            {
                Fail(e);
                On = false;
            }
            if (On) return;
            foreach (var go in _owned) if (go) Destroy(go);
            _owned.Clear();
        }

        public void Fail(Exception e)
        {
            Error = e.GetType().Name + ": " + e.Message;
            Debug.LogError($"[Lab] {Title} failed: {e}");
        }

        /// <summary>Objects registered here are destroyed when the module is switched off.</summary>
        protected T Own<T>(T go) where T : class
        {
            if (go is GameObject g) _owned.Add(g);
            else if (go is Component c) _owned.Add(c.gameObject);
            return go;
        }

        protected void Button(string label, Action action) =>
            Options.Add(new Option { Label = label, Change = _ => action() });

        protected void Toggle(string label, Func<bool> get, Action<bool> set) =>
            Options.Add(new Option { Label = label, Value = () => get() ? "On" : "Off", Change = _ => set(!get()) });

        protected void Slider(string label, Func<float> get, Action<float> set, float min, float max, float step, string format = "0.00") =>
            Options.Add(new Option
            {
                Label = label,
                Value = () => get().ToString(format),
                Change = d => set(Mathf.Clamp(Mathf.Round((get() + d * step) / step) * step, min, max)),
            });

        protected void Choice<T>(string label, IReadOnlyList<T> values, Func<T> get, Action<T> set, Func<T, string> name = null) =>
            Options.Add(new Option
            {
                Label = label,
                Value = () => name != null ? name(get()) : Nice(get().ToString()),
                Change = d =>
                {
                    if (values.Count == 0) return;
                    var i = values.ToList().IndexOf(get());
                    set(values[((i < 0 ? 0 : i + d) % values.Count + values.Count) % values.Count]);
                },
            });

        protected void EnumChoice<T>(string label, Func<T> get, Action<T> set) where T : struct, Enum =>
            Choice(label, (T[])Enum.GetValues(typeof(T)), get, set);

        public static string Nice(string s)
        {
            var b = new StringBuilder();
            for (var i = 0; i < s.Length; i++)
            {
                if (i > 0 && char.IsUpper(s[i]) && char.IsLower(s[i - 1])) b.Append(' ');
                b.Append(s[i] == '_' ? ' ' : s[i]);
            }
            return b.ToString();
        }

        protected static string YesNo(bool b) => b ? "<color=#59EB85>yes</color>" : "<color=#FF7A7F>no</color>";

        protected static string Bar(float v, int width = 16)
        {
            var n = Mathf.RoundToInt(Mathf.Clamp01(v) * width);
            return $"<color=#4DE0FF>{new string('|', n)}</color><color=#3A4660>{new string('|', width - n)}</color> {v:0.00}";
        }
    }

    public static class Permissions
    {
        public const string Scene = OVRPermissionsRequester.ScenePermission;
        public const string Camera = OVRPermissionsRequester.PassthroughCameraAccessPermission;
        public const string Body = OVRPermissionsRequester.BodyTrackingPermission;
        public const string Face = OVRPermissionsRequester.FaceTrackingPermission;
        public const string Mic = OVRPermissionsRequester.RecordAudioPermission;

        public static bool Has(string p) => !Lab.IsDevice || UnityEngine.Android.Permission.HasUserAuthorizedPermission(p);

        public static void Request(string[] permissions, Action<bool> done)
        {
            var callbacks = new UnityEngine.Android.PermissionCallbacks();
            var answered = 0;
            void Answer(string _)
            {
                if (++answered < permissions.Length) return;
                done(permissions.All(Has));
            }
            callbacks.PermissionGranted += Answer;
            callbacks.PermissionDenied += Answer;
            UnityEngine.Android.Permission.RequestUserPermissions(permissions, callbacks);
        }
    }
}
