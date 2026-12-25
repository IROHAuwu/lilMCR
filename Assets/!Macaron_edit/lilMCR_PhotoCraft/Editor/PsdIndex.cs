using static Chromaloom.PhotoCraftText;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Object=UnityEngine.Object;
namespace Chromaloom {
internal sealed partial class PsdIndex {
    internal sealed class Plane { public int id,len;public long pos; }
    internal sealed class Row {
        public string name,original,mode;
        public int x,y,w,h,mx,my,mw,mh,section,flags,opacity,maskFill,modeOffset=-1,sectionOffset=-1,hueOffset=-1,fill=255;
        public bool hidden,clip,edited,special;
        public bool hasUserMask,maskEdited,vectorMask,transparencyShapes=true;
        public int maskHeaderSize,pixelRevision,outlineRevision;
        public byte maskFlags;
        public UserMask userMask;
        public Vector3 hsl; public Vector4 tone=Channel.Neutral; public PhotoLevels layerLevels; public int gradeOffset=-1; public bool grade=>gradeOffset>=0; public bool gradeEditable=>raster||grade;
        public List<Vector4> stops;
        public bool reverse;
        public int stopOffset;
        public int lockOffset=-1;
        public bool lockChanged;
        public void RefreshRamp(){
            var colors=new Color[256];int count=stops.Count;
            for(int i=0;i<256;i++){
                float x=i/255f;int j=0;while(j<count-1&&x>stops[j].w)j++;
                var b=stops[j];var v=stops[Math.Max(0,j-1)];var c=Vector4.Lerp(v,b,Mathf.InverseLerp(v.w,b.w,x));
                colors[reverse?255-i:i]=new Color(c.x,c.y,c.z,1);
            }
            if(!ramp)ramp=Tex(256,1,TextureFormat.RGBA32,true);ramp.SetPixels(colors);ramp.Apply();
        }
        public byte[] extra;
        public int beforeName,afterName,uni=-1,endUni;
        public readonly List<Plane> planes=new List<Plane>();
        public readonly List<Row> children=new List<Row>();
        public Row end,parent;
        public Texture2D pixels,mask,ramp;
        public RenderTexture paint;
        public Texture Image=>paint?(Texture)paint:pixels;
        public bool folder=>section==1||section==2;
        public bool Closed=>section==2;
        public bool raster=>!folder&&!special&&!grade&&hueOffset<0&&!ramp&&w>0&&h>0;
        public bool locked= false;
        public long size=>planes.FirstOrDefault(p=>p.id==-1)?.len??0;
        public void Release(){
            foreach(var t in new Texture[]{pixels,mask,ramp,paint})if(t)Object.DestroyImmediate(t);
        }
    }
    internal readonly List<Row> rows=new List<Row>(),roots=new List<Row>();
    internal Row active;
    internal bool dirty;
    readonly HashSet<Row> warnedVectorMasks=new HashSet<Row>();
    readonly string path;
    readonly DateTime stamp;
    internal readonly int width,height;
    long prefix,tail,sectionEnd;
    internal static readonly string[] Modes={"norm","dark","mul ","idiv","lbrn","lite","scrn","div ","lddg","over","sLit","hLit","vLit","lLit","pLit","hMix","diff","smud","fsub","fdiv","hue ","sat ","colr","lum ","pass","diss","dkCl","lgCl"};
    private static liltoon_MCR.ML.Language labelsLanguage;
    private static string[] labels, layerLabels;
    private static void RefreshLabels()
    {
        var language=liltoon_MCR.ML.Current;
        if(labels!=null&&labelsLanguage==language)return;
        labels=new[]{L("正常","通常"),L("變暗","比較（暗）"),L("色彩增值","乗算"),L("加深顏色","焼き込みカラー"),L("線性加深","焼き込み（リニア）"),L("變亮","比較（明）"),L("濾色","スクリーン"),L("加亮顏色","覆い焼きカラー"),L("線性加亮","覆い焼き（リニア）"),L("覆蓋","オーバーレイ"),L("柔光","ソフトライト"),L("實光","ハードライト"),L("強烈光源","ビビッドライト"),L("線性光源","リニアライト"),L("小光源","ピンライト"),L("實色疊印","ハードミックス"),L("差異化","差の絶対値"),L("排除","除外"),L("減去","減算"),L("除以","除算"),L("色相","色相"),L("飽和度","彩度"),L("顏色","カラー"),L("明度","明度"),L("穿透","通過"),L("溶解","ディザ合成"),L("較暗顏色","カラー比較（暗）"),L("較亮顏色","カラー比較（明）")};
        layerLabels=labels.Where((_,j)=>j!=24).ToArray();
        labelsLanguage=language;
    }
    internal static string[] Labels { get { RefreshLabels(); return labels; } }
    internal static string[] LayerLabels { get { RefreshLabels(); return layerLabels; } }
    static int U(BinaryReader r)=>r.ReadByte()*256+r.ReadByte();
    static int I(BinaryReader r)=>(U(r)<<16)|U(r);
    static string Key(BinaryReader r)=>Encoding.ASCII.GetString(r.ReadBytes(4));
    static void Skip(BinaryReader r,long n){
        if(n<0||n>r.BaseStream.Length-r.BaseStream.Position)throw new InvalidDataException(L("PSD 區段超出範圍","PSDのデータ範囲が不正です。"));
        r.BaseStream.Position+=n;
    }
    static void Valid(int w,int h){if(w<1||h<1||w>SystemInfo.maxTextureSize||h>SystemInfo.maxTextureSize||(long)w*h>67108864)throw new InvalidDataException(L("像素範圍不支援","画像サイズが対応範囲外です。"));}
    public PsdIndex(string file){
        path=file;stamp=File.GetLastWriteTimeUtc(path);
        using(var r=new BinaryReader(File.OpenRead(file))){
            var s=r.BaseStream;
            if(Key(r)!="8BPS"||U(r)!=1)throw new InvalidDataException(L("需要 PSD v1","PSD v1が必要です。"));
            Skip(r,6);int channels=U(r);height=I(r);width=I(r);Valid(width,height);
            if(U(r)!=8||U(r)!=3||channels<3||channels>4)throw new InvalidDataException(L("需要 8-bit RGB / RGBA PSD","8ビットのRGB・RGBA形式のPSDが必要です。"));
            Skip(r,I(r));Skip(r,I(r));prefix=s.Position;
            int outer=I(r);sectionEnd=s.Position+outer;
            if(outer<=0||sectionEnd>s.Length)throw new InvalidDataException(L("沒有圖層資料","レイヤー情報がありません。"));
            int info=I(r);tail=s.Position+info;
            if(info<=0||tail>sectionEnd)throw new InvalidDataException(L("沒有可編輯圖層","編集できるレイヤーがありません。"));
            int count=Math.Abs((int)(short)U(r));
            long total=0;
            for(int a=0;a<count;a++){
                var row=new Row();
                row.y=I(r);row.x=I(r);row.h=I(r)-row.y;row.w=I(r)-row.x;
                int n=U(r);
                for(int i=0;i<n;i++){
                    int id=(short)U(r),len=I(r);if(len<0)throw new InvalidDataException();
                    row.planes.Add(new Plane{id=id,len=len,pos=total});total+=len;
                }
                if(Key(r)!="8BIM")throw new InvalidDataException();
                row.mode=Key(r);row.opacity=r.ReadByte();row.clip=r.ReadByte()!=0;row.flags=r.ReadByte();row.hidden=(row.flags&2)!=0;Skip(r,1);
                int length=I(r);if(length<0||length>67108864||length+s.Position>tail)throw new InvalidDataException();
                row.extra=r.ReadBytes(length);Parse(row);rows.Add(row);
            }
            if(s.Position+total>tail)throw new InvalidDataException(L("PSD 通道資料不足","PSDのチャンネルデータが不足しています。"));
            foreach(var row in rows)foreach(var p in row.planes)p.pos+=s.Position;
            rows.Reverse();Row parent=null;
            foreach(var a in rows){
                if(a.section==3){if(parent==null)throw new InvalidDataException(L("群組界線錯誤","グループの境界が不正です。"));parent.end=a;parent=parent.parent;continue;}
                a.parent=parent;(parent==null?roots:parent.children).Add(a);
                if(a.folder)parent=a;
            }
            if(parent!=null)throw new InvalidDataException(L("群組未結束","グループの終端がありません。"));
        }
    }
    static void Parse(Row a){
        using(var r=new BinaryReader(new MemoryStream(a.extra))){
            var s=r.BaseStream;
            int ml=I(r);
            if(ml<0||ml>s.Length-4)throw new InvalidDataException("PSD layer mask size");
            a.maskHeaderSize=ml;a.hasUserMask=ml>=18;
            if(a.hasUserMask){
                a.my=I(r);a.mx=I(r);a.mh=I(r)-a.my;a.mw=I(r)-a.mx;a.maskFill=r.ReadByte();
                int f=r.ReadByte();a.maskFlags=(byte)f;
                if((f&1)!=0){a.mx+=a.x;a.my+=a.y;}
            }
            s.Position=4+ml;Skip(r,I(r));a.beforeName=(int)s.Position;
            int n=r.ReadByte();a.name=Encoding.ASCII.GetString(r.ReadBytes(n));Skip(r,(4-(n+1)%4)%4);a.afterName=(int)s.Position;
            while(s.Position+12<=s.Length){
                Key(r);string k=Key(r);int l=I(r),pos=(int)s.Position;
                if(l<0||l>s.Length-pos)break;
                if(k=="luni"&&l>=4){
                    a.uni=pos-12;a.endUni=Math.Min((int)s.Length,pos+l+(l&1));
                    int chars=I(r);if(chars>0&&chars<=(l-4)/2)a.name=Encoding.BigEndianUnicode.GetString(r.ReadBytes(chars*2)).TrimEnd('\0');
                }else if((k=="lsct"||k=="lsdk")&&l>=4){
                    a.sectionOffset=pos;a.section=I(r);
                    if(l>=12){Key(r);a.modeOffset=pos+8;a.mode=Key(r);}
                }else if(k=="hue2"&&l>=16){
                    Skip(r,10);a.hueOffset=pos+10;a.hsl=new Vector3((short)U(r),(short)U(r),(short)U(r));
                }else if(k=="grdm"){
                    long endPos=pos+l;
                    if(l>=10){
                        int version=U(r);bool reverse=r.ReadByte()!=0;int pad=version==3?5:1;
                        if(s.Position+pad+4<=endPos){
                            Skip(r,pad);
                            int nameChars=I(r);
                            if(nameChars>=0&&2L*nameChars+2<=endPos-s.Position){
                                Skip(r,2L*nameChars);
                                int count=U(r);
                                if(count>=1&&count<=4096&&20L*count<=endPos-s.Position){
                                    var stops=new List<Vector4>(count);
                                    bool ok=true;
                                    for(int i=0;i<count;i++){
                                        float x=I(r)/4096f;Skip(r,4);int colorModel=U(r);
                                        if(colorModel!=0){ok=false;break;}
                                        stops.Add(new Vector4(U(r)/65535f,U(r)/65535f,U(r)/65535f,x));Skip(r,4);
                                    }
                                    if(ok){a.stops=stops;a.stopOffset=(int)s.Position-20*count;a.reverse=reverse;a.RefreshRamp();}
                                    else a.special=true;
                                }else a.special=true;
                            }else a.special=true;
                        }else a.special=true;
                    }else a.special=true;
                }else if(k=="mCGr"&&l>=40){
                    if(I(r)==1){
                        a.gradeOffset=pos;
                        a.tone=new Vector4(I(r),I(r),I(r),I(r))*.000001f;
                        var range=new Vector4(I(r),I(r),I(r),I(r))*.000001f;
                        a.layerLevels=new PhotoLevels(range,I(r)*.000001f);
                    }
                }else if(k=="iOpa"&&l>0)a.fill=r.ReadByte();
                else if(k=="tsly"&&l>0)a.transparencyShapes=r.ReadByte()!=0;
                else if(k=="vmsk"||k=="vsms")a.vectorMask=true;
                else if(k=="lspf"&&l>=4){a.lockOffset=pos;a.locked=(I(r)&2)!=0;}
                else if(" TySh SoLd SoLE PlLd SoCo GdFl PtFl curv levl blnc brst brit vibr selc CgEd nvrt post thrs mixr phfl expA blwh clrL ".Contains(" "+k+" "))a.special=true;
                s.Position=pos+l+(l&1);
            }
            a.original=a.name;
        }
    }
    static Texture2D Tex(int w,int h,TextureFormat format,bool linear)=>new Texture2D(w,h,format,false,linear){hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp};
    void Check(){if(File.GetLastWriteTimeUtc(path)!=stamp)throw new IOException(L("來源 PSD 已變更，請重新載入。","元のPSDが変更されました。再読み込みしてください。"));}
    byte[] Decode(Plane plane,int w,int h){
        Valid(w,h);Check();
        using(var r=new BinaryReader(File.OpenRead(path)))return Decode(r,plane,w,h);
    }
    static byte[] Decode(BinaryReader r,Plane plane,int w,int h,byte[] reuse=null){
        var s=r.BaseStream;s.Position=plane.pos;
        long channelEnd=checked(plane.pos+plane.len);
        if(plane.len<2||channelEnd>s.Length)throw new InvalidDataException("PSD channel size");
        int zip=U(r);
        if(zip==2||zip==3)return DecodeZip8(r,channelEnd,w,h,zip==3,reuse);
        if(zip>1)throw new InvalidDataException("PSD compression");
        var data=reuse??new byte[checked(w*h)];
        if((zip==0&&(long)w*h>channelEnd-s.Position)||(zip==1&&2L*h>channelEnd-s.Position))
            throw new InvalidDataException("PSD channel data size");
        var lengths=new int[h];if(zip==1)for(int y=0;y<h;y++)lengths[y]=U(r);
        for(int y=0;y<h;y++){
            int start=(h-1-y)*w;
            if(zip==0){ReadExact(s,data,start,w);continue;}
            long end=s.Position+lengths[y];int j=start;
            if(end>channelEnd)throw new InvalidDataException("PSD RLE row size");
            while(s.Position<end){
                int v=r.ReadSByte();if(v==-128)continue;
                int n=1+Math.Abs(v);if(j+n>start+w)throw new InvalidDataException();
                if(v<0){
                    if(s.Position>=end)throw new InvalidDataException("PSD RLE run");
                    byte b=r.ReadByte();for(int m=0;m<n;m++)data[j+m]=b;
                }else{
                    if(n>end-s.Position)throw new InvalidDataException("PSD RLE literal");
                    ReadExact(s,data,j,n);
                }
                j+=n;
            }
            if(s.Position!=end||j!=start+w)throw new InvalidDataException("PSD RLE");
        }
        if(s.Position>channelEnd)throw new InvalidDataException();
        return data;
    }
    Vector4 Bounds(int x,int y,int w,int h)=>new Vector4((float)x/width,1f-(float)(y+h)/height,(float)w/width,(float)h/height);
    public Texture2D Mask(int index,out Vector4 bounds){
        var a=rows[index];bounds=Bounds(a.x,a.y,a.w,a.h);
        byte[] data;
        if(a.paint){
            var rgba=Readback(a.paint);data=new byte[a.w*a.h];
            for(int i=0;i<data.Length;i++)data[i]=rgba[i*4+3];
        }else{
            var plane=a.planes.FirstOrDefault(p=>p.id==-1);
            if(plane!=null)data=Decode(plane,a.w,a.h);
            else{data=new byte[a.w*a.h];for(int i=0;i<data.Length;i++)data[i]=255;}
        }
        var t=Tex(a.w,a.h,TextureFormat.R8,true);t.LoadRawTextureData(data);t.Apply(false,true);return t;
    }
    static bool HasCachedPixels(Row a)=>a.special&&a.w>0&&a.h>0&&
        a.planes.Any(x=>x.id==0&&x.len>2)&&a.planes.Any(x=>x.id==1&&x.len>2)&&a.planes.Any(x=>x.id==2&&x.len>2);
    internal void Load(Row a){
        if(a.Image||!a.raster&&!HasCachedPixels(a))return;
        Valid(a.w,a.h);Check();var bytes=new byte[a.w*a.h*4];
        byte[] planeBuffer=null;
        using(var r=new BinaryReader(File.OpenRead(path))){
            for(int k=0;k<4;k++){
                var p=a.planes.FirstOrDefault(x=>x.id==(k==3?-1:k));
                var data=p==null?null:Decode(r,p,a.w,a.h,planeBuffer);
                if(data!=null)planeBuffer=data;
                for(int i=0;i<a.w*a.h;i++)bytes[4*i+k]=data==null?(byte)(k==3?255:0):data[i];
            }
        }
        a.pixels=Tex(a.w,a.h,TextureFormat.RGBA32,false);a.pixels.LoadRawTextureData(bytes);a.pixels.Apply(false,true);
    }

    static void W(BinaryWriter b,int i){b.Write((byte)(i>>8));b.Write((byte)i);}
    static void D(BinaryWriter b,int i){W(b,i>>16);W(b,i);}
    static void K(BinaryWriter b,string k)=>b.Write(Encoding.ASCII.GetBytes(k));
    static void Patch(BinaryWriter b,long pos){
        long size=b.BaseStream.Position-pos-4;
        if(size<0||size>int.MaxValue)throw new IOException(L("PSD 檔案超過 2GB 上限，無法以 PSD v1 儲存。","PSDファイルが2GBの上限を超えているため、PSD v1形式で保存できません。"));
        long end=b.BaseStream.Position;b.BaseStream.Position=pos;D(b,(int)size);b.BaseStream.Position=end;
    }
    static void Extra(BinaryWriter b,Row a){
        var data=(byte[])a.extra.Clone();
        using(var x=new BinaryWriter(new MemoryStream(data))){
            // A grown pixel rectangle can move its origin while a relative pixel
            // mask stays fixed in document coordinates. Update only that header.
            if(!a.maskEdited&&a.hasUserMask&&(a.maskFlags&1)!=0){
                x.BaseStream.Position=4;
                D(x,a.my-a.y);D(x,a.mx-a.x);
                D(x,a.my+a.mh-a.y);D(x,a.mx+a.mw-a.x);
            }
            if(a.grade){
                x.BaseStream.Position=a.gradeOffset;
                D(x,1);for(int i=0;i<4;i++)D(x,Mathf.RoundToInt(a.tone[i]*1000000));
                var range=a.layerLevels.Range;
                for(int i=0;i<4;i++)D(x,Mathf.RoundToInt(range[i]*1000000));
                D(x,Mathf.RoundToInt(a.layerLevels.Gamma*1000000));
            }
            if(a.stops!=null){
                for(int i=0;i<a.stops.Count;i++){
                    var v=a.stops[i];x.BaseStream.Position=a.stopOffset+20*i+10;
                    W(x,Mathf.RoundToInt(v.x*65535));W(x,Mathf.RoundToInt(v.y*65535));W(x,Mathf.RoundToInt(v.z*65535));
                }
            }
            if(a.lockOffset>=0&&a.lockChanged){int j=a.lockOffset+3;data[j]=(byte)((data[j]&~2)|(a.locked?2:0));}
            if(a.sectionOffset>=0){x.BaseStream.Position=a.sectionOffset;D(x,a.section);}
            if(a.modeOffset>=0){x.BaseStream.Position=a.modeOffset;K(x,a.mode);}
            if(a.hueOffset>=0){x.BaseStream.Position=a.hueOffset;W(x,(int)a.hsl.x);W(x,(int)a.hsl.y);W(x,(int)a.hsl.z);}
        }
        int uni=a.uni,endUni=a.endUni;
        if(a.folder&&a.mode=="pass"&&a.modeOffset<0&&a.sectionOffset>=4&&a.sectionOffset+4<=data.Length){
            int curLen=(data[a.sectionOffset-4]<<24)|(data[a.sectionOffset-3]<<16)|(data[a.sectionOffset-2]<<8)|data[a.sectionOffset-1];
            if(curLen==4){
                var expanded=new byte[data.Length+8];
                Buffer.BlockCopy(data,0,expanded,0,a.sectionOffset+4);
                expanded[a.sectionOffset-4]=0;expanded[a.sectionOffset-3]=0;expanded[a.sectionOffset-2]=0;expanded[a.sectionOffset-1]=12;
                Encoding.ASCII.GetBytes("8BIMpass",0,8,expanded,a.sectionOffset+4);
                Buffer.BlockCopy(data,a.sectionOffset+4,expanded,a.sectionOffset+12,data.Length-(a.sectionOffset+4));
                if(uni>a.sectionOffset){uni+=8;endUni+=8;}
                data=expanded;
            }
        }
        if(a.name==a.original){D(b,data.Length);b.Write(data);return;}
        long start=b.BaseStream.Position;D(b,0);b.Write(data,0,a.beforeName);
        var ascii=Encoding.ASCII.GetBytes(a.name);int n=Math.Min(255,ascii.Length);b.Write((byte)n);b.Write(ascii,0,n);b.Write(new byte[(3-n%4)%4]);
        if(uni<0)b.Write(data,a.afterName,data.Length-a.afterName);
        else{b.Write(data,a.afterName,uni-a.afterName);b.Write(data,endUni,data.Length-endUni);}
        K(b,"8BIMluni");D(b,4+2*a.name.Length);D(b,a.name.Length);b.Write(Encoding.BigEndianUnicode.GetBytes(a.name));Patch(b,start);
    }
    static void Copy(Stream src,Stream dst,long pos,long length){
        src.Position=pos;var buf=new byte[65536];
        while(length>0){int n=src.Read(buf,0,(int)Math.Min(buf.Length,length));if(n==0)throw new EndOfStreamException();dst.Write(buf,0,n);length-=n;}
    }
    static void WritePixels(BinaryWriter b,byte[] data,int w,int h,int channel,bool matte){
        byte[] line=new byte[w];
        for(int y=h-1;y>=0;y--){
            for(int x=0;x<w;x++){
                int i=4*(y*w+x),alpha=data[i+3];
                line[x]=matte&&channel<3?(byte)((data[i+channel]*alpha+127)/255+255-alpha):data[i+channel];
            }
            b.Write(line);
        }
    }
    static int EncodePackBitsRow(byte[] src,int srcOffset,int w,byte[] dst){
        int i=0,o=0;
        while(i<w){
            int run=1;
            while(run<128&&i+run<w&&src[srcOffset+i+run]==src[srcOffset+i])run++;
            if(run>=3){
                dst[o++]=(byte)(257-run);
                dst[o++]=src[srcOffset+i];
                i+=run;
            }else{
                int litStart=i;
                i+=run;
                while(i<w&&i-litStart<128){
                    int nextRun=1;
                    while(nextRun<3&&i+nextRun<w&&src[srcOffset+i+nextRun]==src[srcOffset+i])nextRun++;
                    if(nextRun>=3)break;
                    i++;
                }
                int lit=i-litStart;
                dst[o++]=(byte)(lit-1);
                Buffer.BlockCopy(src,srcOffset+litStart,dst,o,lit);
                o+=lit;
            }
        }
        return o;
    }
    static void WriteRleChannel(BinaryWriter b,byte[] data,int w,int h,int channel){
        if(w<=0||h<=0){W(b,0);return;}
        var s=b.BaseStream;long start=s.Position;
        W(b,1);long lenPos=s.Position;
        var lengths=new int[h];s.Position=lenPos+2L*h;
        var line=new byte[w];var rle=new byte[w+(w+127)/128+2];
        long total=0;bool fallback=false;
        for(int row=0;row<h;row++){
            int y=h-1-row;
            for(int x=0;x<w;x++)line[x]=data[4*(y*w+x)+channel];
            int n=EncodePackBitsRow(line,0,w,rle);
            if(n>65535||(total+=n)+2L*h>=(long)w*h){fallback=true;break;}
            lengths[row]=n;b.Write(rle,0,n);
        }
        if(fallback){s.Position=start;s.SetLength(start);W(b,0);WritePixels(b,data,w,h,channel,false);return;}
        long end=s.Position;s.Position=lenPos;
        for(int row=0;row<h;row++)W(b,lengths[row]);
        s.Position=end;
    }
    static void WriteRleMaskChannel(BinaryWriter b,UserMask mask){
        int w=mask.box.width,h=mask.box.height;
        if(w<=0||h<=0){W(b,0);return;}
        var s=b.BaseStream;long start=s.Position;
        W(b,1);long lenPos=s.Position;
        var lengths=new int[h];s.Position=lenPos+2L*h;
        var rle=new byte[w+(w+127)/128+2];
        long total=0;bool fallback=false;
        for(int row=0;row<h;row++){
            int y=h-1-row;
            int n=EncodePackBitsRow(mask.pixels,y*w,w,rle);
            if(n>65535||(total+=n)+2L*h>=(long)w*h){fallback=true;break;}
            lengths[row]=n;b.Write(rle,0,n);
        }
        if(fallback){s.Position=start;s.SetLength(start);WriteMaskChannel(b,mask);return;}
        long end=s.Position;s.Position=lenPos;
        for(int row=0;row<h;row++)W(b,lengths[row]);
        s.Position=end;
    }
    static void WriteCompositeRle(BinaryWriter b,byte[] rgba,int w,int h){
        var s=b.BaseStream;long start=s.Position;
        W(b,1);long lenPos=s.Position;
        var lengths=new int[4*h];s.Position=lenPos+8L*h;
        var line=new byte[w];var rle=new byte[w+(w+127)/128+2];
        long total=0,rawLimit=4L*w*h;bool fallback=false;
        for(int k=0;k<4&&!fallback;k++){
            for(int row=0;row<h;row++){
                int y=h-1-row;
                for(int x=0;x<w;x++){
                    int i=4*(y*w+x),alpha=rgba[i+3];
                    line[x]=k<3?(byte)((rgba[i+k]*alpha+127)/255+255-alpha):rgba[i+3];
                }
                int n=EncodePackBitsRow(line,0,w,rle);
                if(n>65535||(total+=n)+8L*h>=rawLimit){fallback=true;break;}
                lengths[k*h+row]=n;b.Write(rle,0,n);
            }
        }
        if(fallback){
            s.Position=start;s.SetLength(start);W(b,0);
            for(int k=0;k<4;k++)WritePixels(b,rgba,w,h,k,true);
            return;
        }
        long end=s.Position;s.Position=lenPos;
        for(int i=0;i<lengths.Length;i++)W(b,lengths[i]);
        s.Position=end;
    }
    static byte[] Readback(RenderTexture rt){
        var old=RenderTexture.active;var t=Tex(rt.width,rt.height,TextureFormat.RGBA32,false);
        try{RenderTexture.active=rt;t.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);return t.GetRawTextureData();}
        finally{RenderTexture.active=old;Object.DestroyImmediate(t);}
    }
    internal IEnumerable<Row> Flatten(List<Row> list){
        foreach(var a in list){
            yield return a;
            if(a.folder){foreach(var x in Flatten(a.children))yield return x;yield return a.end;}
        }
    }
    internal Vector4[] SnapshotTones()=>Flatten(roots).Select(a=>a.tone).ToArray();

    internal PhotoLevels[] SnapshotLevels()=>Flatten(roots).Select(a=>a.layerLevels).ToArray();

    internal void RestoreTones(Vector4[] tones,PhotoLevels[] levels=null)
    {
        var items=Flatten(roots).ToArray();
        bool hasTone=tones!=null&&tones.Length==items.Length,hasLevels=levels!=null&&levels.Length==items.Length;
        if(!hasTone&&!hasLevels)return;
        for(int i=0;i<items.Length;i++){
            var row=items[i];
            if(!row.gradeEditable)continue;
            if(hasTone){
                var t=tones[i];
                if(t!=Channel.Neutral&&!float.IsNaN(t.y)&&!float.IsNaN(t.z)&&!float.IsNaN(t.w)){
                    row.tone=new Vector4(float.IsNaN(t.x)?0:Mathf.Clamp(t.x,-.5f,.5f),Mathf.Clamp(t.y,0,2),Mathf.Clamp(t.z,0,2),Mathf.Clamp(t.w,.01f,2));
                    dirty=true;
                }
            }
            if(hasLevels&&levels[i].Active){row.layerLevels=levels[i];dirty=true;}
        }
    }

    static bool HasTone(Row row)=>row.raster&&(row.tone!=Channel.Neutral||row.layerLevels.Active);

    byte[] ReadToneLayer(Row row)
    {
        Load(row);
        var old=RenderTexture.active;bool gamma=GL.sRGBWrite;
        var target=RenderTexture.GetTemporary(row.w,row.h,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        try{
            GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
            mix.SetVector("_LayerTone",row.tone);Channel.BindLevels(mix,row.layerLevels);mix.SetFloat("_ToneOnly",1);
            Graphics.Blit(row.Image,target,mix);
            return Readback(target);
        }finally{
            mix.SetFloat("_ToneOnly",0);GL.sRGBWrite=gamma;RenderTexture.active=old;
            RenderTexture.ReleaseTemporary(target);
        }
    }

    struct EncodedPlane { public int id,len; public long pos; public bool fromTemp; }

    internal void Save(string file,bool bakeTone=true){
        Check();if(File.Exists(file))throw new IOException(L("請使用新檔名，保留來源檔","元のファイルを残すため、別の名前を指定してください。"));
        var stack=Flatten(roots).Reverse().ToList();
        if(stack.Count<1||stack.Count>=32768)throw new IOException(L("圖層數量超出限制","レイヤー数が上限を超えています。"));
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        string chTemp=temp+".ch";
        try{
            var preview=Compose(width,height);
            var encodedByRow=new EncodedPlane[stack.Count][];
            using(var chStream=new FileStream(chTemp,FileMode.CreateNew,FileAccess.ReadWrite))
            using(var chWriter=new BinaryWriter(chStream,Encoding.ASCII,true)){
                for(int i=0;i<stack.Count;i++){
                    var a=stack[i];
                    var list=ExportPlanes(a);
                    if(bakeTone&&HasTone(a)){
                        list=list.ToList();
                        for(int k=0;k<3;k++)if(!list.Any(p=>p.id==k))list.Add(new Plane{id=k});
                    }
                    var data=bakeTone&&HasTone(a)?ReadToneLayer(a):a.edited?Readback(a.paint):null;
                    var encoded=new EncodedPlane[list.Count];
                    for(int j=0;j<list.Count;j++){
                        var p=list[j];
                        if(p.id==-2&&a.maskEdited&&a.userMask?.pixels!=null){
                            long start=chStream.Position;WriteRleMaskChannel(chWriter,a.userMask);
                            encoded[j]=new EncodedPlane{id=p.id,len=checked((int)(chStream.Position-start)),pos=start,fromTemp=true};
                        }else if(data!=null&&p.id>=-1&&p.id<=2){
                            long start=chStream.Position;WriteRleChannel(chWriter,data,a.w,a.h,p.id<0?3:p.id);
                            encoded[j]=new EncodedPlane{id=p.id,len=checked((int)(chStream.Position-start)),pos=start,fromTemp=true};
                        }else if(p.pos<0){
                            encoded[j]=new EncodedPlane{id=p.id,len=2,pos=-1,fromTemp=false};
                        }else{
                            encoded[j]=new EncodedPlane{id=p.id,len=p.len,pos=p.pos,fromTemp=false};
                        }
                    }
                    encodedByRow[i]=encoded;
                }
                chWriter.Flush();
                using(var src=File.OpenRead(path))
                using(var b=new BinaryWriter(new FileStream(temp,FileMode.CreateNew,FileAccess.Write))){
                    var s=b.BaseStream;
                    Copy(src,s,0,12);W(b,4);Copy(src,s,14,prefix-14);
                    D(b,0);D(b,0);W(b,-stack.Count);
                    for(int i=0;i<stack.Count;i++){
                        var a=stack[i];var planes=encodedByRow[i];
                        D(b,a.y);D(b,a.x);D(b,a.y+a.h);D(b,a.x+a.w);W(b,planes.Length);
                        foreach(var p in planes){W(b,p.id);D(b,p.len);}
                        K(b,"8BIM");K(b,a.mode=="pass"?"norm":a.mode);b.Write((byte)a.opacity);b.Write((byte)(a.clip?1:0));
                        b.Write((byte)((a.flags&~2)|(a.hidden?2:0)));b.Write((byte)0);WriteExportExtra(b,a);
                    }
                    for(int i=0;i<stack.Count;i++){
                        foreach(var p in encodedByRow[i]){
                            if(p.fromTemp)Copy(chStream,s,p.pos,p.len);
                            else if(p.pos<0)W(b,0);
                            else Copy(src,s,p.pos,p.len);
                        }
                    }
                    if((s.Position&1)!=0)b.Write((byte)0);Patch(b,prefix+4);
                    Copy(src,s,tail,sectionEnd-tail);Patch(b,prefix);
                    var rgba=Readback(preview);
                    WriteCompositeRle(b,rgba,width,height);
                    if(s.Length>int.MaxValue)throw new IOException(L("PSD 檔案超過 2GB 上限，無法以 PSD v1 儲存。","PSDファイルが2GBの上限を超えているため、PSD v1形式で保存できません。"));
                }
            }
            File.Move(temp,file);
        }finally{if(File.Exists(chTemp))File.Delete(chTemp);if(File.Exists(temp))File.Delete(temp);}
    }
    internal List<Row> Siblings(Row a)=>a.parent==null?roots:a.parent.children;

    internal Row AddGrade()
    {
        var selected=active;
        var list=selected==null?roots:Siblings(selected);
        int index=selected==null?0:Mathf.Max(0,list.IndexOf(selected));
        // Do not split an existing clipping stack, which would change its base.
        while(index>0&&list[index-1].clip)index--;
        var a=new Row {
            name=L("色調校正＋色階","色調補正＋レベル補正"),
            parent=selected?.parent,opacity=255,mode="norm",beforeName=8,afterName=12,gradeOffset=24
        };
        using(var ms=new MemoryStream())using(var b=new BinaryWriter(ms)){
            b.Write(new byte[12]);K(b,"8BIMmCGr");D(b,40);b.Write(new byte[40]);a.extra=ms.ToArray();
        }
        foreach(int id in new[]{-1,0,1,2})a.planes.Add(new Plane{id=id,len=2,pos=-1});
        list.Insert(index,a);
        return active=a;
    }
    internal void Add(bool group){
        var parent=active!=null&&active.folder?active:active?.parent;
        var list=parent==null?roots:parent.children;
        var a=new Row{name=group?L("群組","グループ"):L("圖層","レイヤー"),parent=parent,opacity=255,mode="norm",extra=new byte[12],beforeName=8,afterName=12};
        if(group){
            a.section=1;a.mode="pass";a.end=new Row{name="</Layer group>",section=3,opacity=255,mode="norm",beforeName=8,afterName=12};
            foreach(var x in new[]{a,a.end}){
                using(var ms=new MemoryStream())using(var b=new BinaryWriter(ms)){
                    b.Write(new byte[12]);K(b,"8BIMlsct");D(b,12);x.sectionOffset=24;D(b,x.section);K(b,"8BIM");x.modeOffset=32;K(b,x.mode);x.extra=ms.ToArray();
                }
                foreach(int id in new[]{-1,0,1,2})x.planes.Add(new Plane{id=id,len=2,pos=-1});
            }
        }else{
            a.w=width;a.h=height;a.edited=true;a.paint=RT(width,height);
            ClearRT(a.paint);
            foreach(int id in new[]{-1,0,1,2})a.planes.Add(new Plane{id=id});
        }
        if(parent!=null)parent.section=1;
        int insertIndex=active!=null&&list.Contains(active)?list.IndexOf(active):0;
        // Do not split an existing clipping stack, which would rebind clipped layers to the new empty layer.
        while(insertIndex>0&&list[insertIndex-1].clip)insertIndex--;
        list.Insert(insertIndex,a);active=a;
    }

    Material mix;
    internal RenderTexture composite;
    static RenderTexture RT(int w,int h){
        var t=new RenderTexture(w,h,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB){hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp};t.Create();return t;
    }
    static void ClearRT(RenderTexture t){
        var old=RenderTexture.active;RenderTexture.active=t;GL.Clear(false,true,Color.clear);RenderTexture.active=old;
    }
    internal void Clear(){
        foreach(var a in rows.Concat(Flatten(roots)).Distinct())a.Release();
        ReleaseBelow();if(mix)Object.DestroyImmediate(mix);if(composite)Object.DestroyImmediate(composite);
    }
    // The pictures of the file and of the masks: Load and BindMask make them again when the layer is drawn. Painted pixels stay.
    internal static void Unload(Row a){
        if(a.pixels)Object.DestroyImmediate(a.pixels);
        if(a.mask)Object.DestroyImmediate(a.mask);
        a.pixels=a.mask=null;
    }
    internal void Unload(){
        foreach(var a in rows.Concat(Flatten(roots)))if(a!=null)Unload(a);
        ReleaseBelow();if(composite)Object.DestroyImmediate(composite);
        composite=null;compositeValid=false;
    }
    // What Unload gives back.
    internal long LoadedBytes(){
        long bytes=composite?4L*composite.width*composite.height:0;
        foreach(var a in rows.Concat(Flatten(roots)).Distinct())if(a!=null)
            bytes+=(a.pixels?4L*a.pixels.width*a.pixels.height:0)+(a.mask?(long)a.mask.width*a.mask.height:0);
        return bytes;
    }
    internal static bool CanPaint(Row a)
    {
        if(a==null||!a.raster)return false;
        for(var p=a;p!=null;p=p.parent)if(p.locked||p.hidden)return false;
        return true;
    }

    internal void BeginPaint(Row a){
        if(!CanPaint(a))throw new Exception(L("請選擇可見、未鎖定的像素層","表示中でロックされていないピクセルレイヤーを選択してください。"));
        if(a.paint)return;
        Load(a);a.paint=RT(a.w,a.h);Graphics.CopyTexture(a.pixels,0,0,a.paint,0,0);
        if(!a.planes.Any(p=>p.id==-1))a.planes.Insert(0,new Plane{id=-1});
        a.edited=true;
    }
    bool compositeValid,previewUnavailable;
    internal bool HasPreview=>compositeValid&&composite;
    internal RenderTexture PreviewComposite(int w,int h,out string error)
    {
        error=null;
        if(compositeValid&&composite&&composite.width==w&&composite.height==h)return composite;
        if(previewUnavailable)return null;
        try{return Compose(w,h);}
        catch(Exception ex){previewUnavailable=true;error=ex.GetBaseException().Message;return null;}
    }

    // One stroke changes one row only, so the blend of everything below it is kept until the stroke ends.
    // A compose without a stroke drops it: every other edit goes through that path.
    RenderTexture below;Row belowRow;object belowStroke;
    internal void ReleaseBelow(){if(below)Object.DestroyImmediate(below);below=null;belowRow=null;belowStroke=null;}
    // Index in roots of the stack entry that holds the row: its root group, and for a clipped row the row it is clipped to.
    int StrokeRoot(Row a){
        while(a.parent!=null)a=a.parent;
        int i=roots.IndexOf(a);
        while(i>=0&&i<roots.Count-1&&roots[i].clip)i++;
        return i;
    }

    internal RenderTexture Compose(int w,int h,Row painted=null,object stroke=null){
        compositeValid=false;
        int from=painted!=null&&stroke!=null?StrokeRoot(painted):-1;
        // One row below costs as much as the copy.
        if(from<0||from>roots.Count-3)from=-1;
        if(from<0||below&&(below.width!=w||below.height!=h||belowRow!=painted||belowStroke!=stroke))ReleaseBelow();
        if(!mix){
            var shader=Shader.Find("Hidden/Chromaloom/PSD");
            if(!shader||!shader.isSupported)throw new Exception(L("PSD GPU 合成不可用","PSDのGPU合成を利用できません。"));
            mix=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
        }
        if(composite&&(composite.width!=w||composite.height!=h))Object.DestroyImmediate(composite);
        if(!composite)composite=RT(w,h);
        var old=RenderTexture.active;bool gamma=GL.sRGBWrite;
        var temp=RenderTexture.GetTemporary(composite.descriptor);
        try{
            GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
            RenderTexture current=composite,scratch=temp;
            if(below)Graphics.CopyTexture(below,composite);
            else{
                ClearRT(composite);
                if(from>=0){
                    Stack(roots,ref current,ref scratch,0,roots.Count-1,from+1);
                    below=RT(w,h);Graphics.CopyTexture(current,below);belowRow=painted;belowStroke=stroke;
                }
            }
            Stack(roots,ref current,ref scratch,0,from>=0?from:roots.Count-1,0);
            if(current!=composite)Graphics.CopyTexture(current,composite);
            compositeValid=true;previewUnavailable=false;return composite;
        }finally{RenderTexture.ReleaseTemporary(temp);GL.sRGBWrite=gamma;RenderTexture.active=old;}
    }
    void Stack(List<Row> list,ref RenderTexture dst,ref RenderTexture scratch,int depth)=>Stack(list,ref dst,ref scratch,depth,list.Count-1,0);
    void Stack(List<Row> list,ref RenderTexture dst,ref RenderTexture scratch,int depth,int from,int to){
        if(depth>32)throw new Exception(L("群組深度超出限制","グループの階層が深すぎます。"));
        for(int i=from;i>=to;i--){
            var a=list[i];int start=i;
            while(i>0&&list[i-1].clip)i--;
            if(a.hidden||a.clip)continue;
            if(start==i){Draw(a,ref dst,ref scratch,false,depth);continue;}
            var clipTemp=RenderTexture.GetTemporary(dst.descriptor);
            try{
                ClearRT(clipTemp);
                RenderTexture clipDst=clipTemp,clipScratch=scratch;
                Draw(a,ref clipDst,ref clipScratch,false,depth,true);
                for(int k=start-1;k>=i;k--)if(!list[k].hidden)Draw(list[k],ref clipDst,ref clipScratch,true,depth);
                if(clipDst!=clipTemp){Graphics.CopyTexture(clipDst,clipTemp);clipScratch=clipDst;clipDst=clipTemp;}
                scratch=clipScratch;
                Blend(a,ref dst,ref scratch,clipDst,true,false,false);
            }finally{RenderTexture.ReleaseTemporary(clipTemp);}
        }
    }
    void Draw(Row a,ref RenderTexture dst,ref RenderTexture scratch,bool clipped,int depth,bool baseOnly=false){
        if(a.folder){
            bool maskDisabled=a.maskEdited?a.userMask==null||(a.userMask.flags&2)!=0:!a.hasUserMask||(a.maskFlags&2)!=0;
            bool pass=a.mode=="pass"&&!clipped&&!baseOnly;
            if(pass&&a.opacity==255&&a.fill==255&&maskDisabled){Stack(a.children,ref dst,ref scratch,depth+1);return;}
            var groupTemp=RenderTexture.GetTemporary(dst.descriptor);
            try{
                if(pass)Graphics.CopyTexture(dst,groupTemp);else ClearRT(groupTemp);
                RenderTexture groupDst=groupTemp,groupScratch=scratch;
                Stack(a.children,ref groupDst,ref groupScratch,depth+1);
                if(groupDst!=groupTemp){Graphics.CopyTexture(groupDst,groupTemp);groupScratch=groupDst;groupDst=groupTemp;}
                scratch=groupScratch;
                Blend(a,ref dst,ref scratch,groupDst,true,clipped,baseOnly,pass);
            }
            finally{RenderTexture.ReleaseTemporary(groupTemp);}
        }else{
            if(!a.grade&&!a.raster&&!HasCachedPixels(a)&&a.hueOffset<0&&!a.ramp){if(a.special)throw new Exception(L("暫不支援特效層 ","未対応の効果レイヤー ")+a.name);return;}
            Load(a);Blend(a,ref dst,ref scratch,a.Image,false,clipped,baseOnly);
        }
    }

    void Blend(Row a,ref RenderTexture dst,ref RenderTexture scratch,Texture src,bool full,bool clip,bool baseOnly,bool groupMix=false){
        if(a.vectorMask&&warnedVectorMasks.Add(a))Debug.LogWarning("[lilMCR PhotoCraft] Layer '"+a.name+"' has a PSD vector mask (vmsk/vsms), which is not rasterized during preview/export.");
        int mode=Array.IndexOf(Modes,a.mode);if(mode<0)throw new Exception(L("不支援混合模式 ","未対応の描画モード ")+a.mode);
        mix.SetTexture("_Layer",src?src:Texture2D.whiteTexture);
        bool grade=!full&&(a.grade||src&&HasTone(a));
        mix.SetVector("_LayerTone",grade?a.tone:Channel.Neutral);Channel.BindLevels(mix,grade?a.layerLevels:default);
        mix.SetVector("_Box",full||!src?new Vector4(0,0,1,1):Bounds(a.x,a.y,a.w,a.h));
        BindMask(a,baseOnly);
        mix.SetVector("_DocumentPixels",new Vector4(width,height,0,0));
        mix.SetFloat("_GroupMix",groupMix?1:0);
        mix.SetFloat("_TransparencyShapes",baseOnly||a.transparencyShapes?1:0);
        mix.SetFloat("_Opacity",baseOnly?1:a.opacity/255f);mix.SetFloat("_Fill",baseOnly?1:a.fill/255f);
        mix.SetFloat("_Blend",baseOnly?0:mode);mix.SetFloat("_Clip",clip?1:0);
        mix.SetFloat("_Adjustment",full?0:a.grade?3:a.ramp?1:a.hueOffset>=0?2:0);mix.SetTexture("_Ramp",a.ramp?a.ramp:Texture2D.whiteTexture);
        mix.SetVector("_HSL",new Vector4(a.hsl.x/360,a.hsl.y/100,a.hsl.z/100,0));
        Graphics.Blit(dst,scratch,mix);
        var swap=dst;dst=scratch;scratch=swap;
    }
}
}