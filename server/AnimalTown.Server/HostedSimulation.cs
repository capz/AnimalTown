using AnimalTown;
using AnimalTown.Jobs;
using Npgsql;

// Scheduled processing continues while the owner's console is off. Every
// mutation still takes the same town/player locks as gameplay commands.
sealed class HostedSimulation(GameDatabase database,LiveTownTransport transport,ILogger<HostedSimulation> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var ticks=new PeriodicTimer(TimeSpan.FromSeconds(1));
        long nextNpcPass=0;
        try
        {
            while(await ticks.WaitForNextTickAsync(stop))
            {
                try
                {
                    long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    if(database.HostedNpcVisitsEnabled&&now>=nextNpcPass)
                    {
                        nextNpcPass=now+15;
                        try { await database.AdvanceHostedNpcVisits(stop); }
                        catch(Exception error)when(!stop.IsCancellationRequested)
                        {logger.LogWarning(error,"Hosted NPC visit pass deferred");}
                    }
                    await database.AdvanceHostedTowns(transport.WorkerId,stop);
                    int deferred=await database.DeliverHostedMail(transport.WorkerId,stop);
                    if(deferred>0)logger.LogDebug("Hosted scheduled mail deferred after {FailureCount} failed attempts",deferred);
                }
                catch(OperationCanceledException)when(stop.IsCancellationRequested){break;}
                catch(Exception error){logger.LogDebug("Hosted scheduled work deferred after {FailureType}",error.GetType().Name);}
            }
        }
        catch(OperationCanceledException)when(stop.IsCancellationRequested){}
    }
}

sealed partial class GameDatabase
{
    internal async Task AdvanceHostedTowns(Guid worker,CancellationToken stop)
    {
        var opened=new List<(Guid Host,Guid Gate)>();
        await using(var c=await source.OpenConnectionAsync(stop))
        await using(var read=Cmd(c,null,"""
            SELECT g.host,g.generation FROM gates g JOIN initial_town_imports i ON i.player=g.host
            LEFT JOIN hosted_towns h ON h.host=g.host
            WHERE g.expires>clock_timestamp() AND (h.host IS NULL OR h.worker=$1 OR h.expires<=clock_timestamp())
            ORDER BY coalesce(h.simulated_at,0),g.host LIMIT 32
            """,worker))
        await using(var rows=await read.ExecuteReaderAsync(stop))while(await rows.ReadAsync(stop))opened.Add((rows.GetGuid(0),rows.GetGuid(1)));
        foreach(var entry in opened)
        {
            stop.ThrowIfCancellationRequested();
            uint epoch;
            try { epoch=await ClaimHostedTown(entry.Host,entry.Gate,worker); }
            catch(GameError error)when(error.Status==503){continue;}
            await using var c=await source.OpenConnectionAsync(stop);await using var t=await c.BeginTransactionAsync(stop);
            var commerceHomes=HostedNpcVisitsEnabled?await FindHostedNpcCommerceHomes(c,t,entry.Host,stop):[];
            foreach(var participant in commerceHomes.Append(entry.Host).Order())await LockTown(c,t,participant);
            await RequireHostedWriter(c,t,new(entry.Host,entry.Host,Guid.Empty,Guid.Empty,worker,epoch,null!));
            long now=UnixNow();
            long previous;
            await using(var read=Cmd(c,t,"SELECT simulated_at FROM hosted_towns WHERE host=$1",entry.Host))previous=(long)(await read.ExecuteScalarAsync(stop))!;
            if(previous>=now)continue;
            var loaded=await Load(c,t,entry.Host,false);var world=loaded.State;
            var npcRoster=await HydrateHostedNpcRoster(c,t,entry.Host,world,now);
            int previousShopRevision=world.Town.Shop.Revision;
            byte[] personalBefore=InventoryPacket(world,loaded.Revision);
            bool newDay=AdvancePublic(world,now);
            int day=world.Town.Day;
            world.ResidentJobs.EnableOnlineAdapter(Calendar(world,now).LocalSeconds);
            bool groundGrew=false;
            if(!await ReviewActive(c,t,entry.Host))
            {
                if(!await HasPendingGroundPublication(c,t,entry.Host))
                {
                    groundGrew=world.GrowPlants(day);
                    groundGrew|=await SpawnHostedFinds(c,t,entry.Host,world,day);
                }
                world.Town.JobState.Advance(60);
                var journey=new VillagerJourney();
                var commerce=await LoadHostedNpcCommerce(c,t,entry.Host,world,npcRoster,commerceHomes,epoch,stop);
                await using(var talking=Cmd(c,t,"""
                    SELECT DISTINCT talk.npc FROM hosted_job_conversations talk JOIN hosted_actors actor
                    ON actor.host=talk.host AND actor.player=talk.player
                    WHERE talk.host=$1 AND talk.expires>clock_timestamp() AND actor.updated>clock_timestamp()-interval '3 seconds'
                    """,entry.Host))
                await using(var rows=await talking.ExecuteReaderAsync(stop))while(await rows.ReadAsync(stop))journey.ExternallyPaused[rows.GetInt32(0)]=true;
                // No owner-console ghost blocks unattended NPCs. Restore the
                // actual home-profile location before canonical publication.
                float oldX=world.X,oldZ=world.Z;int oldRoom=world.Space;
                try { world.Space=-1;for(int step=0;step<30;step++)journey.Tick(world,commerce.Actors); }
                finally { world.X=oldX;world.Z=oldZ;world.Space=oldRoom; }
                await SaveHostedNpcCommerce(c,t,commerce.Visits,stop);
                byte[] poses=Packet(w=>
                {
                    int count=0;
                    for(int npc=0;npc<Town.NpcActorCount;npc++)if(world.NpcPresent(npc))count++;
                    w.Int(count);
                    for(int npc=0;npc<Town.NpcActorCount;npc++)
                    {
                        if(!world.NpcPresent(npc))continue;
                        var actor=world.Town.NpcAt(npc);
                        w.Int(npc);w.Int(actor.Space);w.Int((int)(actor.PosX*65536));w.Int((int)(actor.PosZ*65536));w.Int((int)(actor.Yaw*65536));
                    }
                });
                await StoreHostedNpcPoses(c,t,world,npcRoster,stop);
                await AppendHostedEvent(c,t,entry.Host,null,8,null,poses);
            }
            // Expired offers/claims release their scarce shared slots. Bound
            // parcels remain escrowed until the owner next reconciles/returns.
            await using(var expire=Cmd(c,t,"UPDATE hosted_jobs SET phase=7,version=version+1 WHERE host=$1 AND phase<=4 AND due<$2 AND parcel_pocket<0",entry.Host,now))await expire.ExecuteNonQueryAsync(stop);
            byte[] personalAfter=InventoryPacket(world,loaded.Revision);
            bool personalChanged=!personalBefore.AsSpan().SequenceEqual(personalAfter);
            if(personalChanged)
            {
                await Save(c,t,entry.Host,world);
                await AppendHostedEvent(c,t,entry.Host,entry.Host,2,entry.Host,InventoryPacket(world,loaded.Revision+1));
            }
            else
            {
                // NPC/job clocks do not invalidate an unchanged pocket revision
                // every second while a player is choosing a placement or shop row.
                world.Sequence=checked(world.Sequence+1);await WriteParts(c,t,entry.Host,world,false);
            }
            if(newDay||groundGrew||world.Town.Shop.Revision!=previousShopRevision)await AppendHostedEvent(c,t,entry.Host,null,1,null,[1]);
            await using(var mark=Cmd(c,t,"UPDATE hosted_towns SET simulated_at=$2 WHERE host=$1",entry.Host,now))await mark.ExecuteNonQueryAsync(stop);
            await t.CommitAsync(stop);
        }
    }

    const int HostedMailBatchSize=16,HostedMailClaimSeconds=30,HostedMailRetrySeconds=2;

    internal async Task<int> DeliverHostedMail(Guid worker,CancellationToken stop)
    {
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Guid token=Guid.NewGuid();var pending=await ClaimHostedMail(worker,token,now,stop);
        int failures=0;
        foreach(var id in pending)
        {
            stop.ThrowIfCancellationRequested();
            try { await DeliverHostedLetter(id,token,now,worker,stop); }
            catch(OperationCanceledException)when(stop.IsCancellationRequested){throw;}
            catch(Exception){failures++;}
            // The delivery transaction has already committed or rolled back.
            // Every blocked/failed attempt yields its place to later mail. A
            // cancelled/crashed process instead retries after claim expiry.
            try
            {
                await using var c=await source.OpenConnectionAsync(stop);
                long retryAt=checked(DateTimeOffset.UtcNow.ToUnixTimeSeconds()+HostedMailRetrySeconds);
                await using var retry=Cmd(c,null,"""
                    UPDATE hosted_mail SET claim_token=NULL,claim_expires=NULL,next_attempt=$3
                    WHERE id=$1 AND claim_token=$2 AND NOT replied
                    """,id,token,retryAt);
                await retry.ExecuteNonQueryAsync(stop);
            }
            catch(OperationCanceledException)when(stop.IsCancellationRequested){throw;}
            catch(Exception){failures++;}
        }
        return failures;
    }

    async Task<List<Guid>> ClaimHostedMail(Guid worker,Guid token,long now,CancellationToken stop)
    {
        var pending=new List<Guid>(HostedMailBatchSize);
        await using var c=await source.OpenConnectionAsync(stop);await using var t=await c.BeginTransactionAsync(stop);
        // Business deadlines use the application clock. Lease creation and
        // validation both use the database clock, independently of worker skew.
        await using(var claim=Cmd(c,t,"""
            WITH candidates AS (
              SELECT m.id FROM hosted_mail m
              WHERE NOT m.replied AND m.next_attempt<=$1
                AND (m.claim_expires IS NULL OR m.claim_expires<=clock_timestamp())
                AND EXISTS(SELECT 1 FROM hosted_towns h WHERE h.host=m.host
                  AND (h.worker=$3 OR h.expires<=clock_timestamp()))
              ORDER BY m.next_attempt,m.id LIMIT $4 FOR UPDATE OF m SKIP LOCKED
            )
            UPDATE hosted_mail m SET claim_token=$2,claim_expires=clock_timestamp()+make_interval(secs=>$5)
            FROM candidates c WHERE m.id=c.id RETURNING m.id
            """,now,token,worker,HostedMailBatchSize,HostedMailClaimSeconds))
        await using(var rows=await claim.ExecuteReaderAsync(stop))while(await rows.ReadAsync(stop))pending.Add(rows.GetGuid(0));
        // Never hold a mail-row lock while waiting for the participant locks.
        await t.CommitAsync(stop);return pending;
    }

    async Task DeliverHostedLetter(Guid id,Guid token,long now,Guid worker,CancellationToken stop)
    {
        await using var c=await source.OpenConnectionAsync(stop);await using var t=await c.BeginTransactionAsync(stop);
        Guid host,sender;
        await using(var read=Cmd(c,t,"SELECT host,sender FROM hosted_mail WHERE id=$1 AND claim_token=$2 AND NOT replied AND claim_expires>clock_timestamp()",id,token))
        await using(var row=await read.ExecuteReaderAsync(stop))
        {if(!await row.ReadAsync(stop))return;host=row.GetGuid(0);sender=row.GetGuid(1);}
        if(host==sender)await LockTown(c,t,host);else await LockVisitParticipants(c,t,host,sender);
        if(!await ClaimHostedBackgroundWriter(c,t,host,worker))return;
        if(await ReviewActive(c,t,host)||sender!=host&&await ReviewActive(c,t,sender))return;
        string body,senderKey,recipientKey;int npc,profile;long due;bool delivered,returned;
        await using(var read=Cmd(c,t,"SELECT body,sender_identity,recipient_identity,recipient_npc,recipient_profile,due,delivered,returned FROM hosted_mail WHERE id=$1 AND claim_token=$2 AND NOT replied AND claim_expires>clock_timestamp() FOR UPDATE",id,token))
        await using(var row=await read.ExecuteReaderAsync(stop))
        {
            if(!await row.ReadAsync(stop))return;
            body=row.GetString(0);senderKey=row.GetString(1);recipientKey=row.GetString(2);npc=row.GetInt32(3);profile=row.GetInt32(4);due=row.GetInt64(5);delivered=row.GetBoolean(6);returned=row.GetBoolean(7);
        }
        if(!returned&&due>now)
        {
            await ScheduleHostedMail(c,t,id,token,due,stop);await t.CommitAsync(stop);return;
        }
        var town=(await Load(c,t,host,false)).State;
        var home=host==sender?town:(await Load(c,t,sender,false)).State;
        var recipient=ParseJobKey(recipientKey);var author=ParseJobKey(senderKey);
        town.ResidentJobs.EnableOnlineAdapter(Calendar(town,now).LocalSeconds);
        home.ResidentJobs.EnableOnlineAdapter(Calendar(home,now).LocalSeconds);
        bool townChanged=false,homeChanged=false,replied=false;
        if(returned)
        {
            if(!home.ResidentJobs.DeliverOnlineText(recipient,author,body,home.ResidentJobs.Now,await NextHostedIdentity(c,t),returned:true))return;
            replied=delivered=homeChanged=true;
        }
        else if(npc<0)
        {
            if((uint)profile>=GameState.ProfileCount||town.Town.Jobs.Player(profile)!=recipient)return;
            if(!town.ResidentJobs.DeliverOnlineText(author,recipient,body,Calendar(town,due).LocalSeconds,await NextHostedIdentity(c,t)))return;
            delivered=replied=townChanged=true;
        }
        else
        {
            if((uint)npc>=Town.SavedVillagerCount||!delivered&&town.Town.Jobs.Npc(npc)!=recipient||!JobLetterGrader.TryGrade(body,false,out var grade))return;
            int owner=home.Town.Jobs.FindPlayer(author);if((uint)owner>=GameState.ProfileCount||!home.Profiles[owner].Created)return;
            int active=home.ActiveProfile;if(active!=owner)home.SelectProfile(owner);
            if(!delivered)
            {
                home.ResidentJobs.RecordOnlineFriendship(recipient,town.Town.Jobs.TownId,town.Town.Residents[npc].Name,grade.Rank>=3?3:-2);
                var favor=(await ReadHostedJobs(c,t,host,sender,senderKey)).FirstOrDefault(j=>j.Template==JobTemplate.FavorLetter&&
                    j.Requester==npc&&j.Phase==1&&due>=j.Accepted&&due<=j.Due&&HostedJobResidentsMatch(town,j));
                if(favor is not null)
                    await AwardHostedJob(c,t,host,sender,town,home,BindHostedJobResidents(town,favor),npc,0,due,grade.Rank);
                delivered=true;homeChanged=true;townChanged=favor is not null;
            }
            if(now>=due+86400)
            {
                replied=home.ResidentJobs.DeliverOnlineText(recipient,author,VillagerJobService.OnlineLetterReply(grade.Rank),Calendar(home,due+86400).LocalSeconds,await NextHostedIdentity(c,t));
                homeChanged|=replied;
            }
            if(active!=owner){home.CaptureProfile();home.SelectProfile(active);}
        }
        if(townChanged)await Save(c,t,host,town);
        if(homeChanged&&(sender!=host||!townChanged))await Save(c,t,sender,home);
        if(homeChanged)
        {
            var updated=await Load(c,t,sender,false);
            await AppendHostedEvent(c,t,host,sender,2,sender,InventoryPacket(updated.State,updated.Revision));
        }
        long next=replied?now:Math.Max(checked(due+86400),checked(DateTimeOffset.UtcNow.ToUnixTimeSeconds()+HostedMailRetrySeconds));
        await using(var mark=Cmd(c,t,"""
            UPDATE hosted_mail SET delivered=$3,replied=$4,next_attempt=$5,claim_token=NULL,claim_expires=NULL
            WHERE id=$1 AND claim_token=$2 AND NOT replied AND claim_expires>clock_timestamp()
            """,id,token,delivered,replied,next))
            if(await mark.ExecuteNonQueryAsync(stop)!=1)throw new InvalidOperationException("Hosted mail claim changed before completion");
        await t.CommitAsync(stop);
    }

    static async Task ScheduleHostedMail(NpgsqlConnection c,NpgsqlTransaction t,Guid id,Guid token,long next,CancellationToken stop)
    {
        await using var schedule=Cmd(c,t,"UPDATE hosted_mail SET next_attempt=$3,claim_token=NULL,claim_expires=NULL WHERE id=$1 AND claim_token=$2 AND NOT replied AND claim_expires>clock_timestamp()",id,token,next);
        if(await schedule.ExecuteNonQueryAsync(stop)!=1)throw new InvalidOperationException("Hosted mail claim changed before scheduling");
    }

    static async Task<bool> ClaimHostedBackgroundWriter(NpgsqlConnection c,NpgsqlTransaction t,Guid host,Guid worker)
    {
        bool reuse=false;
        await using(var read=Cmd(c,t,"SELECT worker,expires>clock_timestamp() FROM hosted_towns WHERE host=$1",host))
        await using(var row=await read.ExecuteReaderAsync())
        {
            if(!await row.ReadAsync())return false;
            if(row.GetBoolean(1)&&row.GetGuid(0)!=worker)return false;
            reuse=row.GetBoolean(1)&&row.GetGuid(0)==worker;
        }
        // Mail remains deliverable after the gate closes. It uses the same
        // worker lease and host row lock, without reopening visitor admission.
        await using var claim=Cmd(c,t,"UPDATE hosted_towns SET worker=$2,expires=clock_timestamp()+interval '10 seconds'"+
            (reuse?"":",epoch=nextval('hosted_epoch')")+" WHERE host=$1",host,worker);
        return await claim.ExecuteNonQueryAsync()==1;
    }
}
