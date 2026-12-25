using static Chromaloom.PhotoCraftText;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Chromaloom
{
    public sealed partial class PhotoCraft
    {
        Group texturePickerGroup;
        Channel texturePickerChannel;
        int texturePickerControl; bool texturePickerPicked;

        void FinishTexturePicker(Group currentGroup, Event ev)
        {
            if(texturePickerGroup==null||ev.type!=EventType.ExecuteCommand||
                EditorGUIUtility.GetObjectPickerControlID()!=texturePickerControl)return;
            if(ev.commandName=="ObjectSelectorUpdated"||ev.commandName=="ObjectSelectorSelectionDone"){texturePickerPicked=true;ev.Use();return;}
            if(ev.commandName!="ObjectSelectorClosed"&&ev.commandName!="ObjectSelectorCanceled")return;

            var group=texturePickerGroup;
            var channel=texturePickerChannel;
            texturePickerGroup=null;
            texturePickerChannel=null;
            var chosen=ev.commandName=="ObjectSelectorClosed"?EditorGUIUtility.GetObjectPickerObject() as Texture2D:null;
            bool accepted=ev.commandName=="ObjectSelectorClosed";ev.Use();
            if(accepted&&(chosen||texturePickerPicked)&&!compare&&group==currentGroup&&group.channels.Contains(channel)&&
                group.source&&group.source.HasProperty(channel.tex)&&Matches(group))
                Run(()=>Replace(group,channel,chosen));
        }

        sealed class TextureContent
        {
            internal readonly Texture2D input;
            internal readonly bool enabled;
            internal readonly Vector4 baseTone; internal readonly PhotoLevels baseLevels; internal readonly float baseTransparency;
            internal readonly Vector4[] psdLayerTones; internal readonly PhotoLevels[] psdLayerLevels;
            internal readonly System.Collections.Generic.List<Edit> edits;
            internal readonly PsdIndex psd;
            internal readonly string psdNote;
            internal TextureContent(Channel c)
            {
                input=c.input;enabled=c.enabled;baseTone=c.baseTone;baseLevels=c.baseLevels;baseTransparency=c.baseTransparency;psdLayerTones=c.psdLayerTones;psdLayerLevels=c.psdLayerLevels;
                edits=c.edits;psd=c.psd;psdNote=c.psdNote;
            }
            internal void Apply(Channel c)
            {
                if(c.result)DestroyImmediate(c.result);
                c.result=null;c.input=input;c.enabled=enabled;c.baseTone=baseTone;c.baseLevels=baseLevels;c.baseTransparency=baseTransparency;c.psdLayerTones=psdLayerTones;c.psdLayerLevels=psdLayerLevels;
                c.edits=edits;c.psd=psd;c.psdNote=psdNote;
            }
            internal long Cost()
            {
                long bytes=edits.Sum(EstimateEditBytes);
                if(psd!=null){
                    bytes+=EstimateBufferBytes(psd.composite);
                    bytes+=psd.Flatten(psd.roots).Distinct().Where(x=>x!=null).Sum(EstimateRowBytes);
                }
                return bytes;
            }
            internal void Release()
            {
                psd?.Clear();
                foreach(var e in edits)e.Clear();
            }
        }

        void Replace(Group g,Channel c,Texture2D tex)
        {
            if(tex==c.input)return;
            var replacement=new Channel{input=tex,enabled=tex?true:c.number==0,number=c.number};
            replacement.Index();
            c.psd?.Unload();
            var alternate=new TextureContent(c);var alternateSelection=TakeSelectionSessionState();
            if(!RememberLayout(c,()=>{
                c.psd?.Unload();
                var current=new TextureContent(c);var currentSelection=TakeSelectionSessionState();
                alternate.Apply(c);alternate=current;
                g.tab=c.number;Switch(false);frameMode=0;alternateSelection();alternateSelection=currentSelection;
                UpdateLayer(g,c);
            },alternate.Cost()+SelectionStateBytes(selectionTerms),()=>alternate.Release())){
                replacement.Clear();
                throw new System.InvalidOperationException(L("這組圖層超出 Undo 記憶體上限；請先儲存編輯稿。","レイヤーが履歴メモリ上限を超えています。先に編集データを保存してください。"));
            }
            new TextureContent(replacement).Apply(c);
            g.tab=c.number;Switch(false);frameMode=0;
            UpdateLayer(g,c);
        }

        static float MainTextureTileSize(float panel,bool wide)=>Mathf.Max(1,Mathf.Min((panel-14)/3-4,wide?82:63));

        static float PropertyTextureSize(float available)=>Mathf.Clamp(available-146,20,64);

        void DrawTextureSelect(Group g,Channel ch,Rect tile,Rect select,Event ev)
        {
            bool available=g.source.HasProperty(ch.tex);
            int pickerId=GUIUtility.GetControlID(FocusType.Passive,select);
            using(new EditorGUI.DisabledScope(compare||!available))
            {
                bool wasChanged=GUI.changed;
                bool clicked=GUI.Button(select,new GUIContent(L("選取","選択"),L("選擇 Unity 貼圖","Unity のテクスチャを選択")),EditorStyles.miniButton);
                GUI.changed=wasChanged;
                if(clicked)
                {
                    texturePickerGroup=g;
                    texturePickerChannel=ch;
                    texturePickerControl=pickerId;texturePickerPicked=false;
                    EditorGUIUtility.ShowObjectPicker<Texture2D>(ch.input,false,"",pickerId);
                }
            }

            if(GUI.enabled&&!compare&&available&&(tile.Contains(ev.mousePosition)||select.Contains(ev.mousePosition))&&
                (ev.type==EventType.DragUpdated||ev.type==EventType.DragPerform))
            {
                var dragged=DragAndDrop.objectReferences.OfType<Texture2D>().FirstOrDefault();
                if(dragged)
                {
                    DragAndDrop.visualMode=DragAndDropVisualMode.Copy;
                    if(ev.type==EventType.DragPerform){DragAndDrop.AcceptDrag();Run(()=>Replace(g,ch,dragged));}
                    ev.Use();
                }
            }
        }

        void ChooseMainColor(Group g,Channel channel)
        {
            var prior=g.channels[g.tab];
            if(prior!=channel){
                Switch(false);
                if(prior.psd!=null)prior.psd.active=null;
                g.tab=channel.number;
            }
            ShowChannelProperties(channel);
        }

        float DrawMainTextureTiles(Group g,float right,float y,float panel,bool wide,Event ev)
        {
            FinishTexturePicker(g,ev);
            float stride=Mathf.Max(1,(panel-14)/3);
            float side=MainTextureTileSize(panel,wide);
            foreach(var ch in g.channels)
            {
                int i=ch.number;
                float left=right+7+i*stride+(stride-side)*.5f;
                var tile=R(left,y,side,side);
                var select=R(left,y+side+1,side,18);
                bool active=g.tab==i;
                bool available=g.source.HasProperty(ch.tex);

                Box(tile,active?marked:card,5);
                if(ch.Output)
                    EditorGUI.DrawTextureTransparent(R(tile.x+11.5f,tile.y+4,side-23,side-23),ch.Output,ScaleMode.ScaleToFit);
                else Icon(R(tile.center.x-8,tile.center.y-14,16,16),12,dim);
                Label(R(tile.x,tile.yMax-18,side,16),L("主色 ","メイン ")+(i+1)+(ch.enabled?"":" ○"),
                    active?text:dim,11,active,TextAnchor.MiddleCenter);
                if(active)Box(R(tile.x+5,tile.yMax-2,side-10,2),palette[i]);
                if(available&&Hit(tile,ch.tex))ChooseMainColor(g,ch);

                DrawTextureSelect(g,ch,tile,select,ev);
            }
            return side+25;
        }
    }
}
