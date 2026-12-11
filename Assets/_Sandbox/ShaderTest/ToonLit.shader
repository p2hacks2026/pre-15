Shader "P2Hacks/ShaderTest/ToonLit"
{
    Properties
    {
        [MainTexture] _BaseMap ("ベーステクスチャ", 2D) = "white" {}
        [MainColor] _BaseColor ("ベース色", Color) = (1, 1, 1, 1)
        _TextureInfluence ("テクスチャ反映度", Range(0, 1)) = 0.85
        [NoScaleOffset] [Normal] _BumpMap ("法線マップ", 2D) = "bump" {}
        _BumpScale ("法線の強さ", Range(0, 2)) = 0.5
        _Metallic ("金属度", Range(0, 1)) = 0
        _Smoothness ("滑らかさ", Range(0, 1)) = 0.4
        _HighlightStrength ("ハイライトの強さ", Range(0, 1)) = 0.12
        [NoScaleOffset] _EmissionMap ("発光マップ", 2D) = "white" {}
        [HDR] _EmissionColor ("発光色", Color) = (0, 0, 0, 1)
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("面のカリング", Float) = 2

        _ShadowThreshold ("影と中間色の境界", Range(0.05, 0.85)) = 0.35
        _LightThreshold ("中間色と明部の境界", Range(0.05, 0.95)) = 0.70
        _ShadowSoftness ("影の境界の滑らかさ", Range(0.005, 0.25)) = 0.07
        _ShadowColor ("影の色", Color) = (0.68, 0.74, 0.86, 1)
        _ShadowStrength ("影の強さ", Range(0, 1)) = 0.65

        _OutlineColor ("輪郭の色", Color) = (0.086, 0.125, 0.208, 1)
        _OutlineWidth ("輪郭の太さ（描画px）", Range(0, 2)) = 0
        _OutlineStrength ("輪郭の強さ", Range(0, 1)) = 0
        _RimColor ("リムライトの色", Color) = (0.40, 0.88, 0.84, 1)
        _RimStrength ("リムライトの強さ", Range(0, 1)) = 0.12
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Cull [_Cull]
        ZTest LEqual

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _EmissionColor;
            half4 _ShadowColor;
            half4 _OutlineColor;
            half4 _RimColor;
            half _TextureInfluence;
            half _BumpScale;
            half _Metallic;
            half _Smoothness;
            half _HighlightStrength;
            half _ShadowThreshold;
            half _LightThreshold;
            half _ShadowSoftness;
            half _ShadowStrength;
            half _OutlineWidth;
            half _OutlineStrength;
            half _RimStrength;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ToonLitVertex
            #pragma fragment ToonLitFragment
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local_fragment _EMISSION
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                float2 staticLightmapUV : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
                #if defined(_NORMALMAP)
                    half4 tangentWS : TEXCOORD3;
                #endif
                #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                    float4 shadowCoord : TEXCOORD4;
                #endif
                DECLARE_LIGHTMAP_OR_SH(staticLightmapUV, vertexSH, 5);
                #if defined(_ADDITIONAL_LIGHTS_VERTEX)
                    half3 vertexLight : TEXCOORD6;
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings ToonLitVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normal = GetVertexNormalInputs(input.normalOS, input.tangentOS);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.normalWS = normal.normalWS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);

                #if defined(_NORMALMAP)
                    output.tangentWS = half4(normal.tangentWS, input.tangentOS.w * GetOddNegativeScale());
                #endif
                #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                    output.shadowCoord = GetShadowCoord(position);
                #endif
                #if defined(_ADDITIONAL_LIGHTS_VERTEX)
                    output.vertexLight = VertexLighting(position.positionWS, output.normalWS);
                #endif
                OUTPUT_LIGHTMAP_UV(input.staticLightmapUV, unity_LightmapST, output.staticLightmapUV);
                OUTPUT_SH(output.normalWS, output.vertexSH);
                return output;
            }

            void AccumulateToonLight(Light light, InputData inputData, uint meshLayers,
                inout half3 diffuse, inout half3 highlights)
            {
                #if defined(_LIGHT_LAYERS)
                    if (!IsMatchingLightLayer(light.layerMask, meshLayers))
                        return;
                #endif

                // 光源固有の距離減衰・影・色を保ち、表面の明暗を三段階に整える。
                half facing = saturate(dot(inputData.normalWS, light.direction));
                half softness = max(_ShadowSoftness, 0.005h);
                half lightThreshold = max(_LightThreshold, _ShadowThreshold + 0.04h);
                half middleBand = smoothstep(_ShadowThreshold - softness, _ShadowThreshold + softness, facing);
                half lightBand = smoothstep(lightThreshold - softness, lightThreshold + softness, facing);
                half facingFade = smoothstep(0.0h, 0.12h, facing);
                half toonDiffuse = (0.24h + 0.41h * middleBand + 0.35h * lightBand) * facingFade;
                half3 radiance = light.color * (light.distanceAttenuation * light.shadowAttenuation);
                diffuse += radiance * lerp(facing, toonDiffuse, _ShadowStrength);

                half3 halfDirection = SafeNormalize(light.direction + inputData.viewDirectionWS);
                half highlightStart = lerp(0.72h, 0.96h, _Smoothness);
                half highlight = smoothstep(highlightStart, min(highlightStart + 0.04h, 1.0h),
                    saturate(dot(inputData.normalWS, halfDirection)));
                highlights += radiance * (highlight * facingFade);
            }

            half4 ToonLitFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = NormalizeNormalPerPixel(input.normalWS);
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                #if defined(_NORMALMAP)
                    half3 bitangentWS = cross(input.normalWS, input.tangentWS.xyz) * input.tangentWS.w;
                    half3 normalTS = SampleNormal(input.uv, TEXTURE2D_ARGS(_BumpMap, sampler_BumpMap), _BumpScale);
                    inputData.normalWS = NormalizeNormalPerPixel(TransformTangentToWorld(normalTS,
                        half3x3(input.tangentWS.xyz, bitangentWS, input.normalWS)));
                #endif
                #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                    inputData.shadowCoord = input.shadowCoord;
                #elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                #endif
                inputData.bakedGI = SAMPLE_GI(input.staticLightmapUV, input.vertexSH, inputData.normalWS);
                inputData.shadowMask = SAMPLE_SHADOWMASK(input.staticLightmapUV);

                half4 shadowMask = CalculateShadowMask(inputData);
                AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(inputData.normalizedScreenSpaceUV);
                Light mainLight = GetMainLight(inputData, shadowMask, ao);
                MixRealtimeAndBakedGI(mainLight, inputData.normalWS, inputData.bakedGI);

                uint meshLayers = GetMeshRenderingLayer();
                half3 diffuse = 0;
                half3 highlights = 0;
                AccumulateToonLight(mainLight, inputData, meshLayers, diffuse, highlights);

                #if defined(_ADDITIONAL_LIGHTS)
                    #if USE_CLUSTER_LIGHT_LOOP
                        [loop] for (uint lightIndex = 0;
                            lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); ++lightIndex)
                        {
                            CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                            Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, ao);
                            AccumulateToonLight(light, inputData, meshLayers, diffuse, highlights);
                        }
                    #endif

                    uint pixelLightCount = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(pixelLightCount)
                        Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, ao);
                        AccumulateToonLight(light, inputData, meshLayers, diffuse, highlights);
                    LIGHT_LOOP_END
                #elif defined(_ADDITIONAL_LIGHTS_VERTEX)
                    diffuse += input.vertexLight;
                #endif

                // 担当色の上書きは、テクスチャ反映度を下げても維持する。
                half3 baseTexture = SampleAlbedoAlpha(input.uv, TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap)).rgb;
                half3 albedo = _BaseColor.rgb * lerp(1.0h, baseTexture, _TextureInfluence);
                half directLight = saturate(Luminance(diffuse));
                half3 shadowTint = lerp(1.0h, _ShadowColor.rgb, (1.0h - directLight) * _ShadowStrength);
                half3 color = albedo * shadowTint * (diffuse + inputData.bakedGI * ao.indirectAmbientOcclusion);
                half3 highlightColor = lerp(half3(0.65h, 0.65h, 0.65h), albedo, _Metallic);
                color += highlights * highlightColor * _HighlightStrength;

                // 細かな法線マップで輪郭の光がざらつかないよう、形状の法線を使う。
                half3 rimNormal = NormalizeNormalPerPixel(input.normalWS);
                half edge = 1.0h - saturate(dot(rimNormal, inputData.viewDirectionWS));
                half rim = smoothstep(0.55h, 0.95h, edge) * lerp(0.45h, 1.0h, directLight);
                color += _RimColor.rgb * (rim * _RimStrength);
                color += SampleEmission(input.uv, _EmissionColor.rgb, TEXTURE2D_ARGS(_EmissionMap, sampler_EmissionMap));

                half fog = InitializeInputDataFog(float4(input.positionWS, 1.0), 0);
                return half4(MixFog(color, fog), 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Outline"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Front
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha, Zero One

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex OutlineVertex
            #pragma fragment OutlineFragment
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            struct OutlineAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct OutlineVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            OutlineVaryings OutlineVertex(OutlineAttributes input)
            {
                OutlineVaryings output = (OutlineVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float4 positionCS = TransformWorldToHClip(output.positionWS);
                float3 normalVS = TransformWorldToViewDir(TransformObjectToWorldNormal(input.normalOS));
                float4 normalCS = mul(UNITY_MATRIX_P, float4(normalVS, 0.0));
                float2 screenSize = max(GetScaledScreenParams().xy, 1.0);

                // 透視除算後の法線方向をピクセル単位で求め、縦横比と描画スケールを補正する。
                float2 direction = (normalCS.xy * positionCS.w - positionCS.xy * normalCS.w) * screenSize;
                float2 unitDirection = direction * rsqrt(max(dot(direction, direction), 1e-8));
                float distanceFade = IsPerspectiveProjection() ? saturate((45.0 - positionCS.w) / 15.0) : 1.0;
                float width = clamp(_OutlineWidth, 0.0, 2.0) * distanceFade;
                positionCS.xy += unitDirection * (2.0 * width * max(positionCS.w, 0.0) / screenSize);
                output.positionCS = positionCS;
                return output;
            }

            half4 OutlineFragment(OutlineVaryings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half fog = InitializeInputDataFog(float4(input.positionWS, 1.0), 0);
                return half4(MixFog(_OutlineColor.rgb, fog), saturate(_OutlineColor.a * _OutlineStrength));
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ColorMask 0

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormalsOnly" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma shader_feature_local _NORMALMAP
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl"
            ENDHLSL
        }
    }

    CustomEditor "ShaderTest.ToonLitShaderGUI"
}
