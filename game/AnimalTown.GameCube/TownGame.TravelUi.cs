using System;
using AnimalTown;
using AnimalTown.Jobs;
using Dolphin.Graphics;
using Dolphin.Input;
using Dolphin.Timing;

internal sealed partial class TownGame
{
    internal const int TravelRestart=27;
    internal const int TravelQuit=30;
    internal const int NpcVisitCheckpointRestart=29;
    internal bool TravelRestartRequested {get;private set;}
#if ANIMALTOWN_ONLINE_PAIRING
    internal const int OnlinePairingRestart=28;
    internal bool OnlinePairingRequested {get;private set;}
    private bool CanLinkOnline=>travelAction==0&&SaveCards.Enabled&&session.Loaded&&state.Town.Jobs.Initialized;
#endif
    private int travelChoice,travelAction,travelFrom,travelTo;
    private string travelHome="",travelDestination="",travelStatus="",travelFromName="",travelToName="";
    private bool travelReady;
    private void OpenTravel()
    {
        ResetJobConversation();travelChoice=0;travelAction=state.Town.Jobs.NpcMove.Pending?4:state.Town.Jobs.Trip.Pending&&!state.Visiting?2:state.Visiting?1:0;
#if ANIMALTOWN_ONLINE_PAIRING
        // Do not probe a second memory card just to enter online play.
        if(travelAction==0){screen="travel-mode";return;}
#endif
        screen="travel-menu";RefreshTravel();
    }
    private void RefreshTravel()
    {
        travelReady=false;
        try{
            var cards=OfflineTravelCards.Preview(state,banner,icon);
            session.NoteVisitRoute(cards);
            travelHome=(cards.HomeDevice==4?"Slot A":"Slot B")+" · Town "+cards.Home.Seed;
            travelDestination=(cards.DestinationDevice==4?"Slot A":"Slot B")+" · Town "+cards.Destination.Seed;
            travelFromName=cards.Home.NpcName(travelFrom);travelToName=cards.Destination.NpcName(travelTo);
            travelStatus=travelAction==1?"Bring your pockets and errands home.":travelAction==2||travelAction==4?"Both towns match. Continue the recorded handoff.":"Your home villager stays away until you return.";
            travelReady=true;
        }catch(Exception e){travelStatus=e.Message??"Check both town cards and recheck.";}
    }
    private void ExecuteTravel()
    {
        if(!travelReady)return;
        bool fly=travelAction==0||travelAction==1;
        float boardX=0,boardZ=0;
        if(fly&&!HelipadSite.TryArrival(state,out boardX,out boardZ)){travelStatus="Clear the grass in front of the helipad before boarding.";screen="travel-menu";return;}
        SaveFromMenu(afterTravelSave:()=>{
            session.QueueTravel(travelAction,state.ActiveProfile,travelFrom,travelTo,JobNow);
            if(fly){StartHelipadFlight(boardX,boardZ);return;}
            screen="travel-busy";TravelRestartRequested=true;
        });
    }
    private bool TravelInput(ControllerState p)
    {
        if(!screen.StartsWith("travel-"))return false;
        if(screen=="travel-recovery"){
            if(p.B.WasPressed||Press(p)){ExitToTitle=true;}return true;
        }
        if(screen=="travel-busy")return true;
        if(p.B.WasPressed){
            if(screen=="travel-confirm"){screen="travel-menu";return true;}
#if ANIMALTOWN_ONLINE_PAIRING
            if(screen=="travel-menu"&&travelAction==0){OpenTravel();return true;}
#endif
            screen="world";return true;
        }
        int dir=jobNavigation.Read(screen,0,p.Stick.X,p.Stick.Y,(int)p.PressedButtons,Clock.Timestamp,true);
#if ANIMALTOWN_ONLINE_PAIRING
        if(screen=="travel-mode"){
            if(dir==MenuNavigation.Up||dir==MenuNavigation.Down)travelChoice=1-travelChoice;
            if(p.Z.WasPressed)travelChoice=1;
            if(!Press(p)&&!p.Z.WasPressed)return true;
            if(travelChoice==0){screen="travel-menu";RefreshTravel();}
            else if(CanLinkOnline)SaveFromMenu(afterTravelSave:()=>OnlinePairingRequested=true);
            return true;
        }
        if(screen=="travel-menu"&&CanLinkOnline&&p.Z.WasPressed){SaveFromMenu(afterTravelSave:()=>OnlinePairingRequested=true);return true;}
#endif
        if(p.X.WasPressed){RefreshTravel();return true;}
        if(screen=="travel-moving"){
            int residents=Town.LocalResidentCount;
            if(dir==MenuNavigation.Up)travelFrom=(travelFrom+residents-1)%residents;if(dir==MenuNavigation.Down)travelFrom=(travelFrom+1)%residents;
            if(dir==MenuNavigation.Left)travelTo=(travelTo+residents-1)%residents;if(dir==MenuNavigation.Right)travelTo=(travelTo+1)%residents;
            if(dir!=0)RefreshTravel();if(Press(p)&&travelReady){travelAction=3;screen="travel-confirm";travelChoice=0;}return true;
        }
        if(dir==MenuNavigation.Up||dir==MenuNavigation.Down)travelChoice=1-travelChoice;
        if(screen=="travel-confirm"){
            if(Press(p)){if(travelChoice==1)ExecuteTravel();else screen="travel-menu";}return true;
        }
        if(p.Y.WasPressed&&travelReady&&!state.Town.Jobs.NpcMove.Pending){screen="travel-moving";return true;}
        if(Press(p)){if(travelChoice==1){screen="world";return true;}if(travelReady){screen="travel-confirm";travelChoice=0;}else RefreshTravel();}return true;
    }
    private bool DrawTravelUi(Color32 ink)
    {
        if(!screen.StartsWith("travel-"))return false;
#if ANIMALTOWN_ONLINE_PAIRING
        if(screen=="travel-mode"){
            Panel(95,108,450,265);Heading("Helipad",117,128,ink,1.18f);
            for(int i=0;i<2;i++){
                int y=176+i*66;
                if(i==travelChoice)Rounded(114,y,412,60,13,new Color32(221,231,188));
                Strong(i==0?"Local":"Online",129,y+5,ink,1.1f);
                Text(i==0?"Visit the town on the card in "+(SaveCards.Device==4?"Slot B.":"Slot A."):
                    CanLinkOnline?"Visit friendly towns or open your gate.":"Save your home town on a card first.",129,y+32,ink,.91f);
            }
            Text("Up / Down: choose   A: select   B: back",118,331,ink,.96f);
            return true;
        }
#endif
        Panel(95,108,450,265);Heading(travelAction==1?"Return home":travelAction>=2?"Continue your trip":"Visit another town",117,128,ink,1.18f);
        Text("Home: "+travelHome,118,177,ink,1.05f);Text("Destination: "+travelDestination,118,205,ink,1.05f);
        string info=screen=="travel-moving"||travelAction==3?travelFromName+" moves away. "+travelToName+" moves here. Both keep their identities and friendships.":travelStatus;
        Text(saveStatusText.Get(info),118,243,ink,1.02f);
        if(screen=="travel-busy")return true;
        if(screen=="travel-recovery"){Text("A / B: return to title to recover",118,331,ink,1.05f);return true;}
        if(screen=="travel-moving"){Text("Up/Down: home   Left/Right: destination",118,310,ink,.95f);Text("A: confirm move   X: recheck   B: back",118,340,ink,.95f);return true;}
        bool confirm=screen=="travel-confirm";
        for(int i=0;i<2;i++){float x=118+i*210;if(i==travelChoice)Rounded(x-4,313,202,29,13,new Color32(221,231,188));Text(confirm?(i==0?"Back":"Confirm"):(i==0?travelReady?"Continue":"Recheck":"Back"),x+12,317,ink,1.1f);}
        string controls="X: recheck   Y: move villagers";
#if ANIMALTOWN_ONLINE_PAIRING
        if(CanLinkOnline)controls="X: recheck   Y: move villagers   Z: online";
#endif
        if(!confirm)Text(controls,118,351,ink,.9f);
        return true;
    }
}
