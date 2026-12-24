using UnityEngine;

namespace MetaLab
{
    /// <summary>Counts presses of the Interaction SDK poke button and shows its state.</summary>
    public class PokeCounter : MonoBehaviour
    {
        public Oculus.Interaction.PokeInteractable Poke;
        public Renderer Face;
        public int Count { get; private set; }
        private Oculus.Interaction.InteractableState _last;

        private void Update()
        {
            if (!Poke) return;
            if (Poke.State == Oculus.Interaction.InteractableState.Select && _last != Oculus.Interaction.InteractableState.Select) Count++;
            _last = Poke.State;
            if (Face) Face.material.SetColor("_BaseColor", _last switch
            {
                Oculus.Interaction.InteractableState.Select => Palette.Green,
                Oculus.Interaction.InteractableState.Hover => Palette.Orange,
                _ => Palette.Blue,
            });
        }
    }
}
