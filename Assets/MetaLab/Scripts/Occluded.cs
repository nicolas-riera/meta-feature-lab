using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace MetaLab
{
    /// <summary>
    /// Extends Dynamic occlusion to things that are not drawn by <see cref="Gfx"/>: the menu, labels, and the hand and
    /// controller models. Their own materials come back when the module is switched off.
    /// </summary>
    public static class Occluded
    {
        private static readonly int OccludeId = Shader.PropertyToID("_Occlude");
        private static Material _ui, _menuText, _label;
        private static readonly Dictionary<Material, Material> Twins = new();
        private static readonly Dictionary<Renderer, Material[]> Swapped = new();

        public static Material Ui => _ui ? _ui : _ui = new Material(Lab.FindShader("MetaLab/UI"));
        public static Material MenuText => _menuText ? _menuText : _menuText = Text();
        public static Material LabelText => _label ? _label : _label = Text();

        private static Material Text() => new(TMP_Settings.defaultFontAsset.material) { shader = Lab.FindShader("MetaLab/Text") };

        public static bool Menu
        {
            get => Ui.GetFloat(OccludeId) > 0.5f;
            set { Ui.SetFloat(OccludeId, value ? 1 : 0); MenuText.SetFloat(OccludeId, value ? 1 : 0); }
        }

        /// <summary>Repeated while the module is on, because the SDK loads and swaps these models at any time.</summary>
        public static void SwapModels()
        {
            Swap(Lab.Tracking);
        }

        private static void Swap(Transform root)
        {
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r is not (MeshRenderer or SkinnedMeshRenderer) || r.GetComponent<TMP_Text>()) continue;
                var materials = r.sharedMaterials;
                var changed = false;
                for (var i = 0; i < materials.Length; i++)
                {
                    var m = materials[i];
                    if (!m || m.renderQueue > 2450 || m.shader.name.StartsWith("MetaLab/")) continue;
                    if (!changed) Swapped[r] = r.sharedMaterials;
                    materials[i] = Twin(m);
                    changed = true;
                }
                if (changed) r.sharedMaterials = materials;
            }
        }

        private static Material Twin(Material m)
        {
            if (Twins.TryGetValue(m, out var twin) && twin) return twin;
            twin = new Material(Lab.FindShader("MetaLab/OccludedLit"));
            Texture Tex(string a, string b) => m.HasProperty(a) && m.GetTexture(a) ? m.GetTexture(a) : m.HasProperty(b) ? m.GetTexture(b) : null;
            if (Tex("_BaseMap", "_MainTex") is { } albedo) twin.SetTexture("_BaseMap", albedo);
            if (Tex("_BumpMap", "_BumpMap") is { } normal) twin.SetTexture("_BumpMap", normal);
            twin.SetColor("_BaseColor", m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white);
            return Twins[m] = twin;
        }

        public static void RestoreModels()
        {
            foreach (var (r, materials) in Swapped) if (r) r.sharedMaterials = materials;
            Swapped.Clear();
        }
    }
}
