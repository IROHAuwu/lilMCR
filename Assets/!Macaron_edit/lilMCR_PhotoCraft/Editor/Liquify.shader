// PhotoCraft v0.24.6 inverse warp and falloff adapted from crates/algo/src/liquify.rs.
// MIT OR Apache-2.0, ArtCraft Team and the PhotoCraft contributors.
Shader "Hidden/Chromaloom/Liquify"
{
    Properties{
        _Field ("Inverse displacement",2D)="black"{}
        _Source ("Undeformed pixels",2D)="black"{}
        _ShapeMask ("Selection",2D)="white"{}
        _ShapeEnabled ("Use selection",Float)=0
    }
    SubShader {
        Cull Off ZWrite Off ZTest Always
        CGINCLUDE
        #pragma target 3.5
        #include "UnityCG.cginc"
        sampler2D _Field,_Source,_ShapeMask;
        float4 _ShapeRect,_SelRect;
        float _ShapeEnabled;
        float4 _Grid,_ImageSize,_Box,_Brush,_Move;
        float _Rate,_Kind;

        float2 oldField(float2 p)
        {
            // Zero outside the field, rather than dragging a clamped displacement inward.
            float2 grid=p/_Grid.z;
            if(any(grid<-.5)||any(grid>_Grid.xy+.5))return 0;
            return tex2Dlod(_Field,float4(saturate(grid/_Grid.xy),0,0)).rg;
        }

        float4 WriteField(v2f_img i):SV_Target
        {
            float2 p=(_Box.xy+i.uv*_Box.zw)*_Grid.z;
            if(any(p<_SelRect.xy)||any(p>=_SelRect.zw))return float4(0,0,0,1);
            if(_ShapeEnabled>.5){
                float2 maskUv=(p-_ShapeRect.xy)/max(_ShapeRect.zw,float2(1,1));
                if(any(maskUv<0)||any(maskUv>=1)||tex2Dlod(_ShapeMask,float4(maskUv,0,0)).r<.5)return float4(0,0,0,1);
            }
            float2 v=p-_Brush.xy;
            float t2=dot(v,v)/max(1e-6,_Brush.z*_Brush.z);
            float2 current=oldField(p);
            if(t2>=1)return float4(current,0,1);
            float feather=1-t2,dense=1-t2*t2;
            float fall=lerp(feather*feather*feather,dense*dense,_Move.w);
            float k=fall*_Move.z;
            int mode=(int)_Kind;
            if(mode==1)return float4(current*saturate(1-k*(.1+.4*_Rate)*_Brush.w),0,1);
            if(mode==2){
                float2 u=float2(_Grid.z,0),v=float2(0,_Grid.z);
                float2 mean=(oldField(p-u)+oldField(p+u)+oldField(p-v)+oldField(p+v)
                    +oldField(p-u-v)+oldField(p+u-v)+oldField(p-u+v)+oldField(p+u+v))*.125;
                return float4(lerp(current,mean,saturate(k*(.1+.4*_Rate)*_Brush.w)),0,1);
            }
            float2 q=p;
            if(mode==0)q-=k*_Move.xy;
            else if(mode==7)q-=k*float2(-_Move.y,_Move.x);
            else if(mode==3||mode==4){
                // Unity texture coordinates increase up; sample in the opposite direction to motion.
                float angle=k*_Rate*.12*_Brush.w*(mode==3?1:-1),sn,cs;
                sincos(angle,sn,cs);
                q=_Brush.xy+float2(v.x*cs-v.y*sn,v.x*sn+v.y*cs);
            }else{
                float factor=1+k*_Rate*.06*_Brush.w*(mode==5?1:-1);
                q=_Brush.xy+v*factor;
            }
            return float4(q+oldField(q)-p,0,1);
        }

        float4 premult(float2 px)
        {
            float2 halfPixel=float2(.5,.5);
            float4 v=tex2Dlod(_Source,float4(clamp(px,halfPixel,_ImageSize.xy-halfPixel)/_ImageSize.xy,0,0));
            return float4(v.rgb*v.a,v.a);
        }

        float4 ReadResult(v2f_img i):SV_Target
        {
            float2 p=_Box.xy+i.uv*_Box.zw;
            if(_ShapeEnabled>.5){
                float2 maskUv=(p-_ShapeRect.xy)/max(_ShapeRect.zw,float2(1,1));
                if(any(maskUv<0)||any(maskUv>=1)||tex2Dlod(_ShapeMask,float4(maskUv,0,0)).r<.5)
                    return tex2Dlod(_Source,float4(p/_ImageSize.xy,0,0));
            }
            float2 d=oldField(p);
            if(all(abs(d)<.0001))return tex2Dlod(_Source,float4(p/_ImageSize.xy,0,0));
            float2 q=p+d-.5,px=floor(q)+.5,t=frac(q);
            float4 v=lerp(lerp(premult(px),premult(px+float2(1,0)),t.x),
                lerp(premult(px+float2(0,1)),premult(px+1),t.x),t.y);
            return v.a>1e-7?float4(v.rgb/v.a,v.a):0;
        }
        ENDCG

        Pass {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment WriteField
            ENDCG
        }
        Pass {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment ReadResult
            ENDCG
        }
    }
    Fallback Off
}
