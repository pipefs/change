Shader "Skybox/DimensionalSkybox"
{
    Properties
    {
        [Header(Dimension Control)]
        [Toggle] _UseGlobalDimension("Use Global Dimension", Float) = 1
        _PreviewDimension("Preview Dimension A to B", Range(0, 1)) = 0
        _Exposure("Exposure", Range(0, 4)) = 1

        [Header(Deep Space)]
        _SpaceBrightness("Space Base Brightness", Range(0, 0.20)) = 0.018

        [Header(Nebula)]
        _NebulaIntensity("Nebula Intensity", Range(0, 3)) = 1.20
        _NebulaScale("Nebula Detail Scale", Range(1, 12)) = 4.0
        _NebulaCoverage("Nebula Coverage", Range(0, 1)) = 0.83
        _NebulaContrast("Nebula Contrast", Range(0.5, 3)) = 1.25
        _NebulaWarp("Nebula Distortion", Range(0, 2)) = 0.95
        _NebulaRotation("Nebula Orientation", Range(0, 360)) = 18

        // Same property names as the original skybox. Existing materials preserve
        // their A/B colors; their meaning becomes deep-space / cloud / accent.
        [Header(Dimension A)]
        [HDR] _HorizonColorA("A - Nebula Highlights", Color) = (1.00, 0.90, 0.78, 1)
        [HDR] _MidColorA("A - Nebula Body", Color) = (0.44, 0.82, 0.86, 1)
        [HDR] _ZenithColorA("A - Deep Space Tint", Color) = (0.20, 0.58, 0.85, 1)

        [Header(Dimension B)]
        [HDR] _HorizonColorB("B - Nebula Highlights", Color) = (1.00, 0.72, 0.82, 1)
        [HDR] _MidColorB("B - Nebula Body", Color) = (0.62, 0.53, 0.92, 1)
        [HDR] _ZenithColorB("B - Deep Space Tint", Color) = (0.18, 0.14, 0.40, 1)

        [Header(Seamless Stars)]
        _StarDensity("Star Density", Range(12, 85)) = 43
        _StarCoverage("Star Abundance", Range(0, 1)) = 0.18
        _StarSize("Star Size", Range(0.03, 0.22)) = 0.105
        _StarBrightness("Star Brightness", Range(0, 6)) = 1.25
        _StarGlow("Bright Star Glow", Range(0, 1)) = 0.42
        _TwinkleAmount("Twinkle Amount", Range(0, 1)) = 0
        _TwinkleSpeed("Twinkle Speed", Range(0, 5)) = 1.1
        [HDR] _StarColorA("A - Star Color", Color) = (0.83, 0.95, 1.00, 1)
        [HDR] _StarColorB("B - Star Color", Color) = (1.00, 0.82, 0.98, 1)
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off
        ZTest LEqual

        Pass
        {
            Name "Dimensional Space Skybox"
            Tags { "LightMode" = "Always" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float3 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 directionWS : TEXCOORD0;
            };

            CBUFFER_START(UnityPerMaterial)
                float _UseGlobalDimension;
                float _PreviewDimension;
                float _Exposure;
                float _SpaceBrightness;
                float _NebulaIntensity;
                float _NebulaScale;
                float _NebulaCoverage;
                float _NebulaContrast;
                float _NebulaWarp;
                float _NebulaRotation;

                float4 _HorizonColorA;
                float4 _MidColorA;
                float4 _ZenithColorA;
                float4 _HorizonColorB;
                float4 _MidColorB;
                float4 _ZenithColorB;

                float _StarDensity;
                float _StarCoverage;
                float _StarSize;
                float _StarBrightness;
                float _StarGlow;
                float _TwinkleAmount;
                float _TwinkleSpeed;
                float4 _StarColorA;
                float4 _StarColorB;
            CBUFFER_END

            // Set globally by the existing DimensionVisualController.
            float _DimensionBlend;

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                // A direction, not (worldPosition - cameraPosition).
                // Skybox remains fixed relative to view ORIENTATION and never gains
                // parallax or a camera-position-dependent pattern.
                output.directionWS = mul((float3x3)unity_ObjectToWorld, input.positionOS);
                return output;
            }

            // Hashes avoid texture lookups. Every procedure depends on a 3D
            // direction so neither cube UV faces nor equirectangular seams exist.
            float Hash13(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float3 Hash33(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.xxy + p.yxx) * p.zyx);
            }

            float Noise3D(float3 p)
            {
                float3 cell = floor(p);
                float3 f = frac(p);
                float3 u = f * f * (3.0 - 2.0 * f);

                float n000 = Hash13(cell + float3(0, 0, 0));
                float n100 = Hash13(cell + float3(1, 0, 0));
                float n010 = Hash13(cell + float3(0, 1, 0));
                float n110 = Hash13(cell + float3(1, 1, 0));
                float n001 = Hash13(cell + float3(0, 0, 1));
                float n101 = Hash13(cell + float3(1, 0, 1));
                float n011 = Hash13(cell + float3(0, 1, 1));
                float n111 = Hash13(cell + float3(1, 1, 1));

                float bottom = lerp(lerp(n000, n100, u.x), lerp(n010, n110, u.x), u.y);
                float top = lerp(lerp(n001, n101, u.x), lerp(n011, n111, u.x), u.y);
                return lerp(bottom, top, u.z);
            }

            float3 OrientNebula(float3 dir)
            {
                float a = radians(_NebulaRotation);
                float c = cos(a);
                float s = sin(a);
                return float3(c * dir.x - s * dir.z, dir.y, s * dir.x + c * dir.z);
            }

            // Continuous across every direction; no y-based atmosphere/horizon.
            void EvaluateNebula(float3 originalDir, out float nebula, out float filaments)
            {
                float3 dir = OrientNebula(originalDir);
                float3 axis = normalize(float3(0.43, 0.69, -0.57));
                float band = pow(saturate(1.0 - abs(dot(dir, axis))), 2.0);

                float3 coarse = dir * 2.15;
                float warpA = Noise3D(coarse + float3(12.8, 4.1, 5.9)) - 0.5;
                float warpB = Noise3D(coarse + float3(-7.4, 19.1, 8.3)) - 0.5;
                // Reuse two low-frequency samples for the third warp axis.
                float warpC = 0.52 * warpA - 0.68 * warpB;
                float3 p = dir * _NebulaScale
                         + _NebulaWarp * 1.70 * float3(warpA, warpB, warpC);

                float large = Noise3D(p + float3(7.1, 2.3, 15.4));
                float medium = Noise3D(p * 2.06 + float3(3.7, 9.6, 1.2));
                float small = Noise3D(p * 4.15 + float3(11.2, 6.1, 4.8));
                float cloud = large * 0.63 + medium * 0.26 + small * 0.11;

                float broadMask = saturate(band * 0.93 + _NebulaCoverage * 0.50 - 0.19);
                float shape = smoothstep(0.37, 0.74, cloud);
                shape = pow(shape, _NebulaContrast);
                nebula = _NebulaIntensity * broadMask * shape;
                filaments = saturate((medium - 0.46) * 2.3) * saturate((small - 0.39) * 1.8);
                filaments *= shape;
            }

            // Unlike the previous cube-face UV star grid, this samples a SMALL
            // luminous sphere inside each 3D lattice cell. Each star center stays
            // away from cell borders. No rectangle edges, cube seams or UV tiling.
            float SampleStarLayer(float3 dir, float density, float abundance,
                                  float radius, float seed, float glowAmount)
            {
                float3 p = dir * density + seed * float3(3.17, 7.43, 11.81);
                float3 cell = floor(p);
                float3 local = frac(p);
                float3 random3 = Hash33(cell + seed * 17.17);
                float chance = Hash13(cell + seed * 53.73);

                // Coordinates [0.30,0.70] + radius <= 0.92: not clipped by grid cell.
                float3 center = 0.30 + 0.40 * random3;
                float distanceToStar = length(local - center);
                float starRadius = radius * lerp(0.71, 1.10, Hash13(cell + seed * 8.31));

                // Calculate derivatives ONLY from continuous coordinates, outside
                // branches. Avoids the stray squares/lines caused by fwidth in
                // divergent cell conditions in the earlier shader.
                float pixelWidth = min(0.032, 0.55 * (length(ddx(p)) + length(ddy(p))));
                float edge = max(0.010, pixelWidth);
                float core = 1.0 - smoothstep(starRadius - edge, starRadius + edge, distanceToStar);

                float rare = Hash13(cell + seed * 21.09);
                // Compact support: the halo reaches zero BEFORE any cell edge.
                float haloRadius = min(0.27, starRadius * 2.1);
                float halo = pow(saturate(1.0 - distanceToStar / max(haloRadius, 0.001)), 2.0);
                float glow = halo * glowAmount * step(0.91, rare) * 0.90;

                float brightness = lerp(0.35, 1.45, Hash13(cell + seed * 31.17));
                float twinkle = 1.0;
                if (_TwinkleAmount > 0.001)
                {
                    float phase = 6.2831853 * Hash13(cell + seed * 9.13);
                    float wave = 0.85 + 0.15 * sin(_Time.y * _TwinkleSpeed + phase);
                    twinkle = lerp(1.0, wave, _TwinkleAmount);
                }

                float present = step(1.0 - saturate(abundance), chance);
                return (core + glow) * brightness * twinkle * present;
            }

            float GetStars(float3 dir)
            {
                float density = _StarDensity;
                float radius = _StarSize;
                // Three independent populations: distant pinpricks, ordinary
                // stars and a handful of brighter stars. No long cross-shaped
                // flares, so no visible grids of lines.
                float faint = SampleStarLayer(dir, density * 1.44, _StarCoverage * 0.70,
                                              radius * 0.77, 1.71, 0.0);
                float normal = SampleStarLayer(dir, density * 0.80, _StarCoverage,
                                               radius, 9.13, _StarGlow * 0.16);
                float bright = SampleStarLayer(dir, density * 0.43, _StarCoverage * 0.52,
                                               radius * 1.12, 17.43, _StarGlow);
                return _StarBrightness * (0.48 * faint + 0.78 * normal + 1.30 * bright);
            }

            float4 frag(Varyings input) : SV_Target
            {
                float3 dir = normalize(input.directionWS);
                float blend = (_UseGlobalDimension > 0.5)
                    ? saturate(_DimensionBlend) : saturate(_PreviewDimension);

                // Evaluate procedural noise once; share the identical cloud layout
                // across both dimensions, only blend its colors.
                float nebula;
                float filaments;
                EvaluateNebula(dir, nebula, filaments);
                float3 deepTint = lerp(_ZenithColorA.rgb, _ZenithColorB.rgb, blend);
                float3 bodyTint = lerp(_MidColorA.rgb, _MidColorB.rgb, blend);
                float3 highlightTint = lerp(_HorizonColorA.rgb, _HorizonColorB.rgb, blend);
                float3 space = deepTint * _SpaceBrightness
                    + bodyTint * nebula * 0.80
                    + highlightTint * (nebula * filaments * 0.32);

                float3 starTint = lerp(_StarColorA.rgb, _StarColorB.rgb, blend);
                float3 result = space + starTint * GetStars(dir);
                return float4(result * _Exposure, 1.0);
            }
            ENDHLSL
        }
    }
    FallBack Off
}