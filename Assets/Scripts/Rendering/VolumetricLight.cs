using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace WalkingSimulator.Presentation
{
    // Volume override for the raymarched light shafts drawn by VolumetricLightFeature.
    // Scenes without a Volume use these defaults. Per-light multipliers: VolumetricLightSource.
    [Serializable, VolumeComponentMenu("Walking Simulator/Volumetric Light")]
    public class VolumetricLight : VolumeComponent
    {
        [Tooltip("Overall brightness of the light shafts. 0 turns the effect off.")]
        public ClampedFloatParameter intensity = new ClampedFloatParameter(1f, 0f, 4f);
        [Tooltip("How much light the air scatters per metre.")]
        public ClampedFloatParameter density = new ClampedFloatParameter(0.012f, 0f, 0.3f);
        [Tooltip("Forward scattering: higher values make shafts brighter when looking toward the light.")]
        public ClampedFloatParameter anisotropy = new ClampedFloatParameter(0.5f, -0.9f, 0.95f);
        [Tooltip("Distance in metres the rays are marched. Keep at or below the URP shadow distance.")]
        public ClampedFloatParameter maxDistance = new ClampedFloatParameter(30f, 5f, 150f);
        [Tooltip("Contribution of the main directional light (the moon).")]
        public ClampedFloatParameter mainLight = new ClampedFloatParameter(0.1f, 0f, 4f);
        [Tooltip("Colour of the main light scattering, matched to the yellow-green moon of the skybox.")]
        public ColorParameter mainLightTint = new ColorParameter(new Color(1f, 0.96f, 0.62f), false, false, true);
        [Tooltip("Contribution of realtime spot and point lights (headlights, candles, windows).")]
        public ClampedFloatParameter additionalLights = new ClampedFloatParameter(2f, 0f, 4f);
        [Tooltip("Extra multiplier for point lights (candles, windows) on top of Additional Lights. Spot lights and point lights with a VolumetricLightSource are not affected.")]
        public ClampedFloatParameter pointLights = new ClampedFloatParameter(0f, 0f, 4f);
        public ColorParameter tint = new ColorParameter(Color.white, false, false, true);

        [Header("Moon Shafts (screen space)")]
        [Tooltip("Brightness of the screen-space shafts that stream from the moon around anything in front of it (held objects, trees, crypts). 0 turns them off.")]
        public ClampedFloatParameter shaftsIntensity = new ClampedFloatParameter(0.6f, 0f, 4f);
        [Tooltip("Colour of the moon shafts, multiplied with the sky colour around the moon.")]
        public ColorParameter shaftsTint = new ColorParameter(new Color(0.8f, 1f, 0.45f), false, false, true);
        [Tooltip("Sky brightness below which nothing emits shafts.")]
        public ClampedFloatParameter shaftsThreshold = new ClampedFloatParameter(0.08f, 0f, 1f);
        [Tooltip("Size of the sky area around the moon that emits shafts, as a fraction of the screen height.")]
        public ClampedFloatParameter shaftsRadius = new ClampedFloatParameter(0.35f, 0.05f, 1.5f);
        [Tooltip("How far the shafts reach from the moon across the screen.")]
        public ClampedFloatParameter shaftsLength = new ClampedFloatParameter(0.7f, 0.1f, 1f);
    }
}
