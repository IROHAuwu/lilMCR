using System;
using UnityEngine;

namespace Chromaloom
{
    public sealed partial class PhotoCraft
    {
        sealed class PropertyAdjustment
        {
            internal Channel channel;
            internal object key;
            internal Action swap;
            internal Func<bool> netChanged;
            internal int control;
        }

        PropertyAdjustment pendingPropertyAdjustment;
        EventType propertyHistoryEvent=EventType.Ignore;
        int propertyHistoryControlBefore;
        bool propertyHistoryColorPicker;

        // rawType is captured before IMGUI controls consume MouseDown/Drag/Up.
        void BeginPropertyHistoryEvent(Event e)
        {
            propertyHistoryColorPicker=e.rawType==EventType.ExecuteCommand&&e.commandName=="ColorPickerChanged";
            BeginPropertyHistoryEvent(e.rawType,GUIUtility.hotControl);
        }

        void BeginPropertyHistoryEvent(EventType phase,int hotControl)
        {
            if(pendingPropertyAdjustment!=null&&
                (phase==EventType.MouseDown||phase==EventType.KeyDown))
                FlushPropertyAdjustment();
            propertyHistoryEvent=phase;
            propertyHistoryControlBefore=hotControl;
        }

        void EndPropertyHistoryEvent()
            => EndPropertyHistoryEvent(GUIUtility.hotControl);

        void EndPropertyHistoryEvent(int hotControl)
        {
            var phase=propertyHistoryEvent;
            int hotBefore=propertyHistoryControlBefore;
            propertyHistoryEvent=EventType.Ignore;propertyHistoryControlBefore=0;propertyHistoryColorPicker=false;
            if(pendingPropertyAdjustment==null||pendingPropertyAdjustment.control==-1)return;
            if(phase==EventType.MouseUp||
                hotControl==0&&(hotBefore!=0||phase==EventType.MouseDrag)||
                hotControl!=0&&hotControl!=pendingPropertyAdjustment.control)
                FlushPropertyAdjustment();
        }

        void ClearPropertyAdjustment()
        {
            pendingPropertyAdjustment=null;
            propertyHistoryEvent=EventType.Ignore;propertyHistoryControlBefore=0;propertyHistoryColorPicker=false;
        }

        void FlushPropertyAdjustment()
        {
            var p=pendingPropertyAdjustment;
            if(p==null)return;
            // Clear first: RememberLayout itself flushes before adding an unrelated
            // edit. This also leaves Redo intact for a drag ending at its start.
            pendingPropertyAdjustment=null;
            if(p.netChanged==null||p.netChanged())RememberLayout(p.channel,p.swap);
        }

        void RememberProperty(Channel c,object key,Action swap,Func<bool> netChanged=null)
            => QueuePropertyAdjustment(c,key,swap,netChanged,GUIUtility.hotControl);

        void QueuePropertyAdjustment(Channel c,object key,Action swap,Func<bool> netChanged,int hotAfter)
        {
            var raw=propertyHistoryEvent;
            int capture=propertyHistoryControlBefore!=0?propertyHistoryControlBefore:hotAfter;
            var p=pendingPropertyAdjustment;
            bool colorPicker=propertyHistoryColorPicker;
            bool pointerGesture=(raw==EventType.MouseDown||raw==EventType.MouseDrag||
                (raw==EventType.MouseUp&&p!=null))&&capture!=0;
            int expectedControl=colorPicker?-1:capture;
            if(p!=null&&(!(pointerGesture||colorPicker)||p.channel!=c||!Equals(p.key,key)||p.control!=expectedControl)){
                FlushPropertyAdjustment();p=null;
            }
            if(pointerGesture||colorPicker){
                // Keep only the pre-MouseDown / pre-ColorPicker snapshot; intermediate
                // preview writes may happen on every drag event but allocate no history.
                if(p==null)pendingPropertyAdjustment=new PropertyAdjustment{
                    channel=c,key=key,swap=swap,netChanged=netChanged,control=expectedControl};
                return;
            }
            // Keyboard fields/buttons are discrete. Some callers submit the
            // snapshot immediately before assigning the new value.
            RememberLayout(c,swap);
        }
    }
}
