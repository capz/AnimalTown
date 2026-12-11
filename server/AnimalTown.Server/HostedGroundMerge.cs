using System.Text.Json;
using AnimalTown;
using AnimalTown.Online;
using Npgsql;

sealed record GroundConflictOperation(Guid Id, Guid Review, int Cell, string Stamp, bool KeepOnline);

sealed partial class GameDatabase
{
    sealed record GroundDifference(int Cell, GroundItem? Local, GroundItem? Online, bool Fits, bool Conflict,bool KeepLocal,bool StableStamp)
    {
        public int X=>Cell%Town.Width;
        public int Z=>Cell/Town.Width;
        public bool Manual=>Conflict&&!KeepLocal;
        string Contents=>Cell+":"+Signature(Local)+":"+Signature(Online);
        public string Stamp=>StableStamp?Hash(Contents):Hash(Contents+":"+Fits);
        public bool Accepts((string Stamp,bool KeepOnline) choice)
        {
            if(choice.KeepOnline&&!Fits)return false;
            // Legacy receipts encoded capacity in the stamp. Moving to the
            // mandatory review must not forget a confirmed keep-local choice.
            return choice.Stamp==Stamp||StableStamp&&(choice.Stamp==Hash(Contents+":"+Fits)||
                !choice.KeepOnline&&choice.Stamp==Hash(Contents+":"+!Fits));
        }
        static string Signature(GroundItem? item)=>item==null?"empty":string.Join(',',GroundSignature(item));
    }

    static GroundItem? GroundAt(Town town,int x,int z)
    {
        int slot=town.FindGround(x,z);
        return slot<0?null:town.Ground[slot];
    }

    static bool SameGround(GroundItem? a,GroundItem? b)=>a==null?b==null:GroundMatches(b,GroundSignature(a));

    static async Task<List<GroundDifference>> ReadHostedGroundDifferences(NpgsqlConnection c,NpgsqlTransaction t,
        Guid host,GameState local,GameState baseline,GameState online,bool automaticResidents=false)
    {
        // Restrict reconciliation to cells committed by hosted ground edits.
        var differences=new List<GroundDifference>();
        await using var read=Cmd(c,t,"SELECT cell FROM hosted_ground_changes WHERE host=$1 ORDER BY cell",host);
        await using var rows=await read.ExecuteReaderAsync();
        while(await rows.ReadAsync())
        {
            int cell=rows.GetInt32(0),x=cell%Town.Width,z=cell/Town.Width;
            var before=GroundAt(baseline.Town,x,z);var after=GroundAt(online.Town,x,z);var saved=GroundAt(local.Town,x,z);
            if(SameGround(before,after)||saved==null&&after==null&&before?.IsHole==true||saved?.IsHole==true&&after?.IsHole==true)continue;
            int index=local.Town.FindGround(x,z);
            bool independent=!SameGround(saved,before);
            bool needsSlot=index<0||independent&&saved?.IsHole!=true;
            bool fits=after==null||(!needsSlot||local.Town.GroundCount<local.Town.Ground.Length)&&
                !local.AnyGardenContains(x,z)&&TownItemActions.GroundEditFits(local,after.Kind,x,z,index);
            bool conflict=!fits||independent;
            differences.Add(new(cell,saved,after,fits,conflict,automaticResidents&&conflict&&OnlineTownMerge.NewResidentWinsGround(local,baseline,x,z),automaticResidents));
        }
        return differences;
    }

    static async Task<Dictionary<int,(string Stamp,bool KeepOnline)>> GroundChoices(NpgsqlConnection c,NpgsqlTransaction t,
        Guid host,Guid review)
    {
        var choices=new Dictionary<int,(string,bool)>();
        await using var read=Cmd(c,t,"SELECT cell,stamp,keep_online FROM offline_ground_choices WHERE player=$1 AND review=$2",host,review);
        await using var rows=await read.ExecuteReaderAsync();
        while(await rows.ReadAsync())choices.Add(rows.GetInt32(0),(rows.GetString(1),rows.GetBoolean(2)));
        return choices;
    }

    static void MergeHostedGround(GameState local,List<GroundDifference> differences,
        Dictionary<int,(string Stamp,bool KeepOnline)>? choices=null,bool allowPending=false,bool applyAutomatic=true)
    {
        foreach(var difference in differences)
        {
            bool keepOnline=!difference.KeepLocal;
            if(difference.Conflict)
            {
                if(difference.Manual)
                {
                    if(choices==null||!choices.TryGetValue(difference.Cell,out var choice)||!difference.Accepts(choice))
                    {
                        if(allowPending)continue;
                        throw new GameError(409,"ground-conflict-review-required");
                    }
                    keepOnline=choice.KeepOnline;
                }
                else if(!applyAutomatic)continue;
                var displaced=keepOnline?difference.Local:difference.Online;
                if(displaced!=null&&!local.Town.LostAndFound.HoldDisplacedGround(displaced))
                    throw new GameError(409,"resident-review-capacity");
            }
            if(!keepOnline)continue;
            int index=local.Town.FindGround(difference.X,difference.Z);
            if(index>=0)local.Town.RemoveGround(index);
            if(difference.Online is not {} after)continue;
            if(!local.Town.AddGround(after.Item,after.X,after.Z,after.Kind,after.Day,after.Wrapped))
                throw new GameError(409,"resident-review-capacity");
            local.Town.Ground[local.Town.GroundCount-1].Owner=after.Owner;
        }
        local.Town.NotifyObjectsChanged();
    }

    async Task<GameState> ResidentAuditCandidate(NpgsqlConnection c,NpgsqlTransaction t,Guid owner,ResidentReview review,
        GameState hosted,bool applyAutomatic=false)
    {
        var local=review.State();var baseline=await ResidentBaseline(c,t,owner,review);
        var differences=await ReadHostedGroundDifferences(c,t,owner,local,baseline,hosted,automaticResidents:true);
        MergeHostedGround(local,differences,await GroundChoices(c,t,owner,review.Id),allowPending:true,applyAutomatic:applyAutomatic);
        return local;
    }

    public async Task<object> ListGroundConflict(DevicePrincipal device,Guid lease)
    {
        Guid host=device.Player;
        await using var c=await source.OpenConnectionAsync();await using var t=await c.BeginTransactionAsync();
        await LockTown(c,t,host);await RequireActiveDevice(c,t,device);
        var online=(await Load(c,t,host,false)).State;
        await RequirePlacementLease(c,t,device,lease,ReviewDeviceVillager(online,device));
        var upload=await ReadResidentReview(c,t,host);
        bool automatic=await AuditCheckpointMode(c,t,device,lease);
        var differences=await ReadHostedGroundDifferences(c,t,host,upload.State(),await ResidentBaseline(c,t,host,upload),online,automatic);
        var choices=await GroundChoices(c,t,host,upload.Id);
        var pending=differences.FirstOrDefault(d=>d.Manual&&(!choices.TryGetValue(d.Cell,out var choice)||!d.Accepts(choice)));
        await t.CommitAsync();
        static object? View(GroundItem? g)=>g==null?null:new { item=g.Item,kind=g.Kind,hole=g.IsHole,wrapped=g.Wrapped };
        return new { review=upload.Id,entry=pending==null?null:new { pending.Cell,pending.X,pending.Z,pending.Stamp,pending.Fits,
            local=View(pending.Local),online=View(pending.Online) } };
    }

    public async Task<object> DecideGroundConflict(DevicePrincipal device,Guid lease,GroundConflictOperation op)
    {
        if(op.Id==Guid.Empty||op.Review==Guid.Empty||(uint)op.Cell>=Town.Cells||op.Stamp is not {Length:64})
            throw new GameError(400,"invalid-ground-conflict-decision");
        Guid host=device.Player;
        await using var c=await source.OpenConnectionAsync();await using var t=await c.BeginTransactionAsync();
        await LockTown(c,t,host);await RequireActiveDevice(c,t,device);
        string fingerprint=Hash("ground-conflict:"+device.Town+":"+JsonSerializer.Serialize(op));
        if(await ReadPlacementReceipt(c,t,host,op.Id,fingerprint) is JsonElement receipt)return receipt;
        var online=(await Load(c,t,host,false)).State;string villager=ReviewDeviceVillager(online,device);
        await RequirePlacementLease(c,t,device,lease,villager);
        await RequireAuditCheckpointPublished(c,t,device);
        var upload=await ReadResidentReview(c,t,host);
        if(upload.Id!=op.Review)throw new GameError(409,"ground-conflict-changed");
        bool automatic=await AuditCheckpointMode(c,t,device,lease);
        var differences=await ReadHostedGroundDifferences(c,t,host,upload.State(),await ResidentBaseline(c,t,host,upload),online,automatic);
        var selected=differences.Find(d=>d.Cell==op.Cell&&d.Manual);
        if(selected==null||selected.Stamp!=op.Stamp||op.KeepOnline&&!selected.Fits)
            throw new GameError(409,"ground-conflict-changed");
        await using(var write=Cmd(c,t,"""
            INSERT INTO offline_ground_choices(player,review,cell,stamp,keep_online) VALUES($1,$2,$3,$4,$5)
            ON CONFLICT(player,cell) DO UPDATE SET review=excluded.review,stamp=excluded.stamp,keep_online=excluded.keep_online
            """,host,upload.Id,op.Cell,op.Stamp,op.KeepOnline))await write.ExecuteNonQueryAsync();
        if(automatic)await StageAuditCheckpoint(c,t,device,lease,await ResidentAuditCandidate(c,t,host,upload,online),fromResidentReview:true);
        var result=new { cell=op.Cell,keepOnline=op.KeepOnline };
        await WritePlacementReceipt(c,t,host,op.Id,fingerprint,result);
        await RequirePlacementLease(c,t,device,lease,villager);
        await t.CommitAsync();return result;
    }
}
