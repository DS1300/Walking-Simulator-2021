// Fake coloured light shaft for the chapel stained glass windows (URP 7).
// The mesh holds the beam walls and the light pool on the floor, both with the window UVs.
// uv2.x = fade along the beam (precomputed), uv2.y = 0 for the beam volume, 1 for the floor pool.
Shader "Walking Simulator/Stained Glass Beam"
{
    Properties
    {
        _BaseMap ("Stained Glass", 2D) = "white" {}
        [HDR] _Tint ("Light Tint", Color) = (0.75, 0.8, 0.95, 1)
        _BeamIntensity ("Beam Intensity", Range(0, 2)) = 0.18
        _PoolIntensity ("Floor Pool Intensity", Range(0, 4)) = 1
        _SoftDepth ("Soft Intersection (m)", Range(0.01, 2)) = 0.6
        _BeamBlur ("Beam Colour Blur (mip)", Range(0, 10)) = 10
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Beam"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _Tint;
            half _BeamIntensity;
            half _PoolIntensity;
            half _SoftDepth;
            half _BeamBlur;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float2 data : TEXCOORD1; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 data : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float3 viewDirWS : TEXCOORD3;
                float4 screenPos : TEXCOORD4;
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(positionWS);
                o.uv = input.uv;
                o.data = input.data;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.viewDirWS = GetCameraPositionWS() - positionWS;
                o.screenPos = ComputeScreenPos(o.positionCS);
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float pool = input.data.y;
                // The floor pool shows the crisp pattern; the beam in the air only carries its blurred colours.
                half4 glass = SAMPLE_TEXTURE2D_LOD(_BaseMap, sampler_BaseMap, input.uv, lerp(_BeamBlur, 0, pool));
                half3 color = glass.rgb * glass.a * _Tint.rgb;

                // Beam volume: fade faces seen edge-on, soft where it meets geometry, and close to the camera.
                float2 screenUV = input.screenPos.xy / input.screenPos.w;
                float sceneDepth = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                float fragDepth = input.screenPos.w;
                float soft = saturate((sceneDepth - fragDepth) / _SoftDepth);
                float facing = saturate(abs(dot(normalize(input.normalWS), normalize(input.viewDirWS))) * 1.6);
                float nearFade = saturate((fragDepth - 0.4) / 1.5);
                float beam = input.data.x * facing * soft * nearFade * _BeamIntensity;

                return half4(color * lerp(beam, input.data.x * _PoolIntensity, pool), 0);
            }
            ENDHLSL
        }
    }
}
