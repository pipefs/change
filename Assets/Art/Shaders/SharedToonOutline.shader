Shader "Custom/SharedToonOutline"
{
    Properties
    {
        [MainTexture] _BaseMap ("Colormap / Texture", 2D) = "white" {}
        [MainColor] _BaseColor ("Base Color", Color) = (1, 1, 1, 1)

        [Header(Texture Source)]
        [Toggle] _UseColormap ("Use Colormap", Float) = 1

        [Header(Toon Lighting)]
        _ToonThreshold ("Light Threshold", Range(0, 1)) = 0.45
        _ToonShadowStrength ("Toon Shadow Strength", Range(0, 1)) = 0.35

        [Header(Outline)]
        [Toggle] _EnableOutline ("Enable Outline", Float) = 1
        _OutlineColor ("Outline Color", Color) = (0.10, 0.10, 0.14, 1)
        _OutlineWidth ("Outline Width (Approx. Pixels)", Range(0, 12)) = 2
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        LOD 200

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _UseColormap;
            half _ToonThreshold;
            half _ToonShadowStrength;
            half _EnableOutline;
            half4 _OutlineColor;
            float _OutlineWidth;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct ForwardVaryings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            half3 normalWS : TEXCOORD1;
            float2 uv : TEXCOORD2;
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
            output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
            return output;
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

                half3 albedo = _BaseColor.rgb;
                if (_UseColormap > 0.5h)
                {
                    albedo *= SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb;
                }

                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half facing = saturate(dot(normalize(input.normalWS), normalize(mainLight.direction)));
                half illumination = facing * mainLight.shadowAttenuation;
                half litBand = step(_ToonThreshold, illumination);
                half toonFactor = lerp(1.0h - _ToonShadowStrength, 1.0h, litBand);

                return half4(albedo * toonFactor * mainLight.color, 1.0h);
            }
            ENDHLSL
        }

        // URP renders this pass ONLY when a Render Objects Renderer Feature
        // lists "ToonOutline" under Pass Names. This avoids depending on
        // unsupported automatic multipass behavior.
        Pass
        {
            Name "Outline"
            Tags { "LightMode" = "ToonOutline" }
            Cull Front
            ZWrite Off
            ZTest LEqual
            Blend One Zero

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex OutlineVertex
            #pragma fragment OutlineFragment
            #pragma multi_compile_instancing

            struct OutlineVaryings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            OutlineVaryings OutlineVertex(Attributes input)
            {
                OutlineVaryings output = (OutlineVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                // Outline direction derives from the projected vertex location
                // relative to the object's pivot. This is deliberate: Kenney-style
                // low-poly meshes often split normals at hard edges. Those split
                // normals cause cracks in a normal-expanded outline shell.
                // Identical-position vertices instead receive identical offsets.
                float4 clipPos = TransformObjectToHClip(input.positionOS.xyz);
                float4 pivotClip = TransformObjectToHClip(float3(0.0, 0.0, 0.0));

                float2 vertexNdc = clipPos.xy / max(abs(clipPos.w), 1e-5);
                float2 pivotNdc = pivotClip.xy / max(abs(pivotClip.w), 1e-5);
                float2 dirPixels = (vertexNdc - pivotNdc) * _ScaledScreenParams.xy;

                // If a vertex projects onto the pivot, fall back to its
                // projected normal to avoid a zero offset.
                if (dot(dirPixels, dirPixels) < 1e-7)
                {
                    float3 worldPosition = TransformObjectToWorld(input.positionOS.xyz);
                    float3 worldNormal = normalize(TransformObjectToWorldNormal(input.normalOS));
                    float4 normalClip = TransformWorldToHClip(worldPosition + worldNormal * 0.1);
                    float2 normalNdc = normalClip.xy / max(abs(normalClip.w), 1e-5);
                    dirPixels = (normalNdc - vertexNdc) * _ScaledScreenParams.xy;
                }

                float dirLengthSq = dot(dirPixels, dirPixels);
                float2 direction = dirLengthSq > 1e-7
                    ? dirPixels * rsqrt(dirLengthSq)
                    : float2(0.0, 1.0);

                // Convert target pixels to NDC before clip-space displacement.
                // Unlike normal extrusion, offsets stay stable with camera distance.
                float2 pixelToNdc = 2.0 / _ScaledScreenParams.xy;
                clipPos.xy += direction * (_OutlineWidth * pixelToNdc) * clipPos.w;

                output.positionCS = clipPos;
                return output;
            }

            half4 OutlineFragment(OutlineVaryings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                clip(_EnableOutline - 0.5h);
                clip(_OutlineWidth - 0.001);
                return _OutlineColor;
            }
            ENDHLSL
        }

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
