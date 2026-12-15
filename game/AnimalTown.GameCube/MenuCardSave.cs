using System;
using System.Threading.Tasks;
using AnimalTown;
using Dolphin.Diagnostics;
using Dolphin.Timing;

// One explicit save owns the card from mount through close. The application
// keeps drawing the town but holds gameplay still until it observes completion.
internal sealed class MenuCardSave
{
    internal readonly bool Quit;
    internal readonly Action? AfterTravelSave;
    private readonly Task work;
    private readonly long started=Clock.Timestamp;
    private long mountAt,saveAt,closeAt,closedAt;
    private int records,bytes,reads,hits;
    private bool movedVillagers;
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
        mountAt=Clock.Timestamp;
        using(var card=SaveCards.Mount())
        {
            Phase="save set";
            saveAt=Clock.Timestamp;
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
            records=repository.LastWrittenRecords;
            bytes=repository.LastWrittenBytes;
            reads=cache.PhysicalReads;
            hits=cache.CacheHits;
            Phase="close";
            closeAt=Clock.Timestamp;
        }
        closedAt=Clock.Timestamp;
    }

    internal void QueueMaintenance(byte[] banner,byte[] icon)
    {
        if(commit!=null&&(footsteps!=null||deferred!=0))
            SaveCards.QueueMaintenance(serial,commit,deferred,footsteps,banner,icon);
    }

    internal string Finish(int frames)
    {
        work.GetAwaiter().GetResult();
        DebugOverlay.WriteLine("SAVE: "+records+" records / "+bytes+" bytes");
        DebugOverlay.WriteLine("SAVE I/O: "+((closeAt-saveAt)/1000)+" ms / "+reads+" reads / "+hits+" cached reads");
        DebugOverlay.WriteLine("ANIMALTOWN SAVE TOTAL: "+((closedAt-started)/1000)+" ms / prepare "+((mountAt-started)/1000)
            +" / mount "+((saveAt-mountAt)/1000)+" / save "+((closeAt-saveAt)/1000)
            +" / close "+((closedAt-closeAt)/1000)+" / frames "+frames+" / quit "+(Quit?1:0));
        return records==0&&!movedVillagers?"No changes to save.":"Progress saved.";
    }
}
