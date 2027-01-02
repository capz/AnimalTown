using System;
using System.Threading.Tasks;
using AnimalTown;
using Dolphin.Diagnostics;

// One explicit save owns the card from mount through close. The application
// keeps drawing the town but holds gameplay still until it observes completion.
internal sealed class MenuCardSave
{
    internal readonly bool Quit;
    internal readonly Action? AfterTravelSave;
    private readonly Task work;
    private bool didWrite,movedVillagers;
    private byte[]? footsteps,commit;
    private ulong serial;
    private int deferred;
    internal string Phase {get;private set;}="mount";
    internal bool Completed=>work.IsCompleted;

    internal MenuCardSave(GameState state,byte[] banner,byte[] icon,bool quit,Action? afterTravelSave)
    {
        Quit=quit;
        AfterTravelSave=afterTravelSave;
        work=Task.Run(()=>Write(state,banner,icon));
    }

    private void Write(GameState state,byte[] banner,byte[] icon)
    {
        bool travel=AfterTravelSave!=null;
        using(var card=SaveCards.Mount())
        {
            Phase="save set";
            var storage=new CardSaveStorage(card,banner,icon,SaveCards.Device,state,preserveVillagerLayout:travel,cacheBlocks:!travel);
            var cache=new SaveReadCache(storage);
            var repository=new SaveRepository(cache);
            if(travel){
                Phase="travel checkpoint";
                CardSaveStorage.SaveTravelCheckpoint(repository,state);
            }else{
                repository.SaveFromMenu(state);
                Phase="villager card layout";

                // Freeze the overlay before gameplay resumes. No background
                // task will hold a reference to the live town or this mount.
                if(state.Town.TownLinkCode.Length!=0)try{
                    serial=card.ReadContainerSerial();
                    commit=cache.Read(SplitSaveCodec.FileName(SplitSaveCodec.Commit,0));
                    deferred=storage.StagedVillagers;
                    footsteps=FootstepCheckpoint.Capture(state);
                }catch(Exception e){DebugOverlay.WriteLine("ANIMALTOWN FOOTSTEPS SKIPPED "+e.Message);}
                movedVillagers=storage.UpdateVillagerFiles(state,deferred);
                storage.MigrateSettings();
            }
            didWrite=repository.DidWrite;
            Phase="close";
        }
    }

    internal void QueueMaintenance(byte[] banner,byte[] icon)
    {
        if(commit!=null&&(footsteps!=null||deferred!=0))
            SaveCards.QueueMaintenance(serial,commit,deferred,footsteps,banner,icon);
    }

    internal string Finish()
    {
        work.GetAwaiter().GetResult();
        return !didWrite&&!movedVillagers?"No changes to save.":"Progress saved.";
    }
}
