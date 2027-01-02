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
    private float draftHeight;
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
        if(KeyPressed(97))SubmitChat(entry,chatAdvances!);
    }
    private bool SubmitChat(ChatEntry entry,float[] advances)
    {
        int emote=ReactionIndex(entry.Text);
        var line=TownChat.Submit(state,entry.Text,DebugMenuSettings.Visible&&emote<0);
        if(emote>=0){
            React(emote);
            if(entry.Text.Length==commands[emote].Length){ReleaseChatEntry();screen="world";return true;}
            line=new TownChatLine(TownChatKind.Player,state.Name,entry.Text.Substring(commands[emote].Length+1));
        }
        if(line.Kind==TownChatKind.Error){entry.Status=line.Text;DebugOverlay.WriteLine("ANIMALTOWN CHAT INVALID");return false;}
        if(line.Kind!=TownChatKind.Player&&line.Kind!=TownChatKind.Attend){
            ReleaseChatEntry();screen="world";
            RunDebugCommand(line);return true;
        }
        if(line.Kind==TownChatKind.Player)Remember(entry.Text);
        var speech=new ChatSpeech(line.Text,advances,528/(1.4f/1.5f));
        ReleaseChatEntry();screen="world";Say(line.Speaker,speech.Page(0));
        chatSpeech=speech;chatPage=0;wrappedDialogue=message;
        if(line.Kind==TownChatKind.Attend)attendingVillager=line.Villager;
        // Report routing/pages for native validation, never private text.
        DebugOverlay.WriteLine("ANIMALTOWN CHAT SPEECH actor "+(attendingVillager+1)+" pages "+speech.Count);
        return true;
    }
    // Only the chat command changes this request. Temporarily hide the
    // panel while it would cover the settings rows and their controls.
    private void ApplyStatsVisibility()=>DebugOverlay.PerformanceVisible=session.StatsRequested&&!EditingSettings;
    private void RunDebugCommand(TownChatLine line)
    {
        switch(line.Kind){
            case TownChatKind.Calendar:
            case TownChatKind.Event:Say("Calendar preview",CalendarPreview.Describe(state,JobNow,line));break;
            case TownChatKind.Time:renderDebug.SetTime(line.Value);UpdateDaylight();break;
            case TownChatKind.Season:renderDebug.SetSeason(line.Value);UpdateDaylight();break;
            case TownChatKind.Stats:
                // Session state only. Loading a card or applying unrelated
                // graphics preferences must never turn on the SDK panel.
                session.StatsRequested=line.Value==1;
                ApplyStatsVisibility();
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
            char key=keyboard.Key(i);int code=keyboard.Code(i);
            if(code==8||code==9){QuickOpen(2);return true;}
            if(code>=64&&code<=75){
                if(keyboard.Shift(i)){React(code-64);return true;}
                bool immediate=physicalDraft==null||physicalDraft.Text.Length==0;
                physicalDraft??=new ChatEntry();
                physicalDraft.Replace(phrases[code-64]);changed=true;
                if(!immediate)continue;
                key='\r';
            }
            if(key=='\u001b'){physicalDraft=null;recall=-1;keyboard.Input.CancelRepeat();return true;}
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
            if(physicalDraft==null&&key<' '&&code!=94&&code!=81)continue;
            physicalDraft??=new ChatEntry();
            EditKey(physicalDraft,i);
            changed=true;
        }
        if(changed)LayoutPhysicalDraft(physicalDraft!.Text);
        return changed;
    }
    private const float DraftScale=.85f;
    private void LayoutPhysicalDraft(string text)
    {
        blinkStart=Clock.Timestamp;draftHeight=44;
        float width=0;
        for(int i=0;i<text.Length;i++){
            float advance=font.MeasureGlyph(text[i])*DraftScale;
            if(width+advance>536){draftHeight+=font.LineHeight(DraftScale);width=0;}
            width+=advance;
        }
    }
    private void DrawPhysicalDraft()
    {
        string error=physicalDraft!.Status;
        float y=450-draftHeight;
        DrawEditable(physicalDraft,50,y+11,536,DraftScale,Color32.White,8);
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
        string status=entry.Status.Length!=0?entry.Status:DebugMenuSettings.Visible?"Debug: /attend lowercase-name text":"Y Quick chat    L Case    R Space";
        DrawTextEntry(entry,"Chat",chatSpeakerLabel,chatDraftLayout==null?"":chatDraftLayout.Page(chatDraftLayout.Count-1),"What would you like to say?",status,entry.Status.Length!=0,ink);
    }
}
