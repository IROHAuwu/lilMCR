// lilMCR layer tone. Uses lilToon's HSVG routine, before the layer's tint and blend.
#ifndef MCR_LAYER_TONE_INCLUDED
#define MCR_LAYER_TONE_INCLUDED
float4 McrApplyLayerTone(float4 sampleColor, float4 hsvg)
{
    UNITY_BRANCH
    if(any(hsvg != float4(0.0, 1.0, 1.0, 1.0)))
        sampleColor.rgb = lilToneCorrection(sampleColor.rgb, hsvg);
    return sampleColor;
}
#endif
