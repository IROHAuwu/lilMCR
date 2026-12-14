Shader "Hidden/Chromaloom/LayerTransform" {
 Properties { _MainTex("Layer",2D)="white"{} }
 SubShader { Cull Off ZWrite Off ZTest Always
 Pass {
 CGPROGRAM
 #pragma vertex vert_img
 #pragma fragment frag
 #include "UnityCG.cginc"
 sampler2D _MainTex;
 float4 _SourceRect,_SourceSize,_ContentRatio;
 float4 premul(float2 p) {
   p=clamp(p,_SourceRect.xy,_SourceRect.xy+_SourceRect.zw-1);
   float4 c=tex2D(_MainTex,(p+.5)*_SourceSize.zw);
   return float4(c.rgb*c.a,c.a);
 }
 float4 frag(v2f_img i):SV_Target {
   if(any(i.uv>=_ContentRatio.xy))return 0;
   float2 pos=_SourceRect.xy+i.uv/_ContentRatio.xy*_SourceRect.zw-.5;
   float2 base=floor(pos),f=frac(pos);
   float4 a=lerp(premul(base),premul(base+float2(1,0)),f.x);
   float4 b=lerp(premul(base+float2(0,1)),premul(base+1),f.x);
   float4 c=lerp(a,b,f.y);
   return c.a>1e-7?float4(c.rgb/c.a,c.a):0;
 }
 ENDCG
 }
 }
 Fallback Off
}