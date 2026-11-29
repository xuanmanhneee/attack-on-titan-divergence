// Bộ lọc hoạt hình toàn màn hình cho URP (chạy bằng Full Screen Pass Renderer Feature):
//  1) làm mịn kiểu tranh vẽ (Kuwahara) để bớt hạt của texture ảnh thật,
//  2) chia sáng tối thành từng mảng, tăng nhẹ độ tươi màu,
//  3) viền nét theo chỗ đứt về độ sâu (đường bao) và đổi hướng bề mặt (cạnh khối).
// _ToonStrength là biến toàn cục do ToonStyle đặt; mặc định 0 nên scene không có ToonStyle giữ nguyên hình.
Shader "Hidden/Trost/ToonOutline"
{
    Properties
    {
        _LineColor ("Màu viền", Color) = (0.07, 0.045, 0.035, 1)
        _LineWidth ("Bề rộng viền (px ở 1080p)", Range(0.5, 3)) = 1.25
        _LineOpacity ("Độ đậm viền", Range(0, 1)) = 0.85
        _DepthThreshold ("Ngưỡng viền theo độ sâu", Range(0.002, 0.2)) = 0.035
        _NormalThreshold ("Ngưỡng viền theo hướng mặt", Range(0.05, 1.5)) = 0.55
        _LineFadeStart ("Viền bắt đầu mờ (m)", Float) = 35
        _LineFadeEnd ("Viền mất hẳn (m)", Float) = 150
        _Bands ("Số nấc sáng tối", Range(2, 12)) = 6
        _BandSoftness ("Độ mềm giữa các nấc", Range(0.01, 0.5)) = 0.24
        _BandStrength ("Độ mạnh phân mảng", Range(0, 1)) = 0.55
        _Saturation ("Độ tươi màu", Range(0.8, 1.6)) = 1.12
        _Paint ("Làm mịn kiểu tranh vẽ", Range(0, 1)) = 0.9
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        Pass
        {
            Name "TrostToon"

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareNormalsTexture.hlsl"

            float _ToonStrength;

            half4 _LineColor;
            float _LineWidth, _LineOpacity, _DepthThreshold, _NormalThreshold, _LineFadeStart, _LineFadeEnd;
            float _Bands, _BandSoftness, _BandStrength, _Saturation, _Paint;

            float3 Scene(float2 uv)
            {
                return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0).rgb;
            }

            // Kuwahara 4 ô, bán kính 2: lấy màu trung bình của ô phẳng nhất -> mảng màu mịn nhưng giữ cạnh
            float3 Painted(float2 uv, float2 px)
            {
                float3 best = 0;
                float bestVar = 1e9;
                const int2 corners[4] = { int2(-2, -2), int2(0, -2), int2(-2, 0), int2(0, 0) };
                for (int q = 0; q < 4; q++)
                {
                    float3 sum = 0;
                    float lumSum = 0, lumSq = 0;
                    for (int y = 0; y <= 2; y++)
                    for (int x = 0; x <= 2; x++)
                    {
                        float3 c = Scene(uv + (float2(corners[q]) + float2(x, y)) * px);
                        float l = dot(c / (1.0 + c), float3(0.299, 0.587, 0.114));
                        sum += c;
                        lumSum += l;
                        lumSq += l * l;
                    }
                    float variance = lumSq / 9.0 - (lumSum / 9.0) * (lumSum / 9.0);
                    if (variance < bestVar) { bestVar = variance; best = sum / 9.0; }
                }
                return best;
            }

            float InvDepth(float2 uv)
            {
                return 1.0 / max(LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams), 0.001);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float4 source = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                if (_ToonStrength <= 0.001) return source;

                float depth = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
                float isScene = step(depth, _ProjectionParams.z * 0.98); // 0 = bầu trời
                float scale = max(_ScreenParams.y / 1080.0, 0.5);
                float2 px = scale / _ScreenParams.xy;

                float3 color = source.rgb;
                if (isScene > 0.5)
                {
                    // 1) làm mịn
                    color = lerp(color, Painted(uv, px), _Paint);

                    // 2) phân mảng sáng tối trên độ sáng cảm nhận, giữ nguyên sắc màu
                    // lấy độ sáng trung bình của một vùng: nấc theo mảng lớn, không khuếch đại hạt texture
                    float3 weights = float3(0.2126, 0.7152, 0.0722);
                    float2 wide = px * 5.0;
                    float around = dot(Scene(uv + float2(wide.x, wide.y)) + Scene(uv + float2(-wide.x, wide.y))
                                     + Scene(uv + float2(wide.x, -wide.y)) + Scene(uv - wide), weights) * 0.25;
                    float lum = max(lerp(dot(color, weights), around, 0.75), 1e-4);
                    float p = pow(lum, 1.0 / 2.2) * _Bands;
                    float stepped = (floor(p) + smoothstep(0.5 - _BandSoftness, 0.5 + _BandSoftness, frac(p))) / _Bands;
                    float target = pow(max(stepped, 0.5 / _Bands), 2.2);
                    color *= lerp(1.0, target / lum, _BandStrength);
                    float gray = dot(color, float3(0.2126, 0.7152, 0.0722));
                    color = max(0, lerp(gray.xxx, color, _Saturation));
                }

                // 3) viền nét
                float2 o = px * _LineWidth;
                float center = InvDepth(uv);
                float l = InvDepth(uv - float2(o.x, 0)), r = InvDepth(uv + float2(o.x, 0));
                float d = InvDepth(uv - float2(0, o.y)), u = InvDepth(uv + float2(0, o.y));
                // 1/z tuyến tính theo màn hình trên mặt phẳng -> đạo hàm bậc hai gần 0, không bị viền giả trên mặt đất
                float bend = (abs(l + r - 2.0 * center) + abs(u + d - 2.0 * center)) / max(center, 1e-5);
                float depthEdge = smoothstep(_DepthThreshold, _DepthThreshold * 2.2, bend);

                float3 n = SampleSceneNormals(uv);
                float turn = (1.0 - dot(n, SampleSceneNormals(uv + float2(o.x, o.y))))
                           + (1.0 - dot(n, SampleSceneNormals(uv + float2(-o.x, o.y))));
                float normalEdge = smoothstep(_NormalThreshold, _NormalThreshold * 1.6, turn) * isScene;

                float nearest = 1.0 / max(max(center, max(l, r)), max(d, u));
                float fade = 1.0 - saturate((nearest - _LineFadeStart) / max(_LineFadeEnd - _LineFadeStart, 1.0));
                float edge = saturate(max(depthEdge, normalEdge)) * fade * _LineOpacity;
                color = lerp(color, _LineColor.rgb, edge);

                return float4(lerp(source.rgb, color, saturate(_ToonStrength)), source.a);
            }
            ENDHLSL
        }
    }
}
