#ifndef CHROMALOOM_LAYER_GRADE_INCLUDED
#define CHROMALOOM_LAYER_GRADE_INCLUDED
 // GPU port of PhotoCraft v0.24.6, crates/compose/src/adjust/tone.rs,
 // levels_q and levels_gamma. MIT, ArtCraft Team and PhotoCraft contributors.
 float3 DisplayLevels(float3 x,float4 levelRange,float middle){
   float3 v=floor(saturate(x)*255+.5)/255;
   float3 u=floor(saturate((v-levelRange.x)/max(levelRange.y-levelRange.x,1e-6))*255+.501)/255;
   float g=max(.01,middle),c=1/g;
   float3 t=pow(u,c);
   if(g>1.00001){
     float a=exp2(g),q=2.2;
     float u1=pow((1-c/q)/(a*(1-1/q)),1/(1-c));
     if(u1>1e-12){
       // Match the original toe's value and slope at u1 without ever forming
       // its enormous coefficient b. lerp(badToe, t, 1) can cancel t to
       // zero in fp32 when evaluating the low branch far above the join.
       float apex=a*u1;
       float amp=apex*(1-c)/(q-c);
       float3 k=saturate(u/u1);
       float3 toe=apex*k-amp*pow(k,q);
       t=float3(u.x<u1?toe.x:t.x,u.y<u1?toe.y:t.y,u.z<u1?toe.z:t.z);
     }
   }
   t=floor(t*255+.5)/255;
   return floor((levelRange.z+t*(levelRange.w-levelRange.z))*255+.5)/255;
 }
 float3 LayerTone(float3 source,float4 tone){
   if(all(tone==float4(0,1,1,1)))return source;
   float3 sAbs=abs(source);
   float3 x=sAbs>0?pow(max(sAbs,1e-12),max(tone.w,1e-4)):0.0.xxx;
   float4 p=x.b>x.g?float4(x.bg,-1,2.0/3):float4(x.gb,0,-1.0/3);
   float4 k=p.x>x.r?float4(p.xyw,x.r):float4(x.r,p.yzx);
   float delta=k.x-min(k.w,k.y);
   float h=abs(k.z+(k.w-k.y)/(6*delta+1e-10))+tone.x;
   float s=saturate(delta/(k.x+1e-10)*tone.y);
   float v=saturate(k.x*tone.z);
   float3 rgb=v*lerp(1.0.xxx,saturate(abs(frac(h+float3(1,2.0/3,1.0/3))*6-3)-1),s);
   return rgb;
 }

 float3 WorkingLevels(float3 source,float4 levelRange,float middle){
   if(middle<=0 || (middle==1 && all(levelRange==float4(0,1,0,1))))return source;
   #ifdef UNITY_COLORSPACE_GAMMA
   return DisplayLevels(source,levelRange,middle);
   #else
   return GammaToLinearSpace(DisplayLevels(LinearToGammaSpace(source),levelRange,middle));
   #endif
 }
 float3 ApplyLayerGrade(float3 source,float4 tone,float4 levelRange,float middle){
   return WorkingLevels(LayerTone(source,tone),levelRange,middle);
 }
#endif
