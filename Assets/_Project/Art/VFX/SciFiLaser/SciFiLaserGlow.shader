Shader "P2hacks/VFX/Sci-Fi Laser Glow"
{
    Properties
    {
        [HDR] _Tint ("Glow Color", Color) = (4.5, 0.035, 0.015, 1)
        [HDR] _CoreTint ("Core Color", Color) = (3.8, 3.1, 2.8, 1)
        [Enum(Beam, 0, Impact, 1, Flare, 2)] _Mode ("Shape", Float) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" }

        Pass
        {
            Name "LaserGlow"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend One One
            ColorMask RGB
            Cull Off
            ZWrite Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Tint;
                float4 _CoreTint;
                float _Mode;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            float2 Beam(float2 uv, float time)
            {
                // 幅の狭い白芯に、柔らかい外周と進行方向に流れる明滅を重ねる。
                float across = abs(uv.y * 2.0 - 1.0);
                float edge = max(fwidth(across) * 0.5, 0.01);
                float core = 1.0 - smoothstep(0.065, 0.15 + edge, across);
                float body = 1.0 - smoothstep(0.12, 0.43 + edge, across);
                float halo = 1.0 - smoothstep(0.16, 1.0, across);
                float band = 0.5 + 0.5 * sin(uv.x * 75.0 - time * 21.0);
                float packet = 0.5 + 0.5 * sin(uv.x * 18.0 - time * 8.0);
                float flicker = 0.95 + 0.05 * sin(time * 33.0);
                float glow = body * (0.23 + 0.26 * band * band * packet) + 0.19 * halo * halo;
                return float2(glow, core * (0.85 + 0.15 * packet)) * flicker;
            }

            float2 Impact(float2 uv, float time)
            {
                // 着弾の中心から床面を広がる二重のリングを描く。
                float radius = length(uv * 2.0 - 1.0);
                float edge = max(fwidth(radius), 0.01);
                float pulse = frac(time * 1.3);
                float ringRadius = lerp(0.16, 0.92, pulse);
                float ring = 1.0 - smoothstep(0.018, 0.064 + edge, abs(radius - ringRadius));
                float ringLife = smoothstep(0.0, 0.12, pulse) * (1.0 - smoothstep(0.52, 1.0, pulse));
                float stationaryRing = 1.0 - smoothstep(0.025, 0.085 + edge, abs(radius - 0.39));
                float halo = 1.0 - smoothstep(0.02, 1.0, radius);
                float core = 1.0 - smoothstep(0.035, 0.23 + edge, radius);
                float pulseBrightness = 0.9 + 0.1 * sin(time * 29.0);
                float rim = 1.0 - smoothstep(0.86, 1.0, radius);
                float glow = 0.85 * halo * halo + 0.65 * ring * ringLife + 0.38 * stationaryRing;
                return float2(glow * rim, core * core * pulseBrightness);
            }

            float2 Flare(float2 uv, float time)
            {
                // 床近くの白い発光核と赤い光、上方向へ短く飛ぶ火花を描く。
                float2 p = float2(uv.x * 2.0 - 1.0, uv.y - 0.08);
                float r = length(p * float2(1.0, 2.4));
                float halo = 1.0 - smoothstep(0.04, 0.85, r);
                float core = 1.0 - smoothstep(0.025, 0.24, r);
                float spark = 0.0;
                [unroll]
                for (int i = 0; i < 5; i++)
                {
                    float seed = (float)i;
                    float phase = frac(time * (1.8 + seed * 0.13) + seed * 0.237);
                    float angle = lerp(-1.08, 1.08, seed * 0.25);
                    float2 direction = float2(sin(angle), cos(angle));
                    float along = dot(p, direction);
                    float across = abs(dot(p, float2(direction.y, -direction.x)));
                    float edge = max(fwidth(across), 0.006);
                    float head = lerp(0.06, 0.78, phase);
                    float streak = (1.0 - smoothstep(0.012, 0.025 + edge, across)) *
                        smoothstep(head - 0.12, head - 0.06, along) *
                        (1.0 - smoothstep(head, head + 0.025, along));
                    spark = max(spark, streak * (1.0 - phase));
                }
                float fade = smoothstep(0.0, 0.06, uv.y) * (1.0 - smoothstep(0.85, 1.0, uv.y)) *
                    (1.0 - smoothstep(0.88, 1.0, abs(p.x)));
                return float2((halo * halo + spark * 0.55) * fade,
                    (core * core + spark * 0.45) * fade);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 intensity;
                if (_Mode < 0.5)
                    intensity = Beam(input.uv, _Time.y);
                else if (_Mode < 1.5)
                    intensity = Impact(input.uv, _Time.y);
                else
                    intensity = Flare(input.uv, _Time.y);

                float3 glow = intensity.x * _Tint.rgb * _Tint.a;
                float3 core = intensity.y * _CoreTint.rgb * _CoreTint.a;
                return half4(glow + core, 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
