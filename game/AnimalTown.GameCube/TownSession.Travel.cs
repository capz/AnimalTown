using System;
using System.IO;
using AnimalTown;
using Dolphin.Diagnostics;

internal sealed partial class TownSession
{
    internal readonly HelipadFlight Flight=new HelipadFlight();

    internal void PrepareLanding()
    {
        if (Flight.Phase != FlightPhase.Cruise) return;
        if (!HelipadSite.TryArrival(State, out float x, out float z))
        {
            Flight.Cancel();
            LoadingScreen.Finish();
            return;
        }
        Flight.SetSite(State.Town.Helipad);
        BuildingWorld.SetLocation(State, 0, new ActorLocation(0, x, z, 0));
        DebugOverlay.WriteLine("ANIMALTOWN FLIGHT DESTINATION " + State.Town.Seed);
    }

    internal bool CompleteTravel()
    {
        // RunSession has disposed/unwound its models, terrain, UI and temporary
        // roots. Full-card validation gets the same budget as startup recovery.
        LoadingScreen.Draw();TextureCache.TrimUnused();AnimalTown.GameCube.NativeTexturePages.Collect();
        try{
            using var cards=new OfflineTravelCards(State,File.ReadAllBytes(ContentPaths.Asset("savebanner.rgb5a3")),File.ReadAllBytes(ContentPaths.Asset("saveicon.rgb5a3")));
            var result=cards.Execute(travelAction,travelProfile,travelFrom,travelTo,travelAt);cards.SelectResult(result);
            if(travelAction<3)result=ReconcileNpcVisits(cards,result,travelAt);
            AdoptTravel(result);
            PrepareLanding();
            TravelError="";return true;
        }catch(Exception error){Flight.Cancel();LoadingScreen.Finish();TravelError=error.Message??"Trip interrupted. Keep both town cards.";DebugOverlay.WriteLine("ANIMALTOWN TRAVEL RECOVERY "+TravelError);var saved=Load();if(saved.Loaded&&saved.State.Town.Jobs.TownId==State.Town.Jobs.TownId){State=saved.State;Loaded=true;}return false;}
        finally{LoadingScreen.EndWrite();}
    }
}
