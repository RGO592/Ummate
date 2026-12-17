Shader "Susupjung/SpiritGrid/GridLines"
{
    Properties
    {
        _BaseColor ("Line Color", Color) = (0.92,1,0.82,0.95)
        _HexWidth ("Hex Flat-to-flat Width", Float) = 10
        _LineWidth ("Line Width", Float) = 0.14
        _BorderWidth ("Border Width", Float) = 0.22
        _MinPixelWidth ("Minimum Screen Width", Float) = 1.25
        _MapMin ("Map Local Minimum", Vector) = (-5,-5.773503,0,0)
        _MapSize ("Map Local Size", Vector) = (215,210.732,0,0)
        _MapDimensions ("Offset Columns / Rows", Vector) = (21,24,0,0)
        _CellState ("Map State (G present)", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+10" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -1
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 localGround : TEXCOORD0; };
            TEXTURE2D(_CellState); SAMPLER(sampler_CellState);
            CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor, _MapMin, _MapSize, _MapDimensions;
            float _HexWidth, _LineWidth, _BorderWidth, _MinPixelWidth;
            CBUFFER_END
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                // Quad UV encodes GridRoot local X/Z, including its rotation and scale.
                output.localGround = _MapMin.xy + input.uv * _MapSize.xy;
                return output;
            }
            float2 HexCenter(float2 coord)
            {
                return float2(_HexWidth * (coord.x + coord.y * 0.5), _HexWidth * 0.8660254037844386 * coord.y);
            }
            float2 WorldHex(float2 p)
            {
                float radius = _HexWidth / 1.7320508075688772;
                float2 qr = float2((0.5773502691896257 * p.x - p.y / 3.0) / radius, (2.0 / 3.0 * p.y) / radius);
                float3 cube = float3(qr, -qr.x - qr.y);
                float3 rounded = round(cube);
                float3 error = abs(rounded - cube);
                if (error.x > error.y && error.x > error.z) rounded.x = -rounded.y - rounded.z;
                else if (error.y > error.z) rounded.y = -rounded.x - rounded.z;
                return rounded.xy;
            }
            float2 State(float2 hex)
            {
                // Odd-row offset, identical to HexMetrics.OffsetColumn, including negative rows.
                float2 cell = float2(hex.x + floor(hex.y * 0.5), hex.y);
                if (any(cell < 0) || any(cell >= _MapDimensions.xy)) return 0;
                return SAMPLE_TEXTURE2D_LOD(_CellState, sampler_CellState, (cell + 0.5) / _MapDimensions.xy, 0).rg;
            }
            float Coverage(float distanceToLine, float pixel, float width)
            {
                float halfWidth = max(width, pixel * _MinPixelWidth) * 0.5;
                return 1.0 - smoothstep(halfWidth - pixel * 0.5, halfWidth + pixel * 0.5, distanceToLine);
            }
            half4 Frag(Varyings input) : SV_Target
            {
                float pixel = clamp(length(fwidth(input.localGround)), 0.00001, _HexWidth * 0.05);
                float2 hex = WorldHex(input.localGround);
                float2 state = State(hex);
                clip(state.y - 0.5);
                float2 offset = input.localGround - HexCenter(hex);
                // Fold the pointy-top hex into one quadrant. Only two edge normals remain.
                float2 p = abs(offset);
                float diagonal = dot(p, float2(0.5, 0.8660254037844386));
                float distanceToEdge = _HexWidth * 0.5 - max(p.x, diagonal);
                float sx = offset.x < 0 ? -1.0 : 1.0;
                float sy = offset.y < 0 ? -1.0 : 1.0;
                float2 neighbor = p.x >= diagonal ? float2(sx, 0) : float2((sx - sy) * 0.5, sy);
                float width = lerp(_BorderWidth, _LineWidth, State(hex + neighbor).y);
                float lines = Coverage(distanceToEdge, pixel, width);
                clip(lines - 0.001);
                return half4(_BaseColor.rgb, _BaseColor.a * lines);
            }
            ENDHLSL
        }
    }
}
