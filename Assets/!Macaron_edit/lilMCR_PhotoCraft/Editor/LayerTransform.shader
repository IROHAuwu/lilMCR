Shader "Hidden/Chromaloom/LayerTransform" {
 Properties { _MainTex("Layer",2D)="white"{} }
 SubShader { Cull Off ZWrite Off ZTest Always
 Pass {
 CGPROGRAM
 #pragma vertex vert_img
 #pragma fragment frag
 #pragma target 3.0
 #include "UnityCG.cginc"
 sampler2D _MainTex;
 float4 _SourceRect,_SourceSize,_DestRect,_Footprint;
 // Rotation: source texel = (dot(_Affine0.xy,p)+_Affine0.z, dot(_Affine1.xy,p)+_Affine1.z), p = destination pixel
 // position; _Affine0.w > 0.5 turns it on. _DestSize = destination size in pixels.
 float4 _Affine0,_Affine1,_DestSize;
 float4 premul(float2 p) {
   p=clamp(p,_SourceRect.xy,_SourceRect.xy+_SourceRect.zw-1);
   float4 c=tex2Dlod(_MainTex,float4((p+.5)*_SourceSize.zw,0,0));   // mip 0: also called inside loops (no derivatives there)
   return float4(c.rgb*c.a,c.a);
 }
 float4 sampleBilinear(float2 pos) {
   float2 base=floor(pos),f=frac(pos);
   float4 a=lerp(premul(base),premul(base+float2(1,0)),f.x);
   float4 b=lerp(premul(base+float2(0,1)),premul(base+1),f.x);
   return lerp(a,b,f.y);
 }
 float4 frag(v2f_img i):SV_Target {
   if(_Affine0.w>.5){
     float2 p=i.uv*_DestSize.xy;
     float2 src=float2(dot(_Affine0.xy,p)+_Affine0.z,dot(_Affine1.xy,p)+_Affine1.z);
     float2 d=min(src-_SourceRect.xy,_SourceRect.xy+_SourceRect.zw-src);
     float cover=saturate(min(d.x,d.y)+.5);   // 1 px antialiased edge
     if(cover<=0)return 0;
     float4 r=sampleBilinear(src-.5)*cover;
     return r.a>1e-7?float4(r.rgb/r.a,r.a):0;
   }
   float2 localUv=(i.uv-_DestRect.xy)/max(_DestRect.zw,float2(1e-6,1e-6));
   if(any(localUv<0)||any(localUv>=1))return 0;
   float2 pos=_SourceRect.xy+localUv*_SourceRect.zw-.5;
   int nx=clamp((int)ceil(_Footprint.x*.5),1,4);
   int ny=clamp((int)ceil(_Footprint.y*.5),1,4);
   float4 c;
   if(nx==1&&ny==1){
     c=sampleBilinear(pos);
   }else{
     c=0;
     [loop] for(int sy=0;sy<ny;sy++){
       float oy=((sy+.5)/ny-.5)*_Footprint.y;
       [loop] for(int sx=0;sx<nx;sx++){
         float ox=((sx+.5)/nx-.5)*_Footprint.x;
         c+=sampleBilinear(pos+float2(ox,oy));
       }
     }
     c/=(float)(nx*ny);
   }
   return c.a>1e-7?float4(c.rgb/c.a,c.a):0;
 }
 ENDCG
 }
 }
 Fallback Off
}