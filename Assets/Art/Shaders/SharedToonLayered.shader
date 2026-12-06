Shader "Custom/SharedToonLayered"
{
    Properties
    {
        [Header(Layer Colors)]
        _TopColor ("Top Color", Color) = (0.56, 0.87, 0.37, 1)
        [MainColor] _MiddleColor ("Middle Color", Color) = (0.35, 0.73, 0.30, 1)
        _BottomColor ("Bottom Color", Color) = (0.17, 0.53, 0.30, 1)

        [Header(Layer Placement)]
        _GradientHeight ("Gradient Height (Local Units)", Float) = 2
        _GradientOffset ("Gradient Offset (Local Y)", Float) = -1

        [Header(Procedural Variation)]
        _NoiseScale ("Noise Scale", Range(0.1, 20)) = 3
        _NoiseStrength ("Noise Strength", Range(0, 1)) = 0.55

        [Header(Toon Lighting)]
        _ToonThreshold ("Light Threshold", Range(0, 1)) = 0.45
        _ToonShadowStrength ("Toon Shadow Strength", Range(0, 1)) = 0.35
    }

    SubShader
    {
        // The color bands and noise need each mesh's original object-space vertices.
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "DisableBatching" = "True"
        }
        LOD 200

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _TopColor;
            half4 _MiddleColor;
            half4 _BottomColor;
            float _GradientHeight;
            float _GradientOffset;
            float _NoiseScale;
            float _NoiseStrength;
            half _ToonThreshold;
            half _ToonShadowStrength;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct ForwardVaryings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            half3 normalWS : TEXCOORD1;
            float3 positionOS : TEXCOORD2;
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };

        ForwardVaryings ForwardVertex(Attributes input)
        {
            ForwardVaryings output = (ForwardVaryings)0;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_TRANSFER_INSTANCE_ID(input, output);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

            VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
            VertexNormalInputs norm = GetVertexNormalInputs(input.normalOS);
            output.positionCS = pos.positionCS;
            output.positionWS = pos.positionWS;
            output.normalWS = norm.normalWS;
            output.positionOS = input.positionOS.xyz;
            return output;
        }

        // Texture-free, deterministic 3D value noise; stable while objects move.
        // One evaluation is shared by the uneven band boundaries and dark patches.
        float HashCell(float3 cell)
        {
            float3 p = frac(cell * float3(0.1031, 0.1030, 0.0973));
            p += dot(p, p.yzx + 33.33);
            return frac((p.x + p.y) * p.z);
        }

        float ValueNoise3D(float3 position)
        {
            float3 cell = floor(position);
            float3 f = frac(position);
            f = f * f * (3.0 - 2.0 * f);

            float n000 = HashCell(cell);
            float n100 = HashCell(cell + float3(1, 0, 0));
            float n010 = HashCell(cell + float3(0, 1, 0));
            float n110 = HashCell(cell + float3(1, 1, 0));
            float n001 = HashCell(cell + float3(0, 0, 1));
            float n101 = HashCell(cell + float3(1, 0, 1));
            float n011 = HashCell(cell + float3(0, 1, 1));
            float n111 = HashCell(cell + float3(1, 1, 1));

            float nearPlane = lerp(lerp(n000, n100, f.x),
                                   lerp(n010, n110, f.x), f.y);
            float farPlane = lerp(lerp(n001, n101, f.x),
                                  lerp(n011, n111, f.x), f.y);
            return lerp(nearPlane, farPlane, f.z);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForwardOnly" }
            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ForwardVertex
            #pragma fragment ForwardFragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            half4 ForwardFragment(ForwardVaryings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                // Noise exclusivamente para variar los bordes entre colores.
                float noise = ValueNoise3D(input.positionOS * _NoiseScale);

                // Altura calculada en coordenadas locales.
                float height = (input.positionOS.y - _GradientOffset) /
                               max(abs(_GradientHeight), 0.001);

                // Desplazamiento procedural de los límites entre capas.
                height += (noise - 0.5) * _NoiseStrength * 0.42;

                // Transiciones definidas entre los tres colores.
                half lowToMid = (half)step(1.0 / 3.0, height);
                half midToTop = (half)step(2.0 / 3.0, height);

                half3 albedo = lerp(_BottomColor.rgb, _MiddleColor.rgb, lowToMid);
                albedo = lerp(albedo, _TopColor.rgb, midToTop);

                // Iluminación Toon original.
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);

                half facing = saturate(dot(
                    normalize(input.normalWS),
                    normalize(mainLight.direction)
                ));

                half illumination = facing * mainLight.shadowAttenuation;
                half litBand = step(_ToonThreshold, illumination);

                half toonFactor = lerp(
                    1.0h - _ToonShadowStrength,
                    1.0h,
                    litBand
                );

                return half4(albedo * toonFactor * mainLight.color, 1.0h);
            }
            ENDHLSL
        }

        // Same depth-only pass as SharedToonOutline.shader.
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
                DepthVaryings output = (DepthVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half4 DepthFragment(DepthVaryings input) : SV_Target { return 0; }
            ENDHLSL
        }

        // Same shadow-caster pass as SharedToonOutline.shader.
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
                ShadowVaryings output = (ShadowVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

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
                output.positionCS = positionCS;
                return output;
            }

            half4 ShadowFragment(ShadowVaryings input) : SV_Target { return 0; }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
