using AnimalTown;
using Npgsql;

sealed partial class GameDatabase
{
    static long UnixNow() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    // A card owns its calendar zone. Legacy towns use their saved location
    // until the first protocol-aware reservation binds Classic to an offset.
    static int Zone(GameState state) => state.Town.CalendarZone != 0
        ? state.Town.CalendarZone : state.Town.DaylightLocation;

    static CalendarSnapshot Calendar(GameState state, long utc) => CalendarMath.FromUtc(utc, Zone(state));

    static void RolloverLegacy(GameState state, long utc)
    {
        var clock = Calendar(state, utc);
        state.Rollover(clock.TownDay, clock.TownMonth);
    }

    static long NextDelivery(GameState destination, long utc)
    {
        long local = Calendar(destination, utc).LocalSeconds;
        long delivery = local / 86400 * 86400 + 8 * 3600;
        return CalendarMath.ToUtc(delivery <= local ? delivery + 86400 : delivery, Zone(destination));
    }

    static bool AdvancePublic(GameState world, long utc)
    {
        var clock = Calendar(world, utc);
        bool changed = world.AdvanceHostedCalendar(clock.TownDay, clock.TownMonth);
        // Do not force a legacy reservation onto a newer save format
        // before a protocol-aware sync binds a zone.
        if (world.Town.CalendarZone == 0) return changed;
        return new TownEventCalendar().Update(world, clock.LocalSeconds) || changed;
    }

    // The caller holds the home-player row. Public NPC time can advance while
    // a card is offline; its personal calendar advances once when reserved or
    // published, then is checkpointed with the matching home card.
    async Task<bool> AdvanceHostedPersonalCalendar(NpgsqlConnection c,NpgsqlTransaction t,Guid player,GameState state,long utc)
    {
        int previousDay,previousMonth;
        await EnsureOnlineCardHead(c,t,player);
        await using(var read=Cmd(c,t,"SELECT day,month FROM hosted_personal_calendar WHERE player=$1",player))
        await using(var row=await read.ExecuteReaderAsync())
        {
            if(await row.ReadAsync()){previousDay=row.GetInt32(0);previousMonth=row.GetInt32(1);}
            else {previousDay=int.MinValue;previousMonth=-1;}
        }
        bool initialize=previousDay==int.MinValue;
        if(initialize)
        {
            await using var read=Cmd(c,t,"SELECT save_commit,save_records FROM online_card_heads WHERE player=$1",player);
            await using var row=await read.ExecuteReaderAsync();if(!await row.ReadAsync())throw new GameError(409,"town-checkpoint-required");
            var baseline=SplitSaveCodec.DecodeCommitted(row.GetFieldValue<byte[]>(0),row.GetFieldValue<byte[][]>(1));
            previousDay=baseline.Town.Day;previousMonth=baseline.Town.Month;
        }
        var clock=Calendar(state,utc);
        int day=clock.TownDay,month=Math.Max(previousMonth,clock.TownMonth);
        bool changed=previousDay<day;
        if(changed)state.AdvanceHostedPersonalCalendar(day,month,previousMonth);
        bool publicChanged=AdvancePublic(state,utc);
        if(!initialize&&!changed&&!publicChanged)return false;
        await using(var mark=Cmd(c,t,"""
            INSERT INTO hosted_personal_calendar(player,day,month) VALUES($1,$2,$3)
            ON CONFLICT(player) DO UPDATE SET day=excluded.day,month=excluded.month
            """,player,Math.Max(day,previousDay),changed?month:previousMonth))await mark.ExecuteNonQueryAsync();
        return changed||publicChanged;
    }

    // Use one instant after both participant locks. Preserve the separation
    // between public stock and the private card even if their zones differ.
    async Task<((GameState State,long Revision) Host,(GameState State,long Revision) Player)>
        LoadCurrentCalendars(NpgsqlConnection c,NpgsqlTransaction t,HostedAuthority authority,long utc)
    {
        var host=await Load(c,t,authority.Host,false);
        bool owner=authority.Host==authority.Player;
        var player=owner?host:await Load(c,t,authority.Player,false);
        bool reserved;
        await using(var active=Cmd(c,t,"SELECT EXISTS(SELECT 1 FROM online_travel WHERE player=$1 AND device=$2 AND phase=1)",authority.Player,authority.Device.Id))
            reserved=await active.ExecuteScalarAsync() is true;
        if((!owner||!reserved)&&AdvancePublic(host.State,utc))
        {
            // A public refresh alone does not invalidate pocket operations.
            host.State.Sequence=checked(host.State.Sequence+1);
            await WriteParts(c,t,authority.Host,host.State,false);
            await AppendHostedEvent(c,t,authority.Host,null,1,null,[1]);
        }
        if(reserved&&await AdvanceHostedPersonalCalendar(c,t,authority.Player,player.State,utc))
        {
            await Save(c,t,authority.Player,player.State);
            player.Revision++;
            await PublishCalendarChange(c,t,authority,player.State,player.Revision);
        }
        return (owner?player:host,player);
    }

    static async Task PublishCalendarChange(NpgsqlConnection c,NpgsqlTransaction t,HostedAuthority authority,GameState state,long revision)
    {
        await InvalidateHostedNpcRoster(c,t,authority.Player);
        if(authority.Host!=authority.Player)
            await AppendHostedEvent(c,t,authority.Host,authority.Player,1,null,[1]);
        await AppendHostedEvent(c,t,authority.Host,authority.Player,2,authority.Player,InventoryPacket(state,revision));
    }

    async Task AdvancePublicationClock(NpgsqlConnection c,NpgsqlTransaction t,Guid owner,GameState state)
    {
        if(!await AdvanceHostedPersonalCalendar(c,t,owner,state,UnixNow()))return;
        await Save(c,t,owner,state);
        // An owner can synchronize while other players are visiting.
        await InvalidateHostedNpcRoster(c,t,owner);
    }

    internal async Task AdvanceReservedCardClock(HostedAuthority authority)
    {
        await using var c=await source.OpenConnectionAsync();await using var t=await c.BeginTransactionAsync();
        if(authority.Host==authority.Player)await LockTown(c,t,authority.Player);
        else await LockVisitParticipants(c,t,authority.Host,authority.Player);
        await RequireHostedActor(c,t,authority);
        await using(var active=Cmd(c,t,"SELECT EXISTS(SELECT 1 FROM online_travel WHERE player=$1 AND device=$2 AND phase=1)",authority.Player,authority.Device.Id))
            if(await active.ExecuteScalarAsync() is not true)return;
        var personal=await Load(c,t,authority.Player,false);
        if(await AdvanceHostedPersonalCalendar(c,t,authority.Player,personal.State,UnixNow()))
        {
            await Save(c,t,authority.Player,personal.State);
            // The heartbeat may be the first observer of 05:00. Refresh the
            // live world even if the worker has yet to sample this second.
            await PublishCalendarChange(c,t,authority,personal.State,personal.Revision+1);
        }
        await t.CommitAsync();
    }
}
