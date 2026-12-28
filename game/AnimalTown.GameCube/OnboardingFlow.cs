using System;
using System.Threading.Tasks;
using AnimalTown;
using Dolphin.Input;
using Dolphin.Timing;

// Each view lives in its own frame/scope. No introductory UI survives the
// return to the town loader, including when revisiting identity from the plot.
internal static class OnboardingFlow
{
    internal const int ToLook=1,ToReview=2,ToTitle=3;
    internal static bool Run(DevConfig config,TownSession session)
    {
        int phase=ToLook;bool lookFirst=false;
        while(true){
            if(phase==ToLook){
                if(!Identity(session,lookFirst,config.TextureFreeBuildings))return false;
                Retire();phase=0;
            }
            if(phase==0){
                int next=Program.RunSession(config,session);
                // The complete preview, including its model/terrain locals,
                // has unwound before any image-based setup view is allocated.
                Retire();
                if(next==ToTitle)return false;
                if(next==ToLook){lookFirst=true;phase=ToLook;continue;}
                phase=ToReview;
            }
            if(phase==ToReview){
                bool saved=Review(session);Retire();
                if(saved)return true;
                phase=0;
            }
        }
    }
    private static void Retire()
    {LoadingScreen.Finish();TextureCache.TrimUnused();AnimalTown.GameCube.NativeTexturePages.Collect();}
    private static bool Review(TownSession session)
    {
        var state=session.State;int species=state.Species,slot=state.Palette;string name=state.Name,town=state.Town.Name;
        using var view=new OnboardingUi(OnboardingUi.Review,species);string error="";
        bool daylightShortcut=!session.Loaded&&!session.Damaged;
        while(true){
            view.DrawReview(species,slot,name,town,error,false,daylightShortcut);RuntimeOptions.Wait();Controller.Update();var p=Controller.GetState(0);
            if(daylightShortcut&&p.X.WasPressed){EditDaylight(view,state.Town);continue;}
            if(p.B.WasPressed){
                int x=state.Town.HouseX,z=state.Town.HouseZ;session.Draft!.ClearHome();
                state.X=x+3.5f;state.Z=z+TownGame.PlotCursorDepth(state)+.5f;return false;
            }
            if(p.A.WasPressed){
                if(!SaveCards.Enabled)return session.SaveOnboarding();
                // Only draw the captured review fields while the worker owns the draft.
                string warning="Keep the memory card in "+SaveCards.Slot+".";
                var save=Task.Run(()=>session.SaveOnboarding());
                try{
                    do{
                        view.DrawReview(species,slot,name,town,warning,true,daylightShortcut);
                        RuntimeOptions.Wait();
                    }while(!save.IsCompleted);
                }finally{
                    // Even a render error must not strand the mounted card.
                    while(!save.IsCompleted)RuntimeOptions.Wait();
                }
                if(save.GetAwaiter().GetResult())return true;
                error=session.OnboardingSaveError;
            }
        }
    }
    private static void EditDaylight(OnboardingUi view,Town town)
    {
        var menu=new DaylightLocationMenu();menu.Open(town.DaylightLocation);
        var navigation=new MenuNavigation();var clock=new TownClock();long nextRead=Clock.Timestamp;
        while(true){
            long now=Clock.Timestamp;
            if(now>=nextRead){clock.Update(NativeCalendar.ReadClock());nextRead=now+1000000;}
            menu.Prepare(clock);view.DrawDaylightLocation(menu);
            RuntimeOptions.Wait();Controller.Update();var p=Controller.GetState(0);
            if(p.B.WasPressed)return;
            menu.Move(navigation.Read(DaylightLocationMenu.Screen,0,p.Stick.X,p.Stick.Y,(int)p.PressedButtons,Clock.Timestamp,true));
            if(p.A.WasPressed){town.DaylightLocation=menu.Location;return;}
        }
    }
    private static bool Identity(TownSession session,bool lookFirst,bool textureFreeBuildings)
    {
        var draft=session.Draft??throw new InvalidOperationException("Missing onboarding draft");
        var state=draft.State;
        bool founding=draft.FoundingTown;
        var physical=new PhysicalKeyboard();long lastSample=Clock.Timestamp;
        var name=new NameKeyboard(draft.IsNewProfile&&!lookFirst?"":state.Name);
        var destination=new NameKeyboard(draft.Destination);
        int stage=lookFirst?OnboardingUi.Look:OnboardingUi.Name;
        using var view=new OnboardingUi(stage,state.Species,textureFreeBuildings,state.Town.Day);
        var navigation=new MenuNavigation();
        bool exit=false,discard=false;
        string message="";
        int previousStage=-1;
        while(true){
            if(stage!=previousStage){
                message="";
                view.PrepareStage(stage,state,founding);
                previousStage=stage;
            }
            var input=stage==OnboardingUi.Destination?destination:name;
            if(stage==OnboardingUi.Look)view.DrawLook(state.Name,state.Species);
            else if(stage==OnboardingUi.Tint)view.DrawTint(state.Name,state.Species,state.Palette);
            else view.DrawCounter(stage,input,state,exit,discard,message);
            RuntimeOptions.Wait();Controller.Update();var p=Controller.GetState(0);
            long now=Clock.Timestamp;physical.Poll((int)Math.Clamp((now-lastSample)/1000,0L,100L));lastSample=now;
            bool acceptName=false,backName=false;
            if(!exit&&(stage==OnboardingUi.Name||stage==OnboardingUi.Destination)){
                for(int i=0;i<physical.Count;i++){
                    char c=physical.Key(i);
                    if(c=='\r'){acceptName=true;break;}
                    if(c=='\u001b'){backName=true;break;}
                    if(c=='\b'){input.Erase();message="";}
                    else if(c>=' ')message=input.Insert(c)?"":"Use the keys shown below.";
                }
            }
            int direction=navigation.Read(exit?"onboard-exit":"onboard",stage,p.Stick.X,p.Stick.Y,(int)p.PressedButtons,Clock.Timestamp,true);
            bool confirm=p.A.WasPressed||p.Start.WasPressed;
            bool previous=direction==MenuNavigation.Left||direction==MenuNavigation.Up;
            if(exit){
                if(direction!=0)discard=!previous;
                if(p.B.WasPressed)exit=false;
                else if(confirm){if(discard)return false;exit=false;}
                continue;
            }
            if(p.B.WasPressed||backName){
                if(stage==OnboardingUi.Name){exit=true;discard=false;}
                else if(stage==OnboardingUi.Tint)stage=OnboardingUi.Look;
                else if(stage==OnboardingUi.Farewell)stage=VillagerTints.Mask(state.Species)>1?OnboardingUi.Tint:OnboardingUi.Look;
                else if(stage==OnboardingUi.Destination||!founding)stage=OnboardingUi.Name;
                else stage=OnboardingUi.Destination;
                continue;
            }
            if(stage==OnboardingUi.Name||stage==OnboardingUi.Destination){
                if(direction==MenuNavigation.Left)input.Move(-1,0);
                if(direction==MenuNavigation.Right)input.Move(1,0);
                if(direction==MenuNavigation.Up)input.Move(0,-1);
                if(direction==MenuNavigation.Down)input.Move(0,1);
                if(p.A.WasPressed){input.Type();message="";}
                if(p.X.WasPressed){input.Erase();message="";}
                if(!p.Start.WasPressed&&!acceptName)continue;
                if(stage==OnboardingUi.Name){
                    if(!draft.SetName(input.Entry)){message="Please enter your name.";continue;}
                    stage=founding?OnboardingUi.Destination:OnboardingUi.Look;
                }else{
                    if(!draft.SetDestination(input.Entry)){message="Please enter a town name.";continue;}
                    stage=OnboardingUi.Arrival;
                }
            }else if(stage==OnboardingUi.Arrival){
                if(confirm)stage=OnboardingUi.Look;
            }else if(stage==OnboardingUi.Look){
                if(direction!=0){
                    draft.SetSpecies((state.Species+(previous?-1:1)+VillagerSpecies.Count)%VillagerSpecies.Count);
                    view.PrepareLook(state.Species);
                }
                if(confirm){
                    int mask=VillagerTints.Mask(state.Species);
                    draft.SetTint(state.Palette,mask);
                    stage=mask>1?OnboardingUi.Tint:OnboardingUi.Farewell;
                }
            }else if(stage==OnboardingUi.Tint){
                int mask=VillagerTints.Mask(state.Species);
                if(direction!=0)draft.SetTint(TintPalette.Next(mask,state.Palette,previous?-1:1),mask);
                if(confirm)stage=OnboardingUi.Farewell;
            }else if(confirm)return true;
        }
    }
}
