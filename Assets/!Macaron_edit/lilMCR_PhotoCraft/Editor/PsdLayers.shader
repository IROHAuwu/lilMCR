// PhotoCraft v0.24.6 (MIT OR Apache-2.0), copyright ArtCraft Team and PhotoCraft contributors.
// Unity HLSL port of selected RGB/8-bit kernels from:
// https://github.com/storytold/photocraft/blob/v0.24.6/crates/compose/src/psblend.rs
// https://github.com/storytold/photocraft/blob/v0.24.6/crates/compose/src/composite.rs
// https://github.com/storytold/photocraft/blob/v0.24.6/crates/color/src/blend.rs
// RGB display-space, straight alpha, text gamma disabled. The Unity render pass is local.
Shader "Hidden/Chromaloom/PSD" {
 Properties {
   _MainTex("Base",2D)="white"{}
   _Layer("Layer",2D)="white"{}
   _Mask("Mask",2D)="white"{}
   _Ramp("Ramp",2D)="white"{}
   _Fill("Fill",Float)=1
   _GroupMix("Pass Through Group Mix",Float)=0
   _LayerTone("Layer tone",Vector)=(0,1,1,1)
   _ToneOnly("Bake tone only",Float)=0
   _TransparencyShapes("Transparency Shapes Layer",Float)=1
   _DocumentPixels("PSD canvas dimensions",Vector)=(0,0,0,0)
 }
 SubShader { Cull Off ZWrite Off ZTest Always
 Pass {
 CGPROGRAM
 #pragma target 3.5
 #pragma vertex vert_img
 #pragma fragment frag
 #include "UnityCG.cginc"
 sampler2D _MainTex,_Layer,_Mask,_Ramp;
 float4 _MainTex_TexelSize,_Box,_MaskBox,_DocumentPixels;
 float3 _HSL; float4 _LayerTone,_Range; float _ToneOnly,_Mid;
 float _Outside,_Opacity,_Fill,_Blend,_Clip,_Adjustment,_TransparencyShapes,_GroupMix;

 static const float Edge=1e-4;
 float lum(float3 c){return dot(c,float3(.3,.59,.11));}
 float lo(float3 c){return min(c.r,min(c.g,c.b));}
 float hi(float3 c){return max(c.r,max(c.g,c.b));}
 float3 setlum(float3 c,float l){
    c+=l-lum(c);
    float low=lo(c),high=hi(c);
    if(low<0)c=l>0?l+(c-l)*l/(l-low):l.xxx;
    if(high>1)c=l<1?l+(c-l)*(1-l)/(high-l):l.xxx;
    return c;
 }
 float3 setsat(float3 c,float s){float low=lo(c),d=hi(c)-low;return d>0?(c-low)*(s/d):0;}

 float3 burn(float3 b,float3 a){
    float3 v=lerp(1-min((1-b)/max(a,1e-20),1),0,step(a,0));
    return lerp(v,1,step(1-Edge,b));
 }
 float3 dodge(float3 b,float3 a){
    float3 v=lerp(min(b/max(1-a,1e-20),1),1,step(1,a));
    return lerp(v,0,step(b,Edge));
 }
 float3 vivid(float3 b,float3 a){
    // Vivid Light: source black/white wins; the backdrop epsilon is only
    // used by Burn/Dodge/Hard Mix, not this pair of vivid curves.
    float3 low=1-min((1-b)/max(2*a,1e-20),1);
    low=lerp(low,0,step(a,0));
    float3 high=min(b/max(2*(1-a),1e-20),1);
    high=lerp(high,1,step(1,a));
    return lerp(high,low,step(a,.5));
 }
 float3 hardmix(float3 b,float3 a){
    // Hard Mix uses generic Vivid Light: backdrop black/white wins the ties.
    float3 low=burn(b,2*a);
    float3 high=dodge(b,2*a-1);
    return step(.5-1e-6,lerp(high,low,step(a,.5)));
 }
 float3 blendRGB(float3 b,float3 a,int k){
    if(k==1)return min(b,a);
    if(k==2)return b*a;
    if(k==3)return burn(b,a);
    if(k==4)return max(b+a-1,0);
    if(k==5)return max(b,a);
    if(k==6)return b+a-b*a;
    if(k==7)return dodge(b,a);
    if(k==8)return min(b+a,1);
    if(k==9||k==11)return lerp(2*b*a,1-2*(1-b)*(1-a),step(.5,k==9?b:a));
    if(k==10){
        float3 d=lerp(((16*b-12)*b+4)*b,sqrt(max(b,0)),step(.25,b));
        return lerp(2*b*(1-a)+d*(2*a-1),2*b*a+b*b*(1-2*a),step(a,.5));
    }
    if(k==12)return vivid(b,a);
    if(k==13)return saturate(b+a*2-1);
    if(k==14)return lerp(max(b,a*2-1),min(b,a*2),step(a,.5));
    if(k==15)return hardmix(b,a);
    if(k==16)return abs(b-a);
    if(k==17)return b+a-2*b*a;
    if(k==18)return max(b-a,0);
    if(k==19)return lerp(min(b/max(a,1e-20),1),1-step(b,0),step(a,0));
    if(k==20)return setlum(setsat(a,hi(b)-lo(b)),lum(b));
    if(k==21)return setlum(setsat(b,hi(a)-lo(a)),lum(b));
    if(k==22)return setlum(a,lum(b));
    if(k==23)return setlum(b,lum(a));
    if(k==26)return lum(a)<lum(b)?a:b;
    if(k==27)return lum(a)>lum(b)?a:b;
    return a;
 }
 bool specialFill(int k){
    return k==3||k==4||k==7||k==8||k==12||k==13||k==15||k==16;
 }
 float3 blendWithFill(float3 b,float3 a,int k,float fill){
    if(k==15)return fill>=1.0-1e-6?hardmix(b,a):saturate((b-fill*(1-a))/max(1-fill,1e-6));
    float neutral=k==3||k==4?1:k==12||k==13?.5:0;
    return blendRGB(b,lerp(neutral.xxx,a,fill),k);
 }
 float dissolveNoise(float2 uv){
    float2 sz=_DocumentPixels.x>0&&_DocumentPixels.y>0?_DocumentPixels.xy:_MainTex_TexelSize.zw;
    uint2 xy=(uint2)clamp(floor(float2(uv.x,1-uv.y)*sz),0,sz-1);
    uint h=xy.x*0x8da6b343u ^ xy.y*0xd8163841u ^ 0x9e3779b9u;
    h^=h>>15;h*=0x2c1b3c6du;h^=h>>12;
    return (h&0xffffu)*(1.0/65536.0);
 }
 float3 toDisplay(float3 x){
    return lerp(12.92*x,1.055*pow(max(x,0),1.0/2.4)-0.055,step(.0031308,x));
 }
 float3 fromDisplay(float3 x){
    return lerp(x/12.92,pow(max((x+.055)/1.055,0),2.4),step(.04045,x));
 }

 // Existing Photo Craft gradient/HSL adjustment behavior is kept.
 float3 adjust(float3 c){
    float m=lo(c),M=hi(c),v=M-m,l=(M+m)*.5;
    float h=(M==c.r?(c.g-c.b):M==c.g?(c.b-c.r)+2*v:(c.r-c.g)+4*v)/max(.00001,6*v);
    float s=v/max(.00001,1-abs(2*l-1));
    s=saturate(s*(1+_HSL.y));
    float3 rgb=saturate(abs(frac(h+_HSL.x+float3(0,2.0/3,1.0/3))*6-3)-1);
    return lerp(l+(rgb-.5)*s*(1-abs(2*l-1)),step(0,_HSL.z),abs(_HSL.z));
 }
 #include "LayerGrade.cginc"
 float4 frag(v2f_img i):SV_Target{
    float2 uv=i.uv,q=(uv-_Box.xy)/max(_Box.zw,1e-6);
    float4 b=tex2D(_MainTex,uv);
    if(_ToneOnly>0)return float4(ApplyLayerGrade(b.rgb,_LayerTone,_Range,_Mid),b.a);
    if(any(q<0)||any(q>1))return b;
    float2 p=(uv-_MaskBox.xy)/max(_MaskBox.zw,1e-6);
    float mask=all(p>=0)&&all(p<=1)?tex2Dlod(_Mask,float4(p,0,0)).r:_Outside;
    float4 a=tex2Dlod(_Layer,float4(q,0,0));
    if(_Adjustment>0&&b.a<=0)return b;
    if(_Adjustment==3)a.rgb=ApplyLayerGrade(b.rgb,_LayerTone,_Range,_Mid);
    else a.rgb=ApplyLayerGrade(a.rgb,_LayerTone,_Range,_Mid);
    // Pass-through group: its result already includes this backdrop. Applying
    // it as ordinary source-over would redraw the backdrop and change alpha.
    if(_GroupMix>0){
        float weight=saturate(_Opacity*_Fill*mask);
        if(weight<=0)return b;
        if(weight>=1)return a;
        float alpha=lerp(b.a,a.a,weight);
        if(alpha<=0)return 0;
        #ifndef UNITY_COLORSPACE_GAMMA
        float3 rgb=lerp(toDisplay(b.rgb)*b.a,toDisplay(a.rgb)*a.a,weight)/alpha;
        return float4(fromDisplay(rgb),alpha);
        #else
        return float4(lerp(b.rgb*b.a,a.rgb*a.a,weight)/alpha,alpha);
        #endif
    }
    float over=a.a*_Opacity*mask;
    if(over<=0)return b;

    int mode=(int)_Blend;
    float fill=saturate(_Fill);
    bool isSpecial=specialFill(mode);
    // Ordinary pixel layers: source alpha is coverage. With Transparency
    // Shapes Layer off the special modes instead take alpha into Fill.
    if(isSpecial&&_TransparencyShapes<.5&&_Clip<=0&&_Adjustment<=0){
        fill*=a.a;
        over=_Opacity*mask;
    }
    bool perBlendFill=isSpecial&&fill<1;
    float alone=over*fill;
    if(!perBlendFill)over=alone;
    if(fill<=0)return b;
    if(mode==25){
        if(dissolveNoise(uv)>=over)return b;
        over=alone=1;
        mode=0;
    }

    #ifndef UNITY_COLORSPACE_GAMMA
    b.rgb=toDisplay(b.rgb);a.rgb=toDisplay(a.rgb);
    #endif
    if(_Adjustment==1)a.rgb=tex2Dlod(_Ramp,float4(lum(b.rgb),.5,0,0)).rgb;
    if(_Adjustment==2)a.rgb=adjust(b.rgb);
    float3 color=perBlendFill?blendWithFill(b.rgb,a.rgb,mode,fill):blendRGB(b.rgb,a.rgb,mode);
    if(_Clip>0||_Adjustment>0){
        b.rgb=b.rgb*(1-over)+color*over;
    }else{
        // W3C/PDF straight-alpha composite. Fill is coverage over transparency
        // even when it adjusts the blend curve over an existing backdrop.
        float alpha=b.a+(1-b.a)*alone;
        if(alpha<=0)return 0;
        b.rgb=(b.rgb*(b.a*(1-over))+color*(b.a*over)+a.rgb*((1-b.a)*alone))/alpha;
        b.a=alpha;
    }
    #ifndef UNITY_COLORSPACE_GAMMA
    b.rgb=fromDisplay(b.rgb);
    #endif
    return b;
 }
 ENDCG
 }
 }
 Fallback Off
}