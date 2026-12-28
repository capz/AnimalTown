using System;
using AnimalTown;
using Dolphin.Graphics;
using Dolphin.Input;
using Dolphin.Timing;

internal sealed partial class TownGame
{
    private readonly string[] phrases={"Hello!","Thanks!","Follow me!","See you!","Nice town!","Over here!","Welcome!","One moment!","Want to trade?","Good luck!","Sorry!","Let's go!"};
    private readonly string[] reactions={"Wave","Laugh","Cry","Dance","Heart","Cheer","Surprise","Blush","Clap","Nod","Sleep","Think"};
    private readonly string[] commands={"/wave","/laugh","/cry","/dance","/heart","/cheer","/surprise","/blush","/clap","/nod","/sleep","/think"};
    private readonly string[] sent=new string[32];
    private int sentCount,recall=-1,quickRow,quickMode;
    private string scratch="",clipboard="";
    private long reactionUntil,typingUntil,lastKeyboard;
    private byte reaction;
    private byte SocialCue=>Clock.Timestamp<reactionUntil?reaction:
        (physicalDraft!=null||screen==ChatEntry.Screen)&&Clock.Timestamp<typingUntil?(byte)1:(byte)0;
    private void Remember(string value)
    {
        for(int i=Math.Min(sentCount,31);i>0;i--)sent[i]=sent[i-1];
        sent[0]=value;sentCount=Math.Min(sentCount+1,32);recall=-1;
    }
    private int ReactionIndex(string value)
    {
        for(int i=0;i<commands.Length;i++)
            if(value==commands[i]||value.StartsWith(commands[i]+" "))return i;
        return -1;
    }
    private void React(int index)
    {
        reaction=(byte)(index+2);reactionUntil=Clock.Timestamp+2400000;
    }
    private bool KeyPressed(int code)
    {
        for(int i=0;i<keyboard.Count;i++)if(keyboard.Code(i)==code)return true;
        return false;
    }
    private void CompleteName(ChatEntry entry)
    {
        int at=entry.Cursor;
        while(at>0&&entry.Text[at-1]>' '&&entry.Text[at-1]!='@')at--;
        int length=entry.Cursor-at;
        for(int i=0;i<Town.NpcActorCount+3;i++){
            string name;
            if(i<3){
#if ANIMALTOWN_ONLINE_PLAY
                var visit=session.Online;
                if(visit==null||i==visit.Slot||!visit.State.Humans[i].Present||visit.IsMuted(visit.State.Humans[i].Id))continue;
                name=visit.State.Humans[i].Name;
#else
                continue;
#endif
            }else{
                if(!state.NpcPresent(i-3))continue;
                name=state.Town.NpcAt(i-3).Name;
            }
            if(name.Length<=length)continue;
            int n=0;
            while(n<length){
                char x=name[n],y=entry.Text[at+n];
                if(x>='A'&&x<='Z')x=(char)(x+32);
                if(y>='A'&&y<='Z')y=(char)(y+32);
                if(x!=y)break;
                n++;
            }
            if(n!=length)continue;
            entry.Seek(at);entry.Seek(at+length,true);entry.Replace(name);return;
        }
    }
    private void EditKey(ChatEntry entry,int i)
    {
        int k=keyboard.Code(i);bool ctrl=keyboard.Control(i),shift=keyboard.Shift(i);
        typingUntil=Clock.Timestamp+4000000;
        if(!entry.Multiline&&(k==94||k==93)){
            if(recall<0)scratch=entry.Text;
            recall=Math.Clamp(recall+(k==94?1:-1),-1,sentCount-1);
            entry.RestoreDraft(recall<0?scratch:sent[recall]);return;
        }
        recall=-1;
        if(k==92||k==95)entry.Step(k==92?-1:1,ctrl,shift);
        else if(k==6||k==7)entry.Seek(k==6?0:entry.Text.Length,shift);
        else if(k==78)entry.Delete();
        else if(k==80)entry.Erase();
        else if(k==81&&!entry.Multiline)CompleteName(entry);
        else if(ctrl){
            if(k==16){entry.Seek(0);entry.Seek(entry.Text.Length,true);}
            if((k==18||k==39)&&entry.Start!=entry.End){clipboard=entry.Selection;if(k==39)entry.Delete();}
            if(k==37&&clipboard.Length!=0)entry.Replace(clipboard);
            if(k==41||k==40)entry.Undo(k==40||shift);
        }else if(k==97&&entry.Multiline)entry.Append('\n');
        else if(keyboard.Key(i)>=' ')entry.Append(keyboard.Key(i));
    }
    private int HistoryCount()
    {
#if ANIMALTOWN_ONLINE_PLAY
        var visit=session.Online;
        if(visit!=null){
            int count=0;
            for(int i=0;i<visit.State.ChatCount;i++)if(!visit.IsMuted(visit.State.ChatAt(i).Sender))count++;
            return count;
        }
#endif
        return sentCount;
    }
    private string HistoryLine(int row)
    {
#if ANIMALTOWN_ONLINE_PLAY
        var visit=session.Online;
        if(visit!=null){
            for(int i=visit.State.ChatCount-1;i>=0;i--){
                var line=visit.State.ChatAt(i);
                if(!visit.IsMuted(line.Sender)&&row--==0)return line.Name+": "+line.Text;
            }
            return "";
        }
#endif
        return sent[row];
    }
    private void QuickOpen(int mode)
    {
        quickMode=mode;quickRow=0;screen="quick-chat";
    }
    private void QuickInput(ControllerState p,bool hosted)
    {
        if(p.B.WasPressed||KeyPressed(76)){screen=chatEntry==null?"world":ChatEntry.Screen;return;}
        if(p.X.WasPressed){QuickOpen(quickMode==2?0:2);return;}
        if(p.Y.WasPressed){QuickOpen(quickMode==1?0:1);return;}
        int count=quickMode==2?HistoryCount():12;
        if(count==0)return;
        int direction=menuNavigation.Read(screen,quickMode,p.Stick.X,p.Stick.Y,(int)p.PressedButtons,Clock.Timestamp,true);
        int delta=direction==8||KeyPressed(94)?-1:direction==4||KeyPressed(93)?1:
            direction==1||KeyPressed(9)?-6:direction==2||KeyPressed(8)?6:0;
        quickRow=Math.Clamp(quickRow+delta,0,count-1);
        if(quickMode==2||!(p.A.WasPressed||KeyPressed(97)))return;
        if(quickMode==1){React(quickRow);if(chatEntry!=null&&chatEntry.Text.Length==0)ReleaseChatEntry();screen=chatEntry==null?"world":ChatEntry.Screen;return;}
        if(chatEntry!=null&&chatEntry.Text.Length>0){chatEntry.Replace(phrases[quickRow]);screen=ChatEntry.Screen;return;}
        if(physicalDraft!=null&&physicalDraft.Text.Length>0){physicalDraft.Replace(phrases[quickRow]);LayoutPhysicalDraft(physicalDraft.Text);screen="world";return;}
        physicalDraft=null;chatEntry??=new ChatEntry();chatAdvances??=ChatWidths();
        chatEntry.RestoreDraft(phrases[quickRow]);screen=ChatEntry.Screen;
#if ANIMALTOWN_ONLINE_PLAY
        if(hosted){SendOnlineChat(chatEntry);return;}
#endif
        SubmitChat(chatEntry,chatAdvances);
    }
    private void DrawQuick(Color32 ink)
    {
        Panel(46,24,548,428);
        Heading(quickMode==2?"Chat history":quickMode==1?"Reactions":"Quick chat",82,40,ink,1);
        int first=quickRow/6*6,count=quickMode==2?HistoryCount():12;
        Text((first/6+1)+" / "+Math.Max(1,(count+5)/6),500,52,ink,1);
        if(count==0)Text("No messages yet.",88,128,ink);
        for(int i=first;i<Math.Min(count,first+6);i++){
            int y=103+(i-first)*46;bool active=i==quickRow;
            Rounded(68,y,504,42,19,active?new Color32(53,105,84):new Color32(239,232,208));
            string label=quickMode==2?HistoryLine(i):(quickMode==1?"Shift + F":"F")+(i+1)+"    "+(quickMode==1?reactions[i]:phrases[i]);
            float scale=quickMode==2?.93f:1.28f;
            if(quickMode==2&&font.Measure(label,scale/1.5f)>470){
                int start=(int)(Clock.Timestamp/200000% (label.Length+8));
                label=(label+"        "+label).Substring(start);
                int n=0;float width=0;
                while(n<label.Length&&(width+=font.MeasureGlyph(label[n])*scale/1.5f)<470)n++;
                label=label.Substring(0,n);
            }
            Text(label,88,y+7,active?Color32.White:ink,scale);
        }
        Text(quickMode==2?"X Phrases    Y Reactions    B Back":quickMode==1?"A React    X History    Y Phrases    B Back":"A Say    X History    Y Reactions    B Back",76,397,ink,1);
    }
    private void DrawCues(Color32 ink)
    {
        if(!observedCamera)return;
        DrawCue(state.X,state.Z,SocialCue,ink);
#if ANIMALTOWN_ONLINE_PLAY
        var visit=session.Online;
        if(visit==null||onlineActors==null)return;
        for(byte slot=0;slot<3;slot++){
            var human=visit.State.Humans[slot];var actor=onlineActors[slot];
            if(slot==visit.Slot||!human.Present||visit.IsMuted(human.Id)||actor.Instance==null||
                !visit.Connection.TryGetActor(slot,out var sample)||sample.Room!=room)continue;
            DrawCue(actor.X,actor.Z,sample.Social,ink);
        }
#endif
    }
    private void DrawCue(float x,float z,byte cue,Color32 ink)
    {
        if(cue==0||cue>13||!Visible(x,z,1.8f))return;
        var point=SurfacePoint(x,z,2.25f);
        float dx=observedTargetX-observedEyeX,dy=observedTargetY-observedEyeY,dz=observedTargetZ-observedEyeZ;
        float flat=(float)Math.Sqrt(dx*dx+dz*dz),length=(float)Math.Sqrt(flat*flat+dy*dy);
        if(flat<.001f)return;
        float px=point.X-observedEyeX,py=point.Y-observedEyeY,pz=point.Z-observedEyeZ;
        float depth=(dx*px+dy*py+dz*pz)/length;
        if(depth<.1f)return;
        float sx=320+320*(dx*pz-dz*px)/(flat*depth*RenderView.TanY*RenderView.AspectRatio);
        float sy=240-240*(py*flat-dy*(dx*px+dz*pz)/flat)/(length*depth*RenderView.TanY);
        if(sx<58||sx>582||sy<45||sy>430)return;
        int phase=(int)(Clock.Timestamp/220000%3);
        string label=cue==1?(phase==0?".":phase==1?"..":"..."):reactions[cue-2];
        float w=cue==1?44:font.Measure(label,.75f)+24;
        if(cue!=1)sy-=phase*2;
        Rounded(sx-w/2,sy-23,w,31,15,cue==1?TitleArt.Cream:new Color32(232,183,86));
        font.Draw(ui,label,sx-font.Measure(label,.75f)/2,sy-20,ink,.75f);
    }
    private readonly int[] editLines=new int[1002];
    private void DrawEditable(ChatEntry entry,float x,float y,float width,float scale,Color32 ink,int rows)
    {
        string value=entry.Text;float used=0;int line=0,caretLine=0;
        editLines[0]=0;
        for(int i=0;i<value.Length;i++){
            if(value[i]=='\n'){editLines[++line]=i+1;used=0;continue;}
            float advance=font.MeasureGlyph(value[i])*scale;
            if(used+advance>width){editLines[++line]=i;used=0;}
            used+=advance;
        }
        editLines[line+1]=value.Length;
        while(caretLine<line&&editLines[caretLine+1]<=entry.Cursor)caretLine++;
        int first=Math.Max(0,caretLine-rows+1);
        for(int row=first;row<=line&&row<first+rows;row++){
            int start=editLines[row],end=editLines[row+1];
            if(end>start&&value[end-1]=='\n')end--;
            float at=x,left=x,right=x,caret=x;
            for(int i=start;i<end;i++){
                at+=font.MeasureGlyph(value[i])*scale;
                if(i<entry.Start)left=at;
                if(i<entry.End)right=at;
                if(i<entry.Cursor)caret=at;
            }
            if(right>left)ui.FillRectangle(new RectF(left,y,right-left,font.LineHeight(scale)),new Color32(232,183,86));
            font.Draw(ui,value.Substring(start,end-start),x,y,ink,scale);
            if(row==caretLine&&(Clock.Timestamp-blinkStart)%1000000<550000)
                ui.FillRectangle(new RectF(caret,y,2,font.LineHeight(scale)),ink);
            y+=font.LineHeight(scale);
        }
    }
    private bool ControlEnter()
    {
        for(int i=0;i<keyboard.Count;i++)if(keyboard.Code(i)==97&&keyboard.Control(i))return true;
        return false;
    }
    partial void PhysicalEditing(ChatEntry entry,ControllerState pad)
    {
        for(int i=0;i<keyboard.Count;i++){
            if(keyboard.Code(i)==97&&(!entry.Multiline||keyboard.Control(i)))break;
            EditKey(entry,i);
        }
        if(pad.A.WasPressed||pad.X.WasPressed||pad.R.WasPressed)typingUntil=Clock.Timestamp+4000000;
    }
    partial void PhysicalPreview(ChatEntry entry,Color32 ink,ref bool drawn)
    {
        if(!keyboard.Connected)return;
        DrawEditable(entry,53,114,532,.65f,ink,3);drawn=true;
    }
    partial void PhysicalMailAction(ref bool cancel,ref bool submit)
    {
        cancel|=KeyPressed(76);submit|=ControlEnter();
    }
}
