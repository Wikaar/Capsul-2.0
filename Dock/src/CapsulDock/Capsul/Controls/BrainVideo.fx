// Фильтр ролика ядра-мозга: чёрный фон становится прозрачным (прозрачность = самый яркий канал),
// Tint — перекраска в красный при сбое, Whiten — уход в белое при «слушаю», Gain — общая яркость.
// Компилируется при сборке (fxc, ps_2_0) в Capsul.BrainVideo.ps — см. CapsulDock.csproj.
sampler2D input : register(s0);
float Tint : register(c0);
float Gain : register(c1);
float Whiten : register(c2);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 c = tex2D(input, uv);
    float3 rgb = c.rgb;
    float lum = dot(rgb, float3(0.3, 0.59, 0.11));
    rgb = lerp(rgb, saturate(lum * float3(1.6, 0.35, 0.45)), Tint);
    rgb = lerp(rgb, saturate(float3(lum, lum, lum) * 1.7), Whiten);
    rgb = saturate(rgb * Gain);
    float a = max(rgb.r, max(rgb.g, rgb.b));
    float k = saturate((a - 0.03) / 0.05);
    return float4(rgb * k, a * k);
}
