Shader "Hidden/Chromaloom/LayerAlphaBounds"
{
    Properties { _MainTex("Input",2D)="white"{} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float2 _InputSize,_OutputSize;
            float _First;
            float4 frag(v2f_img i):SV_Target
            {
                float2 start=floor(i.uv*_OutputSize)*8;
                float4 good=float4(1e8,1e8,-1,-1);
                [loop] for(int y=0;y<8;y++){
                    [loop] for(int x=0;x<8;x++){
                        float2 p=start+float2(x,y);
                        if(any(p>=_InputSize))continue;
                        float4 c=tex2Dlod(_MainTex,float4((p+.5)/_InputSize,0,0));
                        if(_First>0.5){
                            if(c.a<=0)continue;
                            c=float4(p,p+1);
                        }
                        good=float4(min(good.xy,c.xy),max(good.zw,c.zw));
                    }
                }
                return good;
            }
            ENDCG
        }
    }
    Fallback Off
}
