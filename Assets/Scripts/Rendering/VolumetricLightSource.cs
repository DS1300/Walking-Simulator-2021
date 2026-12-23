using UnityEngine;

namespace WalkingSimulator.Presentation
{
    // Per-light multiplier for the volumetric light shafts. 0 removes this light from the effect.
    [RequireComponent(typeof(Light))]
    public class VolumetricLightSource : MonoBehaviour
    {
        [Range(0f, 4f)] public float strength = 1f;
        [Tooltip("The shaft is only visible farther than this from the light (meters), e.g. past a window for a light placed outside.")]
        [Min(0f)] public float startDistance = 0f;
        [Tooltip("Extra even scattering added to the forward-heavy phase: makes the beam visible from the side while the front view barely changes.")]
        [Range(0f, 3f)] public float sideScatter = 0f;
        public bool occludeHalo;
    }
}
