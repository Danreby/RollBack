// Parede vista por dentro (WallGlass.cs): um vidro fosco com linhas, que some longe do personagem
Shader "RollBack/WallGlass"
{
    Properties
    {
        _Tint ("Cor", Color) = (0.16, 0.18, 0.22, 0.22)
        _Line ("Linhas", Color) = (0.85, 0.90, 1.0, 0.20)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+20" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint, _Line;
                float4 _Center;             // xyz, raio
                float4 _Contact0, _Contact1; // mão e pé: xyz, força
                float _Top, _Fade;
            CBUFFER_END

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                float2 plane : TEXCOORD1;
            };

            Varyings vert(float4 vertex : POSITION, float2 uv : TEXCOORD0)
            {
                Varyings o;
                o.world    = TransformObjectToWorld(vertex.xyz);
                o.position = TransformWorldToHClip(o.world);
                o.plane    = float2(dot(o.world, normalize(TransformObjectToWorldDir(float3(1, 0, 0)))), o.world.y);
                return o;
            }

            float touch(float3 p, float4 at)
            {
                return at.w * smoothstep(0.34, 0.05, distance(p, at.xyz));
            }

            half4 frag(Varyings i) : SV_Target
            {
                clip(_Top - i.world.y);
                float round = 1 - smoothstep(0.35, 1, distance(i.world, _Center.xyz) / _Center.w);
                float2 cell = abs(frac(i.plane) - 0.5);
                float2 width = fwidth(i.plane) * 1.2 + 0.004;
                float grid  = max(smoothstep(0.5 - width.x, 0.5, cell.x), smoothstep(0.5 - width.y, 0.5, cell.y));
                float edge  = smoothstep(0.05, 0.0, _Top - i.world.y);
                float shade = saturate(touch(i.world, _Contact0) + touch(i.world, _Contact1));
                half4 color = lerp(_Tint, half4(_Line.rgb, _Tint.a + _Line.a), max(grid, edge));
                color.rgb  *= 1 - 0.7 * shade;
                color.a     = (color.a + 0.28 * shade) * round * _Fade;
                return color;
            }
            ENDHLSL
        }
    }
}
