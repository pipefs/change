Shader "Custom/PlayerOccluded"
{
    Properties
    {
        [MainColor] _SilhouetteColor ("Occluded Silhouette Color", Color) = (0.11, 0.14, 0.20, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
        }

        Pass
        {
            Name "OccludedSilhouette"
            Tags { "LightMode" = "UniversalForwardOnly" }

            // Render only behind geometry already stored in the depth buffer.
            // The Renderer Feature must ALSO use Depth Test = Greater,
            // Write Depth = false, and must execute AfterRenderingOpaques.
            ZTest Greater
            ZWrite Off
            Cull Back
            Blend One Zero

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _SilhouetteColor;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                return _SilhouetteColor;
            }
            ENDHLSL
        }
    }

    Fallback Off
}
