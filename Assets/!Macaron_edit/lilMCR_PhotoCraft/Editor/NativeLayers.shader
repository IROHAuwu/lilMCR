Shader "Hidden/Chromaloom/Composite" {
 Properties { _MainTex("Input",2D)="white"{} _Mask("Mask",2D)="white"{} _Overlay("Overlay",2D)="white"{} }
 SubShader { Cull Off ZWrite Off ZTest Always
 Pass {
 CGPROGRAM
 #pragma target 3.0
 #pragma vertex vert_img
 #pragma fragment frag
 #include "UnityCG.cginc"
 sampler2D _MainTex,_Mask,_Overlay,_ShapeMask;
 float _ShapeEnabled;
 float4 _ShapeRect;
 float ShapeGate(float2 p){return all(p>=0)&&all(p<1)?step(.5,tex2Dlod(_ShapeMask,float4(p,0,0)).r):0;}
 float4 _Tone,_Tint,_Bounds,_OriginalTone;
 float4 _Region,_Range,_OriginalRange,_PixelRect,_LayerOffset;
 float _Mid,_OriginalMid,_OriginalOpacity,_StrokeFlow,_StrokeOpacity,_StrokeBlend;
 float3 _TipProfile;
 float4 _StrokeEndpoints,_StrokeTile,_BrushPixels;
 #include "LayerGrade.cginc"
 float _Amount,_Mode;
 float4 frag(v2f_img i):SV_Target {
   float2 uv=i.uv;
   float4 c=tex2D(_MainTex,uv);
      if(_Mode==4){
     float4 b=tex2Dlod(_Overlay,float4(uv,0,0));
     b.rgb=ApplyLayerGrade(ApplyLayerGrade(b.rgb,_OriginalTone,_OriginalRange,_OriginalMid),_Tone,_Range,_Mid);
     b.a*=_OriginalOpacity;
     return lerp(c,b,saturate(_Amount));
   }
   // PhotoCraft v0.24.6 paint/src/lib.rs TipProfile / soft_exp and
   // paint/src/render.rs DabValues::tile; use continuous segments in Unity.
   if(_Mode>=10){
     if(_Mode==10)return ShapeGate(_ShapeRect.xy+uv*_ShapeRect.zw)>.5?c:0;
     float2 q=(uv-_PixelRect.xy)/max(_PixelRect.zw,1e-6);
     return all(q>=0)&&all(q<1)&&ShapeGate(_ShapeRect.xy+q*_ShapeRect.zw)>.5?0:c;
   }
   if(_Mode>=7){
     if(_Mode<7.5){
       float2 p=_StrokeTile.xy+uv*_StrokeTile.zw;
       if(any(p<_BrushPixels.xy)||any(p>=_BrushPixels.zw))return c;
       if(_ShapeEnabled>.5&&ShapeGate((p-_ShapeRect.xy)/max(_ShapeRect.zw,1e-6))<.5)return c;
       float2 v=_StrokeEndpoints.zw-_StrokeEndpoints.xy,q=p-_StrokeEndpoints.xy;
       float d=length(q-v*saturate(dot(q,v)/max(dot(v,v),1e-10)));
       if(d>=_TipProfile.z)return c;
       float x=max(0,d-_TipProfile.x)/max(_TipProfile.y,1e-6);
       float f=saturate(1-x*x/64);
       f*=f;f*=f;f*=f;f*=f;f*=f;f*=f;
       // Work in coverage normalized to opacity=1. Apply actual opacity once
       // to the immutable pre-stroke tile; overlaps cannot exceed the ceiling.
       float cov=c.r+f*_StrokeFlow*(1-c.r);
       return float4(cov,cov,cov,1);
     }
     float a=tex2Dlod(_Overlay,float4(uv,0,0)).r*_StrokeOpacity;
     if(a<=0)return c;
     if(_Mode>8.5)return float4(c.rgb,c.a*(1-a));
     float alpha=a+c.a*(1-a);
     float3 tint=_Tint.rgb;
     if(abs(_StrokeBlend-1.0)<0.5)tint=lerp(tint,c.rgb*tint,c.a);
     if(abs(_StrokeBlend-2.0)<0.5)tint=lerp(tint,1-(1-c.rgb)*(1-tint),c.a);
     return float4((tint*a+c.rgb*c.a*(1-a))/max(alpha,1e-7),alpha);
   }
   if(_Mode>=5){
     float2 p=(uv-_PixelRect.xy)/max(_PixelRect.zw,1e-6);
     if(any(p<0)||any(p>=1))return c;
     if(_Mode>=6)return float4(0,0,0,0);
     return tex2Dlod(_Overlay,float4(p,0,0));
   }
   float2 layerUV=_Mode>0.5?uv-_LayerOffset.xy:uv;
   if(_Mode>0.5&&(any(layerUV<0)||any(layerUV>=1)))return c;
   float2 q=(layerUV-_Bounds.xy)/max(_Bounds.zw,1e-6);
   float w=_Amount*tex2Dlod(_Mask,float4(q,0,0)).r*(all(q>=0)&&all(q<=1));
   w*=all(layerUV>=_Region.xy)&&all(layerUV<=_Region.zw);
   if(_Mode<-.5){
      // Legacy standalone Levels layers keep their serialized pipeline order.
      float3 l=WorkingLevels(c.rgb,_Range,_Mid);
      return float4(lerp(c.rgb,LayerTone(l,_Tone),w),c.a);
   }
   if(_Mode>0.5){
     float4 b=tex2Dlod(_Overlay,float4(layerUV,0,0));
     b.rgb=ApplyLayerGrade(b.rgb,_Tone,_Range,_Mid);
     float a=b.a*w;
     float alpha=a+c.a*(1-a);
     return float4((b.rgb*a+c.rgb*c.a*(1-a))/max(alpha,1e-7),alpha);
   }
   return float4(lerp(c.rgb,ApplyLayerGrade(c.rgb,_Tone,_Range,_Mid)*_Tint.rgb,w),c.a*_Tint.a);
 }
 ENDCG
 }
 }
 Fallback Off
}