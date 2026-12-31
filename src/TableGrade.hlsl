sampler2D Scene : register(s0);
float2 Texel : register(c0);

float3 Highlights(float2 uv)
{
    float3 sample = tex2D(Scene, uv).rgb;
    float luminance = dot(sample, float3(.2126, .7152, .0722));
    return sample * saturate((luminance - .65) * 3.25);
}

float4 main(float2 uv : TEXCOORD0) : COLOR0
{
    float4 source = tex2D(Scene, uv);
    float3 glow = Highlights(uv + float2(4.2 * Texel.x, 0))
                + Highlights(uv - float2(4.2 * Texel.x, 0))
                + Highlights(uv + float2(0, 4.2 * Texel.y))
                + Highlights(uv - float2(0, 4.2 * Texel.y));
    glow *= .034;

    float3 rgb = source.rgb / max(source.a, .001);
    float luminance = dot(rgb, float3(.2126, .7152, .0722));
    float shoulder = max(0, luminance - .62);
    float gain = .958 + .17 * luminance - shoulder * shoulder * .74;
    float3 graded = rgb * gain * float3(1.022, .998, .984);
    float alpha = saturate(source.a + dot(glow, float3(.29, .41, .30)));
    return float4(min(alpha, graded * source.a + glow), alpha);
}
