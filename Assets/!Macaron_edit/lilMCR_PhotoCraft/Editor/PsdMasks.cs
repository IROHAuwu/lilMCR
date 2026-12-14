using static Chromaloom.PhotoCraftText;
using System;
using System.IO;
using System.Linq;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Chromaloom
{
    internal sealed partial class PsdIndex
    {
        internal sealed class UserMask
        {
            internal RectInt box; // document coordinates, Y from top
            internal byte outside, flags;
            internal byte[] pixels; // null = source channel (or a constant for empty extent)
        }
        internal enum MaskEdit { FromSelection, Reveal, Hide, Invert, Toggle, Remove }

        internal static bool HasMask(Row a)=>a!=null&&(a.maskEdited?a.userMask!=null:a.hasUserMask);

        internal UserMask ReadMaskState(Row a)
        {
            if(a.maskEdited)return a.userMask;
            if(!a.hasUserMask)return null;
            return new UserMask{box=new RectInt(a.mx,a.my,a.mw,a.mh),outside=(byte)a.maskFill,flags=a.maskFlags};
        }

        internal bool CanEditMask(Row a)
            => a!=null&&!a.locked&&!a.vectorMask&&a.planes.All(p=>p.id>=-2)&&
                (a.maskEdited||a.maskHeaderSize<=20&&(a.maskFlags&~3)==0);

        byte[] ReadMaskPixels(Row a,UserMask state)
        {
            if(state.pixels!=null)return state.pixels;
            if(state.box.width<=0||state.box.height<=0)return null;
            var plane=a.planes.FirstOrDefault(p=>p.id==-2);
            if(plane==null)throw new InvalidDataException(L("PSD 遮罩缺少像素通道","PSDマスクのピクセルチャンネルがありません"));
            return Decode(plane,state.box.width,state.box.height);
        }

        internal UserMask MakeMaskEdit(Row a,MaskEdit op,Vector4 normalized,RectInt shapedBox=default,byte[] shapedPixels=null)
        {
            if(!CanEditMask(a))throw new InvalidOperationException(L("此 PSD 遮罩使用尚未支援的格式，未變更。","このPSDマスク形式は未対応のため変更していません。"));
            var old=ReadMaskState(a);
            if(op==MaskEdit.Remove)return null;
            if(op==MaskEdit.Toggle)
            {
                if(old==null)return null;
                return new UserMask{box=old.box,outside=old.outside,flags=(byte)(old.flags^2),pixels=old.pixels};
            }
            if(op==MaskEdit.Invert)
            {
                if(old==null)return null;
                var original=ReadMaskPixels(a,old);
                var data=original!=null?(byte[])original.Clone():null;
                if(data!=null)for(int i=0;i<data.Length;i++)data[i]=(byte)(255-data[i]);
                return new UserMask{box=old.box,outside=(byte)(255-old.outside),flags=(byte)(old.flags&2),pixels=data};
            }
            int left=Mathf.Clamp(Mathf.FloorToInt(normalized.x*width),0,width);
            int right=Mathf.Clamp(Mathf.CeilToInt(normalized.z*width),0,width);
            int top=Mathf.Clamp(Mathf.FloorToInt((1-normalized.w)*height),0,height);
            int bottom=Mathf.Clamp(Mathf.CeilToInt((1-normalized.y)*height),0,height);
            if(shapedPixels!=null){
                left=shapedBox.xMin;right=shapedBox.xMax;
                top=height-shapedBox.yMax;bottom=height-shapedBox.yMin;
            }
            if(left>=right||top>=bottom)throw new InvalidOperationException(L("請先圈選像素範圍","先にピクセル範囲を選択してください"));
            if(op==MaskEdit.FromSelection)
            {
                if(shapedPixels!=null)
                    return new UserMask{box=new RectInt(left,top,right-left,bottom-top),pixels=shapedPixels};
                var data=new byte[(right-left)*(bottom-top)];
                for(int i=0;i<data.Length;i++)data[i]=255;
                return new UserMask{box=new RectInt(left,top,right-left,bottom-top),pixels=data};
            }
            byte fallback=old!=null?old.outside:(byte)255;
            var full=new byte[width*height];
            for(int i=0;i<full.Length;i++)full[i]=fallback;
            var before=old!=null?ReadMaskPixels(a,old):null;
            if(before!=null)
            {
                RectInt box=old.box;
                int l=Mathf.Max(0,box.x),r=Mathf.Min(width,box.xMax);
                int t=Mathf.Max(0,box.y),b=Mathf.Min(height,box.yMax);
                for(int y=t;y<b&&r>l;y++)Buffer.BlockCopy(before,(box.yMax-1-y)*box.width+l-box.x,
                    full,(height-1-y)*width+l,r-l);
            }
            byte fill=op==MaskEdit.Reveal?(byte)255:(byte)0;
            for(int y=top;y<bottom;y++)for(int x=left;x<right;x++)
                if(shapedPixels==null||shapedPixels[(bottom-1-y)*(right-left)+x-left]!=0)
                    full[(height-1-y)*width+x]=fill;
            return new UserMask{box=new RectInt(0,0,width,height),outside=fallback,flags=(byte)(old!=null?old.flags&2:0),pixels=full};
        }

        internal void SetMaskState(Row a,UserMask state,bool isEdited)
        {
            if(a.mask)Object.DestroyImmediate(a.mask);
            a.mask=null;a.maskEdited=isEdited;a.userMask=isEdited?state:null;
        }

        void BindMask(Row a,bool baseOnly)
        {
            var state=baseOnly?null:ReadMaskState(a);
            bool enabled=state!=null&&(state.flags&2)==0;
            bool area=enabled&&state.box.width>0&&state.box.height>0;
            if(area&&!a.mask)
            {
                var data=ReadMaskPixels(a,state);
                a.mask=Tex(state.box.width,state.box.height,TextureFormat.R8,true);
                a.mask.LoadRawTextureData(data);
                a.mask.Apply(false,true);
            }
            // Empty masks are constant coverage. A dummy box outside the canvas
            // forces use of that constant, including the zero-coverage case.
            mix.SetTexture("_Mask",area?a.mask:Texture2D.whiteTexture);
            mix.SetVector("_MaskBox",area?Bounds(state.box.x,state.box.y,state.box.width,state.box.height):new Vector4(2,2,1,1));
            mix.SetFloat("_Outside",enabled?state.outside/255f:1);
        }

        System.Collections.Generic.List<Plane> ExportPlanes(Row a)
        {
            if(!a.maskEdited)return a.planes;
            var mask=a.userMask;
            if(mask!=null&&mask.pixels==null&&mask.box.width>0&&mask.box.height>0)return a.planes;
            var planes=a.planes.Where(p=>p.id!=-2).ToList();
            if(mask?.pixels!=null)planes.Add(new Plane{id=-2,len=checked(mask.pixels.Length+2),pos=-1});
            else if(mask!=null)planes.Add(new Plane{id=-2,len=2,pos=-1});
            return planes;
        }

        void WriteExportExtra(BinaryWriter b,Row a)
        {
            if(!a.maskEdited){Extra(b,a);return;}
            using(var stream=new MemoryStream())using(var w=new BinaryWriter(stream))
            {
                Extra(w,a);
                var data=stream.GetBuffer();
                stream.Position=4;
                using(var r=new BinaryReader(stream,System.Text.Encoding.UTF8,true))
                {
                    int oldLength=I(r);
                    int oldEnd=8+oldLength;
                    var mask=a.userMask;int newLength=mask!=null?20:0;
                    D(b,checked((int)stream.Length-oldEnd+4+newLength)); D(b,newLength);
                    if(mask!=null)
                    {
                        RectInt m=mask.box;
                        int x=m.x-((mask.flags&1)!=0?a.x:0),y=m.y-((mask.flags&1)!=0?a.y:0);
                        D(b,y);D(b,x);D(b,y+m.height);D(b,x+m.width);
                        b.Write(mask.outside);b.Write(mask.flags);W(b,0);
                    }
                    b.Write(data,oldEnd,(int)stream.Length-oldEnd);
                }
            }
        }

        static void WriteMaskChannel(BinaryWriter b,UserMask mask)
        {
            W(b,0);
            for(int y=mask.box.height-1;y>=0;y--)b.Write(mask.pixels,y*mask.box.width,mask.box.width);
        }
    }

    public sealed partial class PhotoCraft
    {
        void EditPsdMask(Group g,Channel c,PsdIndex.MaskEdit op)
        {
            var d=c.psd;var row=d?.active;
            if(row==null||!d.CanEditMask(row))return;
            var before=d.ReadMaskState(row);bool wasEdited=row.maskEdited;
            var after=MakePsdShapeMask(d,row,op);
            if(before==null&&after==null)return;
            frameMode=2;
            // The mask being displayed is live data, not Undo storage. Count
            // the detached byte array retained for this step against the same cap.
            FinishStrokeHistory();ClearSteps(future);
            long cost=Math.Max(before?.pixels?.Length??0,after?.pixels?.Length??0);
            while(historyBytes+cost>HistoryBudget&&past.Count>0)EvictFirst();
            d.SetMaskState(row,after,true);
            if(historyBytes+cost<=HistoryBudget)
            {
                var record=new HistoryStep{channel=c,bytes=cost,swapLayout=()=>{
                    var prior=d.ReadMaskState(row);bool priorEdited=row.maskEdited;
                    d.SetMaskState(row,before,wasEdited); before=prior;wasEdited=priorEdited;
                    Changed(g,c);
                }};
                historyBytes+=cost;RecordHistory(record);
            }else ClearUndo();
            Changed(g,c);
        }
    }
}
