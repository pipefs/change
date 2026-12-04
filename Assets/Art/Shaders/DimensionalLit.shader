Shader "Custom/DimensionalLit"
{
    Properties
    {
        [MainTexture] _BaseMap ("Kenney Colormap", 2D) = "white" {}
        [MainColor] _BaseColor ("Base Color", Color) = (1, 1, 1, 1)

        [Header(Colormap Source)]
        [Toggle] _UseColormap ("Use Colormap", Float) = 1
        _NoTextureLuminance ("No Texture Luminance", Range(0, 1)) = 0.5

        [Header(Dimensional Color)]
        _DimensionInfluence ("Dimension Influence (0 = Original)", Range(0, 1)) = 1
        _PreviewDimension ("Preview Dimension (0 = A, 1 = B)", Range(0, 1)) = 0

        [Header(Palette A)]
        _PaletteAShadow ("A - Dark", Color) = (0.10, 0.36, 0.41, 1)
        _PaletteAMid    ("A - Mid", Color) = (0.29, 0.72, 0.65, 1)
        _PaletteALight  ("A - Light", Color) = (0.70, 0.93, 0.83, 1)

        [Header(Palette B)]
        _PaletteBShadow ("B - Dark", Color) = (0.26, 0.19, 0.45, 1)
        _PaletteBMid    ("B - Mid", Color) = (0.57, 0.42, 0.77, 1)
        _PaletteBLight  ("B - Light", Color) = (0.89, 0.69, 0.87, 1)

        [Header(Toon Lighting)]
        _ToonThreshold ("Light Threshold", Range(0, 1)) = 0.45
        _ToonShadowStrength ("Toon Shadow Strength", Range(0, 1)) = 0.35
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        LOD 200

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        // SRP Batcher: all per-material values live in this single constant buffer.
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _UseColormap;
            half _NoTextureLuminance;
            half _DimensionInfluence;
            half _PreviewDimension;
            half4 _PaletteAShadow;
            half4 _PaletteAMid;
            half4 _PaletteALight;
            half4 _PaletteBShadow;
            half4 _PaletteBMid;
            half4 _PaletteBLight;
            half _ToonThreshold;
            half _ToonShadowStrength;
        CBUFFER_END

        // GLOBAL values, deliberately NOT in Properties or UnityPerMaterial.
        // Stage 1: _UseGlobalDimension defaults to 0, allowing material previews.
        // Stage 2: controller sets _UseGlobalDimension = 1 and _DimensionBlend = 0/1.
        float _UseGlobalDimension;
        float _DimensionBlend;

        // Optional shared palettes controlled by DimensionVisualController.
        // These are shader globals, not per-material properties.
        float _UseGlobalPalette;
        float4 _GlobalPaletteAShadow;
        float4 _GlobalPaletteAMid;
        float4 _GlobalPaletteALight;
        float4 _GlobalPaletteBShadow;
        float4 _GlobalPaletteBMid;
        float4 _GlobalPaletteBLight;

        struct Attributes
        {
            float4 positionOS : POSITION;
            half3 normalOS : NORMAL;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            half3 normalWS : TEXCOORD1;
            float2 uv : TEXCOORD2;
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Varyings LitVertex(Attributes input)
        {
            Varyings output = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_TRANSFER_INSTANCE_ID(input, output);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
            VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
            VertexNormalInputs norm = GetVertexNormalInputs(input.normalOS);
            output.positionCS = pos.positionCS;
            output.positionWS = pos.positionWS;
            output.normalWS = norm.normalWS;
            output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
            return output;
        }

        half3 PaletteGradient(half luma, half3 darkColor, half3 midColor, half3 lightColor)
        {
            half lower = saturate(luma * 2.0h);
            half upper = saturate((luma - 0.5h) * 2.0h);
            half3 darkToMid = lerp(darkColor, midColor, lower);
            return lerp(darkToMid, lightColor, upper);
        }

        half3 DimensionalAlbedo(half3 original, half luma)
        {
            // Grayscale selects palette tones without carrying over original hues.
            luma = saturate(luma);
            half useGlobalPalette = saturate((half)_UseGlobalPalette);
            half3 aDark  = lerp(_PaletteAShadow.rgb, _GlobalPaletteAShadow.rgb, useGlobalPalette);
            half3 aMid   = lerp(_PaletteAMid.rgb, _GlobalPaletteAMid.rgb, useGlobalPalette);
            half3 aLight = lerp(_PaletteALight.rgb, _GlobalPaletteALight.rgb, useGlobalPalette);
            half3 bDark  = lerp(_PaletteBShadow.rgb, _GlobalPaletteBShadow.rgb, useGlobalPalette);
            half3 bMid   = lerp(_PaletteBMid.rgb, _GlobalPaletteBMid.rgb, useGlobalPalette);
            half3 bLight = lerp(_PaletteBLight.rgb, _GlobalPaletteBLight.rgb, useGlobalPalette);
            half3 colorA = PaletteGradient(luma, aDark, aMid, aLight);
            half3 colorB = PaletteGradient(luma, bDark, bMid, bLight);
            half state = lerp(_PreviewDimension, saturate(_DimensionBlend), saturate(_UseGlobalDimension));
            half3 paletteColor = lerp(colorA, colorB, saturate(state));
            return lerp(original, paletteColor, saturate(_DimensionInfluence));
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex LitVertex
            #pragma fragment LitFragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            half4 LitFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                // Use Colormap = 0: bypass texture and use an explicit palette luminance.
                // Original mode (Influence = 0) uses Base Color without a texture.
                half3 original = _BaseColor.rgb;
                half luma = _NoTextureLuminance;
                UNITY_BRANCH
                if (_UseColormap > 0.5h)
                {
                    half4 sampled = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
                    original = sampled.rgb;
                    luma = dot(original, half3(0.2126h, 0.7152h, 0.0722h));
                }
                half3 albedo = DimensionalAlbedo(original, luma);

                // Simple 2-level toon lighting with real-time main-light shadow reception.
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light light = GetMainLight(shadowCoord);
                half facing = saturate(dot(normalize(input.normalWS), normalize(light.direction)));
                half visible = facing * light.shadowAttenuation;
                half band = step(_ToonThreshold, visible);
                half lightingFactor = lerp(1.0h - _ToonShadowStrength, 1.0h, band);

                // Deliberately one directional light only in this initial shader.
                return half4(albedo * lightingFactor * light.color, 1.0h);
            }
            ENDHLSL
        }

        // Depth prepass support (opaque objects).
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma vertex DepthVertex
            #pragma fragment DepthFragment
            #pragma multi_compile_instancing

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            DepthVaryings DepthVertex(Attributes input)
            {
                DepthVaryings o = (DepthVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return o;
            }

            half4 DepthFragment(DepthVaryings input) : SV_Target { return 0; }
            ENDHLSL
        }

        // Opaque shadow caster: the model casts shadows in either dimension.
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex ShadowVertex
            #pragma fragment ShadowFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            ShadowVaryings ShadowVertex(Attributes input)
            {
                ShadowVaryings o = (ShadowVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                float3 lightDirWS = _LightDirection;
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                    lightDirWS = normalize(_LightPosition - positionWS);
                #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirWS));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                o.positionCS = positionCS;
                return o;
            }

            half4 ShadowFragment(ShadowVaryings input) : SV_Target { return 0; }
            ENDHLSL
        }
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
