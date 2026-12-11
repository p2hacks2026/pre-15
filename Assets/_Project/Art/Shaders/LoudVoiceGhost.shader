Shader "P2Hacks/LoudVoiceGhost"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }
        ZTest Always
        ZWrite Off
        Cull Off

        Pass
        {
            Name "LoudVoiceGhost"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            // x: 透明度、yz: 輪郭の変位、w: ぼかし幅（1080p換算）。
            // マテリアル固有の値ではなく、描画するカメラから渡す。
            float4 _LoudVoiceGhostParams;

            float3 ReadScene(float2 uv)
            {
                return SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;
            }

            // ずらした位置にある輪郭だけを抽出し、広い範囲の色を白くしない。
            float SoftEdge(float2 uv, float2 radius, out float3 average)
            {
                float3 left = ReadScene(uv - float2(radius.x, 0.0));
                float3 right = ReadScene(uv + float2(radius.x, 0.0));
                float3 down = ReadScene(uv - float2(0.0, radius.y));
                float3 up = ReadScene(uv + float2(0.0, radius.y));
                average = (left + right + down + up) * 0.25;
                float difference = max(length(right - left), length(up - down));
                return smoothstep(0.035, 0.45, difference);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half4 original = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                float amount = saturate(_LoudVoiceGhostParams.x);
                if (amount <= 0.0001) return original;

                // 描画解像度に応じてピクセル換算し、解像度が変わっても見た目をそろえる。
                float2 pixel = abs(ddx(uv)) + abs(ddy(uv));
                float resolutionScale = max(0.25, _ScreenParams.y / 1080.0);
                float2 shift = _LoudVoiceGhostParams.yz * pixel * resolutionScale;
                float2 radius = max(0.5, _LoudVoiceGhostParams.w) * pixel * resolutionScale;

                float3 averageA, averageB;
                float edgeA = SoftEdge(uv + shift, radius, averageA);
                float edgeB = SoftEdge(uv - shift, radius, averageB);
                float edge = max(edgeA, edgeB);
                float3 blur = (averageA + averageB) * 0.5;
                float3 softened = lerp(original.rgb, blur, edge * amount * 0.35);
                float3 ghost = lerp(softened, float3(0.85, 0.85, 0.85), edge * amount);

                return half4(ghost, original.a);
            }
            ENDHLSL
        }
    }
}
