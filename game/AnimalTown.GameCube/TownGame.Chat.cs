using AnimalTown;
using Dolphin.Graphics;
using Dolphin.Input;
using Dolphin.Timing;
using Dolphin.Diagnostics;

internal sealed partial class TownGame
{
    private ChatEntry? chatEntry;
    private float[]? chatAdvances;
    private ChatSpeech? chatDraftLayout,chatSpeech;
    private string chatDraft="",chatSpeakerLabel="";
    private int chatPage,attendingVillager=-1;

    private readonly PhysicalKeyboard keyboard=new PhysicalKeyboard();
    private ChatEntry? physicalDraft;
    private string physicalLines="";
    private float draftHeight,caretX;
    private long blinkStart;

    private float[] ChatWidths()
    {
        var widths=new float[95];
        for(int i=0;i<95;i++)widths[i]=font.MeasureGlyph((char)(32+i));
        return widths;
    }
    private void OpenChat()
    {
        chatEntry=new ChatEntry();chatAdvances=ChatWidths();
        chatSpeakerLabel="Speaking as "+state.Name;
        chatDraft="";chatDraftLayout=null;screen=ChatEntry.Screen;
        DebugOverlay.WriteLine("ANIMALTOWN CHAT OPEN");
    }
    private void ReleaseChatEntry()
    {chatEntry=null;chatAdvances=null;chatDraftLayout=null;chatDraft="";chatSpeakerLabel="";}
    private void ClearChatAttention()
    {
        attendingVillager=-1;
        if(!renderDebug.ForceAttention)attention.Dispose();
    }
    private void ClearChatPresentation(){chatSpeech=null;chatPage=0;ClearChatAttention();}
    private void ChatInput(ControllerState pad)
    {
        var entry=chatEntry!;
        if(pad.B.WasPressed){screen="world";ReleaseChatEntry();return;}
        if(pad.Start.WasPressed){SubmitChat(entry,chatAdvances!);return;}
        KeyboardInput(entry,ChatEntry.Screen,pad);
    }
    private bool SubmitChat(ChatEntry entry,float[] advances)
    {
        var line=TownChat.Submit(state,entry.Text,DebugMenuSettings.Visible);
        if(line.Kind==TownChatKind.Error){entry.Status=line.Text;DebugOverlay.WriteLine("ANIMALTOWN CHAT INVALID");return false;}
        if(line.Kind!=TownChatKind.Player&&line.Kind!=TownChatKind.Attend){
            ReleaseChatEntry();screen="world";
            RunDebugCommand(line);return true;
        }
        var speech=new ChatSpeech(line.Text,advances,528/(1.4f/1.5f));
        ReleaseChatEntry();screen="world";Say(line.Speaker,speech.Page(0));
        chatSpeech=speech;chatPage=0;wrappedDialogue=message;
        if(line.Kind==TownChatKind.Attend)attendingVillager=line.Villager;
        // Report routing/pages for native validation, never private text.
        DebugOverlay.WriteLine("ANIMALTOWN CHAT SPEECH actor "+(attendingVillager+1)+" pages "+speech.Count);
        return true;
    }
    private void RunDebugCommand(TownChatLine line)
    {
        switch(line.Kind){
            case TownChatKind.Time:renderDebug.SetTime(line.Value);UpdateDaylight();break;
            case TownChatKind.Season:renderDebug.SetSeason(line.Value);UpdateDaylight();break;
            case TownChatKind.Stats:
                if(debugConfig.SdkPerformanceOverlay!=(line.Value==1))
                    debugConfig.Adjust(DevConfig.SdkPerformanceIndex,1);
                DebugOverlay.PerformanceVisible=debugConfig.SdkPerformanceOverlay;
                break;
            case TownChatKind.Cloud:
            case TownChatKind.Network:
                if(townHealth==null)Say("Debug","Network check unavailable.");
                else townHealth.Diagnose(line.Kind==TownChatKind.Network);
                break;
            case TownChatKind.Home:EnterDebugHome();break;
            case TownChatKind.Cash:
                int added=state.GiveMoney(1000,true);
                Say("Debug",added==0?"Your wallet is full.":"Added "+UiFont.Money(added)+". Wallet: "+UiFont.Money(state.Wallet)+".");
                break;
            case TownChatKind.Helipad:OpenTravel();break;
            case TownChatKind.Shop:screen="store";selected=0;break;
            case TownChatKind.Koban:OpenLostProperty(true);break;
        }
    }

    private void EnterDebugHome()
    {
        if(state.Visiting||!state.HousePlaced){Say("Debug","No home here.");return;}
        int building=BuildingWorld.PlayerBuilding(state.ActiveProfile);
        if(!buildings.Ready(state.BuildingTypes[building])){Say("Debug","Home unavailable.");return;}
        var prior=BuildingWorld.Location(state,0);
        BuildingWorld.Entrance(state,building,out float x,out float z);
        BuildingWorld.SetLocation(state,0,new ActorLocation(0,x,z+.5f,(float)Math.PI));
        if(!villagers.Doors.Request(state,0,building)){
            BuildingWorld.SetLocation(state,0,prior);
            Say("Debug","The doorway is busy.");return;
        }
        faceX=0;faceZ=-1;facingYaw=state.Facing=(float)Math.PI;
        waterInspection=0;cliffPreview=false;indoorCamera.Reset();
    }

    private bool PhysicalChatInput(bool hosted=false)
    {
        bool changed=false;
        for(int i=0;i<keyboard.Count;i++){
            char key=keyboard.Key(i);
            if(key=='\u001b'){physicalDraft=null;return true;}
            if(key=='\r'){
                if(physicalDraft==null||physicalDraft.Text.Length==0){
                    physicalDraft??=new ChatEntry();
                    changed=true;
                    continue;
                }
                if(changed)LayoutPhysicalDraft(physicalDraft.Text);
#if ANIMALTOWN_ONLINE_PLAY
                if(hosted){SendOnlineChat(physicalDraft);return true;}
#endif
                if(SubmitChat(physicalDraft,ChatWidths()))physicalDraft=null;
                return true;
            }
            if(key=='\b'){
                if(physicalDraft==null)continue;
                physicalDraft.Erase();
            }else{
                physicalDraft??=new ChatEntry();
                if(!physicalDraft.Append(key))continue;
            }
            changed=true;
        }
        if(changed)LayoutPhysicalDraft(physicalDraft!.Text);
        return changed;
    }
    private const float DraftScale=.85f;
    private void LayoutPhysicalDraft(string text)
    {
        // Preserve spaces at the caret, including at a wrap boundary.
        blinkStart=Clock.Timestamp;
        physicalLines="";draftHeight=44;caretX=0;
        int start=0;
        for(int i=0;i<text.Length;i++){
            float advance=font.MeasureGlyph(text[i])*DraftScale;
            if(caretX+advance>536){
                physicalLines+=text.Substring(start,i-start)+"\n";
                draftHeight+=font.LineHeight(DraftScale);
                start=i;caretX=0;
            }
            caretX+=advance;
        }
        physicalLines+=text.Substring(start);
    }
    private void DrawPhysicalDraft()
    {
        string error=physicalDraft!.Status;
        float y=450-draftHeight;
        font.Draw(ui,physicalLines,50,y+11,Color32.White,DraftScale);
        if((Clock.Timestamp-blinkStart)%1000000<550000)
            ui.FillRectangle(new RectF(51+caretX,417,2,21),TitleArt.Leaf);
        if(error.Length>0){
            Panel(32,y-44,Math.Min(576,font.Measure(error,.72f)+36),38);
            font.Draw(ui,error,50,y-35,new Color32(166,65,49),.72f);
        }
    }
    private bool NextChatPage()
    {
        if(chatSpeech==null||chatPage+1>=chatSpeech.Count)return false;
        message=chatSpeech.Page(++chatPage);wrappedDialogue=message;typeAt=0;voiceTick=0;dialogueVoice.Begin();return true;
    }
    private void DrawChat(Color32 ink)
    {
        var entry=chatEntry!;
        if(chatDraft!=entry.Text){chatDraft=entry.Text;chatDraftLayout=new ChatSpeech(chatDraft,chatAdvances!,534/(1.2f/1.5f));}
        string status=entry.Status.Length!=0?entry.Status:DebugMenuSettings.Visible?"Debug: /attend lowercase-name text":"L switches letter case. R adds a space.";
        DrawTextEntry(entry,"Chat",chatSpeakerLabel,chatDraftLayout==null?"":chatDraftLayout.Page(chatDraftLayout.Count-1),"What would you like to say?",status,entry.Status.Length!=0,ink);
    }
}
