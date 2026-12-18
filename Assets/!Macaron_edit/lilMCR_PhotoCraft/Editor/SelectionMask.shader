Shader "Hidden/Chromaloom/SelectionOverlay" {
 Properties { _MainTex("Mask",2D)="black"{} _Tint("Tint",Color)=(0.36,0.8,1,1) }
 SubShader { Cull Off ZWrite Off ZTest Always Blend SrcAlpha OneMinusSrcAlpha
 Pass {
 CGPROGRAM
 #pragma target 3.0
 #pragma vertex vert_img
 #pragma fragment frag
 #include "UnityCG.cginc"
 sampler2D _MainTex;
 float4 _MainTex_TexelSize,_Tint;
 float inside(float2 q){
   return all(q>=0)&&all(q<1)?tex2Dlod(_MainTex,float4(q,0,0)).r:0;
 }
 fixed4 frag(v2f_img i):SV_Target{
   float a=inside(i.uv);
   float2 stepSize=max(_MainTex_TexelSize.xy,abs(ddx(i.uv))+abs(ddy(i.uv)));
   float l=inside(i.uv-float2(stepSize.x,0)), r=inside(i.uv+float2(stepSize.x,0));
   float u=inside(i.uv+float2(0,stepSize.y)), d=inside(i.uv-float2(0,stepSize.y));
   float border=a*(1-min(min(l,r),min(u,d)));
   float tangent=abs(l-r)>=abs(u-d)?i.pos.y:i.pos.x;
   float dash=step(.5,frac(tangent/8));
   return fixed4(dash.xxx,border);
 }
 ENDCG
 }
 }
 Fallback Off
}
