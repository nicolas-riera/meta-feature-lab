using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MetaLab
{
    /// <summary>World-space control panel: categories, modules, details and options. Usable by ray or by poking.</summary>
    public class LabPanel : MonoBehaviour
    {
        private const float W = 1500, H = 940, Scale = 0.00075f;
        private const int OptionRows = 9;

        private class Hit
        {
            public RectTransform Rect;
            public Image Image;
            public TextMeshProUGUI Text;
            public Color Color;
            public Action Action;
            public float Flash;
        }

        private static readonly Color Bg = new(0.05f, 0.065f, 0.11f, 1);
        private static readonly Color Card = new(0.11f, 0.14f, 0.22f);
        private static readonly Color CardOn = new(0.10f, 0.34f, 0.42f);
        private static readonly Color Accent = new(0.12f, 0.55f, 0.72f);

        private Lab _lab;
        private readonly List<Hit> _hits = new();
        private readonly List<Hit> _dynamic = new();
        private RectTransform _root, _modules, _options;
        private TextMeshProUGUI _title, _info, _status, _toast, _footer, _toggleText, _pageText;
        private Hit _toggle;
        private readonly List<(Hit hit, string category)> _tabs = new();
        private readonly List<(Hit hit, LabModule module)> _moduleHits = new();
        private readonly List<(TextMeshProUGUI text, Option option)> _values = new();
        private string _category;
        private LabModule _selected;
        private int _optionPage;
        private float _toastUntil, _nextRefresh;
        private readonly bool[] _poking = new bool[2];
        private readonly StringBuilder _sb = new();
        private float _fps = 72;

        public LabModule Selected => _selected;
        public IEnumerable<string> Categories => _lab.Modules.Select(m => m.Category).Distinct();

        public Vector3 TogglePosition => _toggle.Rect.TransformPoint(_toggle.Rect.rect.center);

        public void Build(Lab lab)
        {
            _lab = lab;
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 10;
            _root = (RectTransform)transform;
            _root.sizeDelta = new Vector2(W, H);
            transform.localScale = Vector3.one * Scale;
            var grab = gameObject.AddComponent<Grabbable>();
            grab.KeepUpright = true;
            // Only the title bar can be grabbed, so pinching a button never moves the panel.
            var bar = new GameObject("Handle", typeof(BoxCollider));
            bar.transform.SetParent(transform, false);
            bar.transform.localPosition = new Vector3(0, H / 2 + 26, 0);
            bar.GetComponent<BoxCollider>().size = new Vector3(520, 52, 30);
            Box(_root, "HandleVisual", 490, -50, 520, 44, Accent);
            Text(_root, "GRAB HERE TO MOVE", 490, -50, 520, 44, 22, TextAlignmentOptions.Center);

            Box(_root, "Background", 0, 0, W, H, Bg);
            Text(_root, "META FEATURE LAB", 30, 16, 420, 50, 34, TextAlignmentOptions.Left).fontStyle = FontStyles.Bold;
            _footer = Text(_root, "", 450, 20, 1020, 44, 21, TextAlignmentOptions.Right);
            _footer.color = Palette.Grey;

            var y = 86f;
            foreach (var c in Categories)
            {
                var category = c;
                var h = MakeButton(_root, c, 24, y, 236, 74, Card, () => ShowCategory(category), 25);
                _hits.Add(h);
                _tabs.Add((h, c));
                y += 84;
            }
            _hits.Add(MakeButton(_root, "All off", 24, H - 158, 236, 58, new Color(0.35f, 0.13f, 0.17f), AllOff, 24));

            _modules = Container(_root, 276, 86, 430, H - 180);
            _options = Container(_root, 1110, 86, 366, H - 180);
            _title = Text(_root, "", 730, 84, 360, 76, 32, TextAlignmentOptions.TopLeft);
            _title.fontStyle = FontStyles.Bold;
            _title.enableAutoSizing = true; _title.fontSizeMax = 32; _title.fontSizeMin = 20;
            _toggle = MakeButton(_root, "OFF", 730, 168, 360, 72, Card, ToggleSelected, 32);
            _toggleText = _toggle.Text;
            _hits.Add(_toggle);
            _info = Text(_root, "", 730, 254, 360, 272, 25, TextAlignmentOptions.TopLeft);
            _info.color = new Color(0.78f, 0.82f, 0.9f);
            _info.enableAutoSizing = true; _info.fontSizeMax = 25; _info.fontSizeMin = 14;
            Box(_root, "StatusBg", 724, 536, 372, H - 630, new Color(0.03f, 0.04f, 0.07f));
            _status = Text(_root, "", 736, 542, 350, H - 642, 24, TextAlignmentOptions.TopLeft);
            _status.enableAutoSizing = true; _status.fontSizeMax = 24; _status.fontSizeMin = 11;
            Box(_root, "ToastBg", 0, H - 78, W, 78, new Color(0.08f, 0.11f, 0.18f));
            _toast = Text(_root, "", 28, H - 74, W - 56, 70, 23, TextAlignmentOptions.Left);
            Toast("Point and pull the trigger, pinch, or poke. Menu button brings this panel back.");
            ShowCategory(Categories.First());
        }

        public void Summon()
        {
            transform.position = Lab.InFront(0.95f, 0, -0.12f);
            Lab.FaceHead(transform);
        }

        public void Toast(string message)
        {
            if (!_toast) return;
            _toast.text = message;
            _toast.color = Palette.Orange;
            _toastUntil = Time.time + 7;
        }

        private void AllOff()
        {
            foreach (var m in _lab.Modules.Where(m => m.On && !m.OnByDefault).ToList()) _lab.SetOn(m, false);
            Toast("Everything is off except the defaults.");
        }

        private void ToggleSelected()
        {
            if (_selected && _selected.Kind == ModuleKind.Toggle) _lab.SetOn(_selected, !_selected.On);
            Refresh();
        }

        public void ShowCategory(string category)
        {
            _category = category;
            foreach (var (hit, _) in _moduleHits) { _hits.Remove(hit); Destroy(hit.Rect.gameObject); }
            _moduleHits.Clear();
            var list = _lab.Modules.Where(m => m.Category == category).ToList();
            var row = Mathf.Min(82, (H - 190) / list.Count);
            for (var i = 0; i < list.Count; i++)
            {
                var module = list[i];
                var h = MakeButton(_modules, module.Title, 0, i * row, 430, row - 8, Card, () => Select(module), 25);
                h.Text.alignment = TextAlignmentOptions.Left;
                h.Text.margin = new Vector4(48, 0, 8, 0);
                _hits.Add(h);
                _moduleHits.Add((h, module));
            }
            Select(list[0]);
        }

        public void Select(LabModule module)
        {
            _selected = module;
            _optionPage = 0;
            BuildOptions();
            Refresh();
        }

        private void BuildOptions()
        {
            foreach (var h in _dynamic) { _hits.Remove(h); }
            _dynamic.Clear();
            _values.Clear();
            foreach (Transform t in _options) Destroy(t.gameObject);
            var all = _selected.Options;
            var pages = Mathf.Max(1, Mathf.CeilToInt(all.Count / (float)OptionRows));
            var y = 0f;
            foreach (var option in all.Skip(_optionPage * OptionRows).Take(OptionRows))
            {
                if (option.Value == null)
                {
                    AddDynamic(MakeButton(_options, option.Label, 0, y, 366, 62, Accent, () => Run(option, 1), 22));
                }
                else
                {
                    Box(_options, "Row", 0, y, 366, 62, Card);
                    var label = Text(_options, option.Label, 66, y + 2, 234, 24, 17, TextAlignmentOptions.Center);
                    label.color = Palette.Grey;
                    var value = Text(_options, "", 66, y + 25, 234, 34, 23, TextAlignmentOptions.Center);
                    value.enableAutoSizing = true; value.fontSizeMax = 23; value.fontSizeMin = 13;
                    _values.Add((value, option));
                    AddDynamic(MakeButton(_options, "<", 0, y, 62, 62, Accent, () => Run(option, -1), 34));
                    AddDynamic(MakeButton(_options, ">", 304, y, 62, 62, Accent, () => Run(option, 1), 34));
                }
                y += 70;
            }
            if (pages > 1)
                AddDynamic(MakeButton(_options, $"More options ({_optionPage + 1}/{pages})", 0, OptionRows * 70 + 4, 366, 54, Card, () =>
                {
                    _optionPage = (_optionPage + 1) % pages;
                    BuildOptions();
                    Refresh();
                }, 21));
        }

        private void AddDynamic(Hit h) { _dynamic.Add(h); _hits.Add(h); }

        private void Run(Option option, int direction)
        {
            try { option.Change(direction); }
            catch (Exception e) { _selected.Fail(e); }
            Refresh();
        }

        public void Tick(Pointer[] pointers)
        {
            _fps = Mathf.Lerp(_fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-4f), 0.05f);
            foreach (var h in _hits)
            {
                h.Flash = Mathf.MoveTowards(h.Flash, 0, Time.deltaTime * 4);
                h.Image.color = Color.Lerp(h.Color, Color.white, h.Flash * 0.5f);
            }
            for (var i = 0; i < pointers.Length; i++) Point(pointers[i], i);
            if (Time.time >= _nextRefresh) { _nextRefresh = Time.time + 0.15f; Refresh(); }
        }

        private void Point(Pointer p, int index)
        {
            if (!p.Valid || p.Held) { _poking[index] = false; return; }

            // Poke: the fingertip (or controller tip) crosses the surface from the front.
            var local = _root.InverseTransformPoint(p.Tip);
            var depth = local.z * Scale; // negative in front
            var inside = Mathf.Abs(local.x) < W / 2 && Mathf.Abs(local.y) < H / 2;
            if (inside && depth > -0.05f && depth < 0.05f)
            {
                p.OverUi = true;
                p.RayLength = 0;
                var target = Find(p.Tip);
                if (target != null) target.Flash = Mathf.Max(target.Flash, 0.3f);
                if (!_poking[index] && depth > -0.002f) { _poking[index] = true; Press(target, p); }
                else if (depth < -0.012f) _poking[index] = false;
                return;
            }
            _poking[index] = false;

            var normal = transform.forward;
            var d = Vector3.Dot(p.Direction, normal);
            if (d < 0.05f) return;
            var t = Vector3.Dot(transform.position - p.Origin, normal) / d;
            if (t < 0.02f || t > 6) return;
            var point = p.Origin + p.Direction * t;
            local = _root.InverseTransformPoint(point);
            if (Mathf.Abs(local.x) > W / 2 || Mathf.Abs(local.y) > H / 2) return;
            p.OverUi = true;
            p.RayLength = t;
            var hover = Find(point);
            if (hover != null) hover.Flash = Mathf.Max(hover.Flash, 0.35f);
            if (p.ClickDown) Press(hover, p);
        }

        private Hit Find(Vector3 world) => _hits.LastOrDefault(h => h.Rect && h.Rect.rect.Contains((Vector2)h.Rect.InverseTransformPoint(world)));

        private void Press(Hit h, Pointer p)
        {
            if (h == null) return;
            h.Flash = 1;
            p.Pulse(0.5f);
            h.Action();
        }

        private void Refresh()
        {
            foreach (var (hit, category) in _tabs)
            {
                var active = _lab.Modules.Count(m => m.On && m.Category == category);
                hit.Color = category == _category ? Accent : Card;
                var text = active > 0 ? $"{category}  <color=#59EB85>{active}</color>" : category;
                if (hit.Text.text != text) hit.Text.text = text;
            }
            foreach (var (hit, module) in _moduleHits)
            {
                hit.Color = module == _selected ? Accent : module.On ? CardOn : Card;
                var dot = module.Error != null ? "<color=#FF525A>!</color>" : module.Kind == ModuleKind.Settings ? "<color=#8C99B3>=</color>"
                    : module.On ? "<color=#59EB85>ON</color>" : "";
                var text = $"<pos=-42>{dot}<pos=0>{module.Title}";
                if (hit.Text.text != text) hit.Text.text = text;
            }
            _title.text = _selected.Title;
            _toggleText.text = _selected.Kind == ModuleKind.Settings ? "SETTINGS" : _selected.On ? "ON" : "OFF";
            _toggle.Color = _selected.Kind == ModuleKind.Settings ? Card : _selected.On ? new Color(0.12f, 0.5f, 0.3f) : new Color(0.28f, 0.31f, 0.4f);

            _sb.Clear().Append(_selected.Info);
            var conflicts = _lab.Modules.Where(m => m != _selected && Lab.Conflict(m, _selected)).Select(m => m.Title).ToList();
            if (conflicts.Count > 0) _sb.Append("\n<color=#FFA842>Can't run with: ").Append(string.Join(", ", conflicts)).Append("</color>");
            if (_selected.Requires.Length > 0) _sb.Append("\n<color=#4DE0FF>Turns on: ").Append(string.Join(", ", _selected.Requires.Select(r => _lab.Get(r)?.Title ?? r))).Append("</color>");
            _info.text = _sb.ToString();

            _sb.Clear();
            var reason = _selected.Unsupported();
            if (reason != null) _sb.Append("<color=#FF7A7F>Unavailable: ").Append(reason).Append("</color>\n");
            if (_selected.Error != null) _sb.Append("<color=#FF7A7F>Error: ").Append(_selected.Error).Append("</color>\n");
            try { _selected.Status(_sb); }
            catch (Exception e) { _sb.Append("status error: ").Append(e.Message); }
            _status.text = _sb.ToString();

            foreach (var (text, option) in _values)
            {
                try { text.text = option.Value(); }
                catch (Exception e) { text.text = e.GetType().Name; }
            }
            _footer.text = $"{_fps:0} fps   {OVRPlugin.GetSystemHeadsetType()}   SDK {OVRPlugin.wrapperVersion}   runtime {OVRPlugin.version}";
            if (Time.time > _toastUntil) _toast.color = Palette.Grey;
        }

        // ---- layout helpers (top-left origin, y down) ----

        private static RectTransform Container(Transform parent, float x, float y, float w, float h)
        {
            var go = new GameObject("Group", typeof(RectTransform));
            var r = (RectTransform)go.transform;
            Place(r, parent, x, y, w, h);
            return r;
        }

        private static void Place(RectTransform r, Transform parent, float x, float y, float w, float h)
        {
            r.SetParent(parent, false);
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0, 1);
            r.anchoredPosition = new Vector2(x, -y);
            r.sizeDelta = new Vector2(w, h);
        }

        private static Image Box(Transform parent, string name, float x, float y, float w, float h, Color c)
        {
            var r = Container(parent, x, y, w, h);
            r.name = name;
            var image = r.gameObject.AddComponent<Image>();
            image.color = c;
            image.material = Occluded.Ui;
            return image;
        }

        private static TextMeshProUGUI Text(Transform parent, string text, float x, float y, float w, float h, float size, TextAlignmentOptions align)
        {
            var r = Container(parent, x, y, w, h);
            r.name = "Text";
            var t = r.gameObject.AddComponent<TextMeshProUGUI>();
            t.fontSharedMaterial = Occluded.MenuText;
            t.text = text;
            t.fontSize = size;
            t.alignment = align;
            t.color = Palette.White;
            return t;
        }

        private static Hit MakeButton(Transform parent, string text, float x, float y, float w, float h, Color c, Action action, float size)
        {
            var image = Box(parent, "Button " + text, x, y, w, h, c);
            var label = Text(image.transform, text, 6, 0, w - 12, h, size, TextAlignmentOptions.Center);
            label.enableAutoSizing = true; label.fontSizeMax = size; label.fontSizeMin = 12;
            return new Hit { Rect = image.rectTransform, Image = image, Text = label, Color = c, Action = action };
        }
    }
}
