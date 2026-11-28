using UnityEngine;

// Pulsing rim outline that shows where an object belongs or what to use, e.g. the Bible on the fountain
// pedestal (visible until it is placed) or the spikes lever (visible until the spikes are lowered).
public class PlacementOutline : MonoBehaviour
{
    public Bible2 fountain;
    public LowerSpikes spikes;
    [Tooltip("Copies of the target meshes using the Rim Highlight material.")]
    public Renderer[] outline;
    [Range(0f, 2f)] public float intensity = .8f;
    [Tooltip("Pulses per second.")]
    [Min(0f)] public float pulseSpeed = .6f;
    [Range(0f, 1f)] public float pulseAmount = .5f;
    [Min(.01f)] public float fadeDuration = .5f;

    float level = -1f;
    MaterialPropertyBlock block;

    void Update()
    {
        bool visible = (fountain != null && !fountain.Placed) || (spikes != null && !spikes.IsLowered);
        float target = visible ? 1f : 0f;
        if (level == target && !visible) return;
        level = Mathf.MoveTowards(Mathf.Max(level, 0f), target, Time.deltaTime / fadeDuration);

        if (block == null) block = new MaterialPropertyBlock();
        float pulse = 1f - pulseAmount * (.5f + .5f * Mathf.Sin(Time.time * pulseSpeed * 2f * Mathf.PI));
        block.SetFloat("_Intensity", level * intensity * pulse);
        foreach (var outlineRenderer in outline)
        {
            if (outlineRenderer == null) continue;
            outlineRenderer.SetPropertyBlock(block);
            outlineRenderer.enabled = level > 0f;
        }
    }
}
