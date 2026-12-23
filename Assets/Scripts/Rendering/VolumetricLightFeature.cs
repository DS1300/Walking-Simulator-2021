using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace WalkingSimulator.Presentation
{
    // Raymarched volumetric light (god rays) for URP 7: main light with shadows, spot lights with shadows, point lights.
    // Rendered at reduced resolution as a scattering curve along each view ray, blurred, then cut at each pixel's own
    // distance and added on top of the frame.
    // Also adds screen-space moon shafts that stream around anything in front of the moon (held objects, trees).
    // Needs "Depth Texture" enabled on the URP asset. Look settings live in the VolumetricLight volume override.
    public class VolumetricLightFeature : ScriptableRendererFeature
    {
        [System.Serializable]
        public class Settings
        {
            public Shader shader;
            [Range(1, 4)] public int downsample = 4;
            [Range(8, 64)] public int steps = 16;
            public bool blur = true;
        }

        public Settings settings = new Settings();
        VolumetricLightPass pass;
        Material material;

        public override void Create()
        {
            if (settings.shader == null) settings.shader = Shader.Find("Hidden/Walking Simulator/Volumetric Light");
            if (settings.shader != null && (material == null || material.shader != settings.shader))
                material = CoreUtils.CreateEngineMaterial(settings.shader);
            pass = new VolumetricLightPass(material, settings) { renderPassEvent = RenderPassEvent.AfterRenderingTransparents };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            var cameraType = renderingData.cameraData.camera.cameraType;
            if (material == null || cameraType == CameraType.Preview || cameraType == CameraType.Reflection) return;
            if (!renderingData.cameraData.requiresDepthTexture && !renderingData.cameraData.isSceneViewCamera) return;
            var volume = VolumeManager.instance.stack.GetComponent<VolumetricLight>();
            if (volume == null || volume.intensity.value <= 0f || volume.density.value <= 0f) return;
            pass.Setup(renderer.cameraColorTarget, volume);
            renderer.EnqueuePass(pass);
        }

        class VolumetricLightPass : ScriptableRenderPass
        {
            const int MaxLights = 32;
            static readonly int RayTexture = Shader.PropertyToID("_VolumetricLightRays");
            static readonly int BlurTexture = Shader.PropertyToID("_VolumetricLightBlur");
            static readonly int SliceTexture = Shader.PropertyToID("_VolumetricLightSlices");
            static readonly int SliceBlurTexture = Shader.PropertyToID("_VolumetricLightSlicesBlur");
            static readonly int SliceSourceTexture = Shader.PropertyToID("_VolSliceSource");
            static readonly int InvViewProj = Shader.PropertyToID("_VolInvViewProj");
            static readonly int CameraPos = Shader.PropertyToID("_VolCameraPos");
            static readonly int Params = Shader.PropertyToID("_VolParams");
            static readonly int Strengths = Shader.PropertyToID("_VolStrengths");
            static readonly int Tint = Shader.PropertyToID("_VolTint");
            static readonly int MainTint = Shader.PropertyToID("_VolMainTint");
            static readonly int LightIndices = Shader.PropertyToID("_VolLightIndices");
            static readonly int LightCount = Shader.PropertyToID("_VolLightCount");
            static readonly int LightStrengths = Shader.PropertyToID("_VolLightStrengths");
            static readonly int LightStarts = Shader.PropertyToID("_VolLightStarts");
            static readonly int LightSides = Shader.PropertyToID("_VolLightSides");
            static readonly int TexelSize = Shader.PropertyToID("_VolTexelSize");
            static readonly int SourceTexture = Shader.PropertyToID("_VolSource");
            static readonly int ShaftCenter = Shader.PropertyToID("_ShaftCenter");
            static readonly int ShaftParams = Shader.PropertyToID("_ShaftParams");
            static readonly int ShaftColor = Shader.PropertyToID("_ShaftColor");
            static readonly int ShaftBlur = Shader.PropertyToID("_ShaftBlur");
            static readonly int ShaftHistory = Shader.PropertyToID("_ShaftHistory");
            static readonly int ShaftHistoryWeight = Shader.PropertyToID("_ShaftHistoryWeight");
            const float HistoryWeight = .75f;
            // Previous frame of the moon shafts (game cameras only), cleared when the moon leaves the screen.
            RenderTexture shaftHistory;
            bool historyValid;

            readonly Material material;
            readonly Settings settings;
            readonly float[] indices = new float[MaxLights];
            readonly float[] strengths = new float[MaxLights];
            readonly float[] starts = new float[MaxLights];
            readonly float[] sides = new float[MaxLights];
            RenderTargetIdentifier source;
            VolumetricLight volume;

            public VolumetricLightPass(Material material, Settings settings)
            {
                this.material = material;
                this.settings = settings;
            }

            public void Setup(RenderTargetIdentifier source, VolumetricLight volume)
            {
                this.source = source;
                this.volume = volume;
            }

            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            {
                var camera = renderingData.cameraData.camera;
                var cmd = CommandBufferPool.Get("Volumetric Light");

                var desc = renderingData.cameraData.cameraTargetDescriptor;
                desc.width = Mathf.Max(1, desc.width / settings.downsample);
                desc.height = Mathf.Max(1, desc.height / settings.downsample);
                desc.depthBufferBits = 0;
                desc.msaaSamples = 1;
                desc.colorFormat = RenderTextureFormat.ARGBHalf;
                cmd.GetTemporaryRT(RayTexture, desc, FilterMode.Bilinear);
                cmd.GetTemporaryRT(BlurTexture, desc, FilterMode.Bilinear);

                Matrix4x4 viewProj = GL.GetGPUProjectionMatrix(camera.projectionMatrix, true) * camera.worldToCameraMatrix;
                Vector3 cameraPos = camera.transform.position;
                float maxDistance = volume.maxDistance.value;
                material.SetMatrix(InvViewProj, viewProj.inverse);
                material.SetVector(CameraPos, cameraPos);
                material.SetVector(Params, new Vector4(volume.density.value, volume.anisotropy.value, maxDistance, settings.steps));
                material.SetVector(Strengths, new Vector4(volume.mainLight.value, volume.additionalLights.value, volume.intensity.value, 0f));
                material.SetColor(Tint, volume.tint.value);
                material.SetColor(MainTint, volume.mainLightTint.value);
                material.SetVector(TexelSize, new Vector4(1f / desc.width, 1f / desc.height, desc.width, desc.height));

                // Only spot and point lights whose range can reach the marched volume.
                var lights = renderingData.lightData.visibleLights;
                int mainIndex = renderingData.lightData.mainLightIndex;
                int maxAdditional = UniversalRenderPipeline.maxVisibleAdditionalLights;
                int additionalIndex = 0, count = 0;
                for (int i = 0; i < lights.Length && additionalIndex < maxAdditional; i++)
                {
                    if (i == mainIndex) continue;
                    var light = lights[i];
                    if (light.lightType != LightType.Directional && count < MaxLights &&
                        Vector3.Distance(light.localToWorldMatrix.GetColumn(3), cameraPos) < maxDistance + light.range)
                    {
                        float strength = volume.additionalLights.value;
                        var source = light.light != null ? light.light.GetComponent<VolumetricLightSource>() : null;
                        // Point lights only scatter through the Point Lights multiplier (off by default), unless they
                        // have their own VolumetricLightSource, like the carried Hand Lantern.
                        if (source != null)
                        {
                            strength *= source.strength;
                            if (strength > 0f && source.occludeHalo &&
                                Physics.Linecast(cameraPos, source.transform.position, out RaycastHit hit,
                                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
                                !hit.transform.IsChildOf(source.transform.parent))
                                strength = 0f;
                        }
                        else if (light.lightType == LightType.Point) strength *= volume.pointLights.value;
                        if (strength > 0f)
                        {
                            indices[count] = additionalIndex;
                            starts[count] = source != null ? source.startDistance : 0f;
                            sides[count] = source != null ? source.sideScatter : 0f;
                            strengths[count++] = strength;
                        }
                    }
                    additionalIndex++;
                }
                material.SetFloatArray(LightIndices, indices);
                material.SetFloatArray(LightStrengths, strengths);
                material.SetFloatArray(LightStarts, starts);
                material.SetFloatArray(LightSides, sides);
                material.SetInt(LightCount, count);

                // One march per low-res texel along its view ray, ignoring the scene: the total scattering plus how
                // much of it is gathered by fixed distances (slices). The composite reads that curve at each pixel's own
                // distance, so what lies behind a beam never changes the low-res values (no blocks from any angle).
                // The sources are bound explicitly (_VolSource, _VolSliceSource); Blit's _MainTex is not used.
                cmd.GetTemporaryRT(SliceTexture, desc, FilterMode.Bilinear);
                cmd.GetTemporaryRT(SliceBlurTexture, desc, FilterMode.Bilinear);
                CoreUtils.DrawFullScreen(cmd, material, new RenderTargetIdentifier[] { RayTexture, SliceTexture }, null, 0);
                // Three blur rounds: fewer left the jitter grain visible inside bright headlight cones.
                for (int i = 0; settings.blur && i < 3; i++)
                {
                    BlurPair(cmd, RayTexture, BlurTexture);
                    BlurPair(cmd, SliceTexture, SliceBlurTexture);
                }
                cmd.SetGlobalTexture(SourceTexture, RayTexture);
                cmd.SetGlobalTexture(SliceSourceTexture, SliceTexture);
                cmd.Blit(RayTexture, source, material, 3);
                cmd.ReleaseTemporaryRT(SliceTexture);
                cmd.ReleaseTemporaryRT(SliceBlurTexture);

                // Screen-space moon shafts: bright sky near the moon, blurred radially toward it, added on top.
                Vector4 moon;
                if (volume.shaftsIntensity.value > 0f && MoonOnScreen(ref renderingData, viewProj, cameraPos, out moon))
                {
                    float aspect = (float)desc.width / desc.height;
                    float length = volume.shaftsLength.value;
                    cmd.SetGlobalVector(ShaftCenter, new Vector4(moon.x, moon.y, aspect, moon.z));
                    var full = renderingData.cameraData.cameraTargetDescriptor;
                    cmd.SetGlobalVector(ShaftParams, new Vector4(volume.shaftsThreshold.value, volume.shaftsRadius.value, 1f / full.width, 1f / full.height));
                    cmd.SetGlobalColor(ShaftColor, volume.shaftsTint.value * volume.shaftsIntensity.value * moon.z);
                    cmd.SetGlobalTexture(SourceTexture, source);
                    cmd.Blit(source, RayTexture, material, 4);
                    cmd.SetGlobalVector(ShaftBlur, new Vector4(length / 16f, 0f, 0f, 0f));
                    cmd.SetGlobalTexture(SourceTexture, RayTexture);
                    cmd.Blit(RayTexture, BlurTexture, material, 5);
                    cmd.SetGlobalVector(ShaftBlur, new Vector4(length / 128f, 0f, 0f, 0f));
                    cmd.SetGlobalTexture(SourceTexture, BlurTexture);
                    cmd.Blit(BlurTexture, RayTexture, material, 5);
                    if (renderingData.cameraData.camera.cameraType == CameraType.Game)
                    {
                        if (shaftHistory == null || shaftHistory.width != desc.width || shaftHistory.height != desc.height)
                        {
                            if (shaftHistory != null) shaftHistory.Release();
                            shaftHistory = new RenderTexture(desc.width, desc.height, 0, RenderTextureFormat.ARGBHalf) { hideFlags = HideFlags.HideAndDontSave };
                            historyValid = false;
                        }
                        cmd.SetGlobalTexture(SourceTexture, RayTexture);
                        cmd.SetGlobalTexture(ShaftHistory, shaftHistory);
                        cmd.SetGlobalFloat(ShaftHistoryWeight, historyValid ? HistoryWeight : 0f);
                        cmd.Blit(RayTexture, BlurTexture, material, 7);
                        cmd.Blit(BlurTexture, shaftHistory);
                        historyValid = true;
                        cmd.SetGlobalTexture(SourceTexture, BlurTexture);
                        cmd.Blit(BlurTexture, source, material, 6);
                    }
                    else
                    {
                        cmd.SetGlobalTexture(SourceTexture, RayTexture);
                        cmd.Blit(RayTexture, source, material, 6);
                    }
                }
                else historyValid = false;

                cmd.ReleaseTemporaryRT(RayTexture);
                cmd.ReleaseTemporaryRT(BlurTexture);
                context.ExecuteCommandBuffer(cmd);
                CommandBufferPool.Release(cmd);
            }

            void BlurPair(CommandBuffer cmd, int rays, int temp)
            {
                cmd.SetGlobalTexture(SourceTexture, rays);
                cmd.Blit(rays, temp, material, 1);
                cmd.SetGlobalTexture(SourceTexture, temp);
                cmd.Blit(temp, rays, material, 2);
            }

            // Moon position in the same uv space the shader uses for the depth texture; z fades it out as it leaves the screen.
            static bool MoonOnScreen(ref RenderingData renderingData, Matrix4x4 viewProj, Vector3 cameraPos, out Vector4 moon)
            {
                moon = Vector4.zero;
                int mainIndex = renderingData.lightData.mainLightIndex;
                if (mainIndex < 0) return false;
                Vector3 toLight = -(Vector3)renderingData.lightData.visibleLights[mainIndex].localToWorldMatrix.GetColumn(2);
                Vector4 clip = viewProj * new Vector4(cameraPos.x + toLight.x * 1000f, cameraPos.y + toLight.y * 1000f, cameraPos.z + toLight.z * 1000f, 1f);
                if (clip.w <= 0f) return false;
                float x = clip.x / clip.w * .5f + .5f;
                float y = clip.y / clip.w * .5f + .5f;
                if (SystemInfo.graphicsUVStartsAtTop) y = 1f - y;
                float outside = Mathf.Max(Mathf.Abs(x - .5f), Mathf.Abs(y - .5f)) - .5f;
                float fade = Mathf.Clamp01(1f - outside * 3f);
                if (fade <= 0f) return false;
                moon = new Vector4(x, y, fade, 0f);
                return true;
            }
        }
    }
}
