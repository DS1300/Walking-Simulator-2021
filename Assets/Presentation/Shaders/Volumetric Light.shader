// Raymarched volumetric light for URP 7.3 (Unity 2019.4), used by VolumetricLightFeature.
// Pass 0 marches each low-res view ray to the full distance and stores the in-scattered light curve along it
// (main light with shadows, spot lights with shadows, point lights) with a Henyey-Greenstein phase.
// Passes 1-2 are a separable blur, pass 3 adds the curve over the frame, cut at each pixel's own distance.
// Passes 4-6 are screen-space moon shafts: sky mask around the moon, radial blur toward it, additive composite.
Shader "Hidden/Walking Simulator/Volumetric Light"
{
    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

    struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
    struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

    TEXTURE2D(_VolSource); SAMPLER(sampler_VolSource);
    TEXTURE2D_FLOAT(_CameraDepthTexture); SAMPLER(sampler_CameraDepthTexture);

    float4x4 _VolInvViewProj;
    float3 _VolCameraPos;
    float4 _VolParams;      // x density, y anisotropy, z max distance, w steps
    float4 _VolStrengths;   // x main light, z intensity
    float4 _VolTint;
    float4 _VolMainTint;
    float4 _VolTexelSize;   // low-res texel size (xy) and size (zw)
    float _VolLightIndices[32];
    float _VolLightStrengths[32];
    float _VolLightStarts[32];
    float _VolLightSides[32];
    int _VolLightCount;

    Varyings Vert(Attributes input)
    {
        Varyings o;
        o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
        o.uv = input.uv;
        return o;
    }

    float RawDepth(float2 uv) { return SAMPLE_TEXTURE2D(_CameraDepthTexture, sampler_CameraDepthTexture, uv).r; }

    // Each low-res texel marches its view ray to the full distance, ignoring the scene, and stores the scattering curve
    // along it: _VolSource rgb = total scattering, a = fraction gathered by slice 0; _VolSliceSource rgba = fractions by
    // slices 1-4. The composite reads the curve at each full-res pixel's own distance, so whatever lies behind a beam
    // (leaves, grass, gaps, walls) never changes the low-res values: no blocks or flicker from any angle.
    TEXTURE2D(_VolSliceSource); SAMPLER(sampler_VolSliceSource);
    // Slice ends as step counts out of 16 (the march spacing is quadratic: distance = max * (step / steps)^2).
    // Slice ends as fractions of the march distance (about 1, 3, 7.5, 14 and 23 m of 30 m).
    static const float SliceEnds[5] = { 0.035, 0.098, 0.25, 0.473, 0.766 };

    static const float BlurWeights[4] = { 0.383, 0.242, 0.061, 0.006 };
    // Plain separable blur of all four channels (the data no longer depends on scene depth).
    float4 Blur(float2 uv, float2 axis)
    {
        float4 sum = SAMPLE_TEXTURE2D(_VolSource, sampler_VolSource, uv) * BlurWeights[0];
        for (int i = 1; i < 4; i++)
        {
            sum += SAMPLE_TEXTURE2D(_VolSource, sampler_VolSource, uv + axis * _VolTexelSize.xy * i) * BlurWeights[i];
            sum += SAMPLE_TEXTURE2D(_VolSource, sampler_VolSource, uv - axis * _VolTexelSize.xy * i) * BlurWeights[i];
        }
        return sum / (BlurWeights[0] + 2.0 * (BlurWeights[1] + BlurWeights[2] + BlurWeights[3]));
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always

        // 0: raymarch into two targets (drawn as a full-screen triangle): the total scattering and the slice fractions.
        Pass
        {
            HLSLPROGRAM
            #pragma vertex VertTriangle
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            // Henyey-Greenstein, scaled by 4*PI so isotropic scattering is 1.
            float Phase(float g, float cosTheta)
            {
                float g2 = g * g;
                return (1.0 - g2) / pow(max(1.0 + g2 - 2.0 * g * cosTheta, 1e-4), 1.5);
            }

            Varyings VertTriangle(uint vertexID : SV_VertexID)
            {
                Varyings o;
                o.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                o.uv = GetFullScreenTriangleTexCoord(vertexID);
                return o;
            }

            struct Targets { float4 total : SV_Target0; float4 slices : SV_Target1; };

            Targets Frag(Varyings input)
            {
                // Only the direction comes from the scene; the march itself ignores what the ray hits.
                float3 farWS = ComputeWorldSpacePosition(input.uv, UNITY_RAW_FAR_CLIP_VALUE, _VolInvViewProj);
                float3 dir = normalize(farWS - _VolCameraPos);
                float maxDistance = _VolParams.z;
                int steps = (int)_VolParams.w;

                // Interleaved gradient noise to hide banding; the blur pass removes the grain.
                float2 pixel = input.uv * _VolTexelSize.zw;
                float jitter = frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));

                float g = _VolParams.y;
                Light mainLight = GetMainLight();
                float mainPhase = Phase(g, dot(dir, mainLight.direction)) * _VolStrengths.x;

                float3 scattered = 0;
                float slice[5] = { 0, 0, 0, 0, 0 };
                for (int s = 0; s < steps; s++)
                {
                    // Fixed sample distances from the camera, packed near it (quadratic spacing) where beams of nearby
                    // lights are thin and bright. Each sample stands for its segment.
                    float u = (s + jitter) / steps;
                    float sampleDistance = maxDistance * u * u;
                    float segStart = maxDistance * (float)(s * s) / (float)(steps * steps);
                    float segEnd = maxDistance * (float)((s + 1) * (s + 1)) / (float)(steps * steps);
                    float segment = segEnd - segStart;
                    float3 p = _VolCameraPos + dir * sampleDistance;
                    float3 light = mainLight.color * _VolMainTint.rgb * mainPhase * MainLightRealtimeShadow(TransformWorldToShadowCoord(p));

                    for (int i = 0; i < _VolLightCount; i++)
                    {
                        int lightIndex = (int)_VolLightIndices[i];
                        Light l = GetAdditionalPerObjectLight(lightIndex, p);
                        // Clamped so point lights give a soft halo instead of a hot ball at the light.
                        float attenuation = min(l.distanceAttenuation, 1.0) * l.shadowAttenuation;
                        // Optional start distance: no shaft closer to the light than this (outside a window).
                        float start = _VolLightStarts[i];
                        if (start > 0.0)
                            attenuation *= smoothstep(start - 0.1, start + 0.2, distance(p, _AdditionalLightsPosition[lightIndex].xyz));
                        // Side scatter adds an even (isotropic = 1) share so the beam also shows from the side.
                        light += l.color * attenuation * (Phase(g, dot(dir, l.direction)) + _VolLightSides[i]) * _VolLightStrengths[i];
                    }
                    scattered += light * segment;
                    float lum = dot(light, float3(0.2126, 0.7152, 0.0722));
                    for (int k = 0; k < 5; k++)
                        slice[k] += lum * clamp(SliceEnds[k] * maxDistance - segStart, 0.0, segment);
                }
                float total = max(dot(scattered, float3(0.2126, 0.7152, 0.0722)), 1e-6);
                Targets o;
                o.total = float4(scattered * _VolParams.x, slice[0] / total);
                o.slices = float4(slice[1], slice[2], slice[3], slice[4]) / total;
                return o;
            }
            ENDHLSL
        }

        // 1: horizontal blur, 2: vertical blur (depth-aware so shafts do not bleed across silhouettes).
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragH
            float4 FragH(Varyings input) : SV_Target { return Blur(input.uv, float2(1, 0)); }
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragV
            float4 FragV(Varyings input) : SV_Target { return Blur(input.uv, float2(0, 1)); }
            ENDHLSL
        }

        // 3: additive composite. The pixel reads the low-res scattering curve (bilinear) at its own distance: piecewise
        // linear through the slice ends, so a wall, a leaf or a gap simply cuts the curve where it is.
        Pass
        {
            Blend One One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float4 Frag(Varyings input) : SV_Target
            {
                float rawDepth = RawDepth(input.uv);
                float distance01 = length(ComputeWorldSpacePosition(input.uv, rawDepth, _VolInvViewProj) - _VolCameraPos) / _VolParams.z;
                float4 total = SAMPLE_TEXTURE2D_LOD(_VolSource, sampler_VolSource, input.uv, 0);
                float4 slices = SAMPLE_TEXTURE2D_LOD(_VolSliceSource, sampler_VolSliceSource, input.uv, 0);
                float fractions[7] = { 0, total.a, slices.r, slices.g, slices.b, slices.a, 1 };
                float ends[7] = { 0, SliceEnds[0], SliceEnds[1], SliceEnds[2], SliceEnds[3], SliceEnds[4], 1 };
                float gathered = 1;
                for (int k = 1; k < 7; k++)
                {
                    if (distance01 < ends[k])
                    {
                        gathered = lerp(fractions[k - 1], fractions[k], (distance01 - ends[k - 1]) / (ends[k] - ends[k - 1]));
                        break;
                    }
                }
                return float4(total.rgb * saturate(gathered) * _VolTint.rgb * _VolStrengths.z, 0);
            }
            ENDHLSL
        }

        // 4: moon shaft mask. Sky pixels brighter than the threshold, faded with distance from the moon.
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 _ShaftCenter;   // xy moon uv, z aspect
            float4 _ShaftParams;   // x threshold, y radius (fraction of screen height), zw full-res texel size
            float4 Frag(Varyings input) : SV_Target
            {
                // 4x4 full-res taps cover the whole low-res texel (downsample 4), so thin tree tops give a soft mask
                // that does not pop as the camera moves. Only true sky (depth at the far plane) emits.
                float3 sum = 0;
                for (int i = 0; i < 16; i++)
                {
                    float2 uv = input.uv + (float2(i & 3, i >> 2) - 1.5) * _ShaftParams.zw;
                    float sky = Linear01Depth(RawDepth(uv), _ZBufferParams) > 0.9999 ? 1.0 : 0.0;
                    float3 color = SAMPLE_TEXTURE2D(_VolSource, sampler_VolSource, uv).rgb;
                    float luminance = dot(color, float3(0.299, 0.587, 0.114));
                    // Keeps the sky hue (yellow-green glow near the moon) instead of a grey brightness.
                    sum += color * (max(luminance - _ShaftParams.x, 0.0) / max(luminance, 1e-4)) * sky;
                }
                float2 offset = input.uv - _ShaftCenter.xy;
                offset.x *= _ShaftCenter.z;
                float falloff = saturate(1.0 - length(offset) / _ShaftParams.y);
                return float4(sum / 16.0 * falloff * falloff, 1);
            }
            ENDHLSL
        }

        // 5: radial blur toward the moon (run twice with a shorter step the second time).
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 _ShaftCenter;
            float4 _ShaftBlur;     // x step along the line to the moon
            float4 Frag(Varyings input) : SV_Target
            {
                float2 delta = (_ShaftCenter.xy - input.uv) * _ShaftBlur.x;
                // Per-pixel start offset breaks the 16 taps into noise instead of fixed bands.
                float2 pixel = input.uv * _VolTexelSize.zw;
                float jitter = frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
                float2 uv = input.uv + delta * jitter;
                float3 sum = 0;
                for (int i = 0; i < 16; i++)
                {
                    sum += SAMPLE_TEXTURE2D(_VolSource, sampler_VolSource, uv).rgb;
                    uv += delta;
                }
                return float4(sum / 16.0, 1);
            }
            ENDHLSL
        }

        // 6: additive composite of the moon shafts, tinted like the moon.
        Pass
        {
            Blend One One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 _ShaftColor;
            float4 Frag(Varyings input) : SV_Target
            {
                return float4(SAMPLE_TEXTURE2D(_VolSource, sampler_VolSource, input.uv).rgb * _ShaftColor.rgb, 0);
            }
            ENDHLSL
        }

        // 7: temporal smoothing of the moon shafts. The low-res sky mask flickers on thin branches as the camera moves;
        // blending with the previous frame keeps the glow between the leaves steady.
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            TEXTURE2D(_ShaftHistory); SAMPLER(sampler_ShaftHistory);
            float _ShaftHistoryWeight;
            float4 Frag(Varyings input) : SV_Target
            {
                float3 current = SAMPLE_TEXTURE2D(_VolSource, sampler_VolSource, input.uv).rgb;
                float3 history = SAMPLE_TEXTURE2D(_ShaftHistory, sampler_ShaftHistory, input.uv).rgb;
                return float4(lerp(current, history, _ShaftHistoryWeight), 1);
            }
            ENDHLSL
        }
    }
}
