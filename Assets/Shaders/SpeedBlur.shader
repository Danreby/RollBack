// Borrão de velocidade: as bordas da tela escorrem na direção do ponto para onde o personagem corre e o centro
// continua nítido. Chamado por SpeedBlurPass (SpeedEffects), só durante a disparada.
Shader "Hidden/RollBack/SpeedBlur"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off

        Pass
        {
            Name "SpeedBlur"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            #define SAMPLES 10

            float4 _SpeedBlur; // xy: ponto de fuga na tela (0 a 1), z: força, w: raio que continua nítido

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv     = input.texcoord;
                float2 away   = uv - _SpeedBlur.xy;
                float aspect  = _ScreenParams.x / _ScreenParams.y;
                float radius  = length(away * float2(aspect, 1.0));
                float amount  = smoothstep(_SpeedBlur.w, _SpeedBlur.w + 0.75, radius) * _SpeedBlur.z;

                // Ruído por pixel: com poucas amostras, granula em vez de aparecerem cópias da imagem
                float jitter  = InterleavedGradientNoise(input.positionCS.xy, 0);
                half3 color   = 0;
                for (int i = 0; i < SAMPLES; i++)
                {
                    float t = (i + jitter) / SAMPLES;
                    color  += SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv - away * (amount * t), 0).rgb;
                }
                return half4(color / SAMPLES, 1);
            }
            ENDHLSL
        }
    }
}
