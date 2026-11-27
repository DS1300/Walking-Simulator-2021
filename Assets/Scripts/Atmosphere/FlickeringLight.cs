using UnityEngine;

// Candle-like flicker for a light and, optionally, the emission of glow renderers (for example a window lit from inside).
// Everything is set in the Inspector; the flicker only runs in Play mode.
public class FlickeringLight : MonoBehaviour
{
    public Light targetLight;
    public float baseIntensity = 1.2f;
    [Range(0f, 1f)] public float flickerAmount = 0.35f;
    public float flickerSpeed = 3.5f;

    [Tooltip("Renderers whose emission follows the flicker (uses a property block, the material stays shared).")]
    public Renderer[] glowRenderers;
    [ColorUsage(false, true)] public Color glowColor = new Color(0.9f, 0.5f, 0.18f);

    static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
    MaterialPropertyBlock block;
    float seed;

    void OnEnable()
    {
        block = new MaterialPropertyBlock();
        seed = Random.value * 100f;
    }

    void Update()
    {
        float t = Time.time * flickerSpeed + seed;
        float noise = Mathf.PerlinNoise(t, seed) * 0.7f + Mathf.PerlinNoise(t * 3.1f, seed + 7f) * 0.3f;
        float level = 1f - flickerAmount + flickerAmount * 2f * noise;
        if (targetLight) targetLight.intensity = baseIntensity * level;
        if (glowRenderers == null) return;
        block.SetColor(EmissionColor, glowColor * level);
        foreach (var r in glowRenderers)
            if (r) r.SetPropertyBlock(block);
    }
}
