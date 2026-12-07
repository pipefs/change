Shader "Hidden/NucleoCelebration/Glow"
{
    Properties
    {
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Shape ("Shape", Float) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Blend SrcAlpha One
            Cull Off
            ZWrite Off
            ZTest LEqual
            ColorMask RGB

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _Shape;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv * 2.0 - 1.0;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 p = input.uv;
                float radius = length(p);
                float intensity;

                if (_Shape < 0.5)
                {
                    intensity = pow(saturate(1.0 - radius), 2.0);
                }
                else if (_Shape < 1.5)
                {
                    float halo = saturate(1.0 - abs(radius - 0.65) * 4.0);
                    intensity = halo * halo;
                }
                else if (_Shape < 2.5)
                {
                    float heightFade = saturate(1.0 - abs(p.y));
                    float taper = lerp(1.0, 3.0, saturate(0.5 + p.y * 0.5));
                    intensity = 0.73 * pow(saturate(1.0 - abs(p.x) * taper), 4.0) * heightFade;
                }
                else if (_Shape < 3.5)
                {
                    float shard = abs(p.x) + abs(p.y);
                    intensity = 1.0 - smoothstep(0.45, 0.95, shard);
                }
                else
                {
                    float edgeDistance = abs(radius - 0.78);
                    float pixel = max(fwidth(radius) * 0.75, 0.001);
                    float edge = 1.0 - smoothstep(0.021 - pixel, 0.021 + pixel, edgeDistance);
                    float glow = saturate(1.0 - edgeDistance * 10.0);
                    intensity = saturate(edge * 0.9 + glow * glow * 0.25);
                }

                return half4(_Tint.rgb, _Tint.a * intensity);
            }
            ENDHLSL
        }
    }
}
