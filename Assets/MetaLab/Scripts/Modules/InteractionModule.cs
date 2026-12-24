using System.Linq;
using System.Text;
using UnityEngine;

namespace MetaLab
{
    /// <summary>
    /// The Interaction SDK ships its own rig of interactors. It stays inactive until this module is on, so it never
    /// competes with the lab's own pointers and grabbing.
    /// </summary>
    public class InteractionModule : LabModule
    {
        private Transform[] _items;
        private Pose[] _home;
        private bool _handMeshWasOn;

        public override void Setup()
        {
            Id = "interaction"; Title = "Interaction SDK"; Category = ModuleCatalog.Hands;
            Info = "Meta's ready-made interactions: pinch, palm and distance grab with hands, grip grab with controllers, two-handed scaling, and a pokeable button that stops your finger. Point at the far cubes and pinch to pull them in.";
            Button("Put everything back", ResetItems);
        }

        public override string Unsupported() => L.interactionRig && L.interactionPlayground ? null : "missing from this build";

        protected override void TurnOn()
        {
            if (_items == null)
            {
                _items = L.interactionPlayground.GetComponentsInChildren<Rigidbody>(true).Select(r => r.transform).ToArray();
                _home = _items.Select(t => new Pose(t.localPosition, t.localRotation)).ToArray();
            }
            var at = Lab.InFront(0.55f, 0, -0.45f);
            L.interactionPlayground.transform.position = at;
            var f = at - Lab.HeadPosition; f.y = 0;
            L.interactionPlayground.transform.rotation = Quaternion.LookRotation(f);
            ResetItems();
            L.interactionRig.SetActive(true);
            L.interactionPlayground.SetActive(true);
            L.Get<HandsModule>().ShowMesh(false);
        }

        protected override void TurnOff()
        {
            L.interactionPlayground.SetActive(false);
            L.interactionRig.SetActive(false);
            L.Get<HandsModule>().ShowMesh(true);
        }

        private void ResetItems()
        {
            if (_items == null) return;
            for (var i = 0; i < _items.Length; i++)
            {
                _items[i].localPosition = _home[i].position;
                _items[i].localRotation = _home[i].rotation;
                _items[i].localScale = Vector3.one * 0.09f;
            }
        }

        public override void Status(StringBuilder s)
        {
            if (_items == null) return;
            foreach (var t in _items)
            {
                var g = t.GetComponent<Oculus.Interaction.Grabbable>();
                s.AppendLine($"{t.name}: {(g && g.SelectingPointsCount > 0 ? $"<color=#59EB85>held by {g.SelectingPointsCount}</color>" : "free")}");
            }
            var button = L.interactionPlayground.GetComponentInChildren<PokeCounter>(true);
            if (button) s.AppendLine($"Button presses: {button.Count}");
        }
    }
}
