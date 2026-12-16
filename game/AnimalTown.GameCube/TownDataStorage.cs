using System;
using AnimalTown;
using Dolphin.Diagnostics;
using Dolphin.Storage;

internal static class TownDataStorage
{
    internal static string Status="";
    internal static bool Pending()
    {
        if(!SaveCards.Enabled)return false;
        try{using var card=SaveCards.Mount();return TownDataDeletion.Pending(new CardArchive(card,new byte[0],new byte[0],SaveCards.Device).Names());}
        catch(Exception){return false;}
    }
    private static bool IsArchive(string name)=>name=="AnimalTown"||name=="AnimalTown2";
    private static bool IsLoose(string name)=>TownDataDeletion.IsTownData(name)||name==TownDataDeletion.Marker||VillagerCardFiles.IsFile(name);
    private static MemoryCard Open(int device)
    {
        if(device!=4&&device!=5)throw new ArgumentOutOfRangeException(nameof(device));
        SaveCards.WaitForMaintenance();
        return MemoryCard.Mount((StorageDevice)device,new MemoryCardIdentity("AMTE","01"));
    }
    private static CardArchive? ReadArchive(MemoryCard card,int device)
    {
        try{return new CardArchive(card,new byte[0],new byte[0],device,initializeArchive:false,directoryOnly:true);}
        // Damaged or undersized containers can still be removed by name.
        catch(System.IO.IOException){return null;}
        catch(ArgumentOutOfRangeException){return null;}
    }
    internal static bool HasData(int device,out ulong serial)
    {
        serial=0;
        try{
            using var card=Open(device);
            serial=card.ReadContainerSerial();
            bool archived=false;
            foreach(var entry in card.GetEntries()){
                if(IsLoose(entry.Name))return true;
                if(IsArchive(entry.Name))archived=true;
            }
            if(!archived)return false;
            var archive=ReadArchive(card,device);
            if(archive==null||archive.PublishedName=="")return true;
            foreach(string name in archive.SharedNames())if(IsLoose(name))return true;
        }catch(Exception){}
        return false;
    }
    internal static bool Delete()=>SaveCards.Enabled&&HasData(SaveCards.Device,out ulong serial)&&Delete(SaveCards.Device,serial);
    internal static bool Delete(int device,ulong serial)
    {
        string slot=device==5?"Slot B":"Slot A";
        try{
            using var card=Open(device);
            if(card.ReadContainerSerial()!=serial){Status="Card changed. Check "+slot+" and try again.";return false;}
            var archive=ReadArchive(card,device);
            string active=archive?.PublishedName??"";
            // Remove stale copies before the authoritative container. Deleting
            // that file removes both save banks at once, even on a full card.
            // Never require migration, a valid save, or a new journal entry.
            foreach(var entry in card.GetEntries())
                if(IsArchive(entry.Name)&&entry.Name!=active||SplitSaveCodec.IsFile(entry.Name))card.Delete(entry.Name);
            if(archive!=null&&archive.HasArchivedSettings)archive.EraseTownKeepingSettings();
            else if(active!=""){card.Delete(active);active="";}
            foreach(var entry in card.GetEntries())if(IsLoose(entry.Name))card.Delete(entry.Name);
            foreach(var entry in card.GetEntries())
                if(IsLoose(entry.Name)||IsArchive(entry.Name)&&entry.Name!=active)throw new System.IO.IOException("Town files remain");
            Status="Town and villagers deleted from "+slot+".";
            DebugOverlay.WriteLine("ANIMALTOWN TOWN DATA DELETED");return true;
        }catch(Exception){Status="Deletion incomplete. Check "+slot+", then try again.";return false;}
    }
}
