#if ANIMALTOWN_ONLINE_PLAY
using System;
using AnimalTown;
using AnimalTown.Online;
using Dolphin.Timing;

// One reliable operation is retained until its receipt arrives. Reconnect uses
// the same operation ID; optimistic inventory edits never touch the home card.
internal sealed class OnlinePlayVisit:IDisposable
{
    internal readonly OnlineVisitState State=new OnlineVisitState();
    internal readonly OnlineId Self;
    internal readonly OnlineModerationContext Moderation;
    internal readonly string Host,Visit;
    internal readonly bool Owner;
    internal readonly int Profile;
    internal OnlineGameplayConnection Connection=null!;
    internal OnlineCommand? Pending {get;private set;}
    internal bool Connected {get;private set;}=true;
    internal bool Recovering {get;private set;}
    internal bool ReturnRequested;
    internal long CredentialExpiresAt=long.MaxValue;
    internal int ControlRequested;
    internal string ChatDraft="",MailDraft="",MailRecipientName="";
    internal OnlineId MailRecipient;
    internal int MailPaper=-1;
    internal int ReplySerial,Status;
    internal long Revision;
    internal string Error="";
    internal OnlineCommandKind RepliedKind;
    internal bool SupportsTools {get;private set;}
    internal bool ToolsKnown {get;private set;}
    internal int EquippedTool {get;private set;}
    int unlockedTools;
    bool refreshTools;
    readonly OnlineId[] confirmedMutes=new OnlineId[32];
    int confirmedMuteCount;
    internal readonly byte[] Extra=new byte[512];internal int ExtraCount;
    readonly byte[] commandBytes=new byte[4096],replyBytes=new byte[512];
    bool snapshotPending,queued,replayNeeded;long replayWatermark=-1;
    OnlineCommand? retryAfterReplay;
    int calendarRevision;
    long nextCalendarSync=long.MaxValue;
    internal bool Reviewing=>Connection.Reviewing;
    internal byte Slot=>Connection.LocalSlot;
    internal GameState? World=>State.World;
    internal bool IsMuted(OnlineId player)
    {for(int i=0;i<confirmedMuteCount;i++)if(confirmedMutes[i].Same(player))return true;return false;}
    internal void LoadMutes(OnlineId[] mutes)
    {
        if(mutes.Length>confirmedMutes.Length)throw new FormatException("The mute list is too long.");
        confirmedMuteCount=0;
        for(int i=0;i<mutes.Length;i++)
        {
            if(mutes[i].IsEmpty||mutes[i].Same(Self)||IsMuted(mutes[i]))throw new FormatException("Invalid muted player.");
            confirmedMutes[confirmedMuteCount++]=mutes[i];
        }
    }
    void ConfirmMute(OnlineId player,bool muted)
    {
        for(int i=0;i<confirmedMuteCount;i++)
            if(confirmedMutes[i].Same(player)){if(!muted)confirmedMutes[i]=confirmedMutes[--confirmedMuteCount];return;}
        if(muted&&confirmedMuteCount<confirmedMutes.Length)confirmedMutes[confirmedMuteCount++]=player;
    }
    internal OnlinePlayVisit(string self,string host,string visit,int profile)
    {Self=OnlineIdentifiers.Parse(self);Moderation=new OnlineModerationContext(Self);Host=host;Visit=visit;Owner=self==host;Profile=profile;}
    internal void SetToolSupport(bool supported)
    {
        SupportsTools=supported;ToolsKnown=false;EquippedTool=0;unlockedTools=0;refreshTools=supported;
        if(supported)return;
        if(Pending!=null&&IsToolCommand(Pending.Kind)){Pending=null;State.ExpectSnapshot();}
        if(retryAfterReplay!=null&&IsToolCommand(retryAfterReplay.Kind)){retryAfterReplay=null;State.ExpectSnapshot();}
    }
    static bool IsToolCommand(OnlineCommandKind kind)=>kind>=OnlineCommandKind.ToolStatus&&kind<=OnlineCommandKind.UsePocketItem;
    internal void RefreshTools(){if(SupportsTools)refreshTools=true;}
    internal bool ToolUnlocked(int item)=>Catalog.Has(item,ItemFlags.Tool)&&(unlockedTools&(1<<item))!=0;
    internal bool Send(OnlineCommand command)
    {
        if(!Connected||Pending!=null||Connection.Epoch==0||State.NeedsSnapshot&&command.Kind!=OnlineCommandKind.Snapshot&&command.Kind!=OnlineCommandKind.Replay)return false;
        if(command.Id.IsEmpty)command.Id=Connection.NewCommandId();
        Pending=command;queued=false;return true;
    }
    internal void Reconnect(OnlineGameplayConnection connection)
    {
        Connection.Dispose();Connection=connection;Connected=true;queued=false;snapshotPending=false;State.Movement.Reset();
        if(Pending!=null&&Pending.Kind!=OnlineCommandKind.Snapshot&&Pending.Kind!=OnlineCommandKind.Replay&&Pending.Kind!=OnlineCommandKind.ToolStatus)
            retryAfterReplay=Pending;
        Pending=null;Recovering=true;replayNeeded=true;replayWatermark=-1;
    }
    internal void Tick(OnlineMovementInput input)
    {
        if(!Connected)return;
        if(Clock.Timestamp>=CredentialExpiresAt-30000000){Disconnect();return;}
        Connected=Connection.Tick(input);if(!Connected)return;
        if(State.TakeResult(replyBytes,out int count))
        {
            var read=new OnlinePacketReader(replyBytes,0,count);
            if(read.Byte()!=OnlineGameplayCodec.Result)throw new InvalidOperationException("Invalid gameplay receipt.");
            var id=read.Id();int status=read.Int();long revision=read.Long();string error=read.Text(128);
            if(Pending!=null&&Pending.Id.Same(id))
            {
                RepliedKind=Pending.Kind;Status=status;Revision=revision;Error=error;ExtraCount=read.Remaining;
                Moderation.ApplyReply(id,Pending.Kind,status,error);
                if(Pending.Kind==OnlineCommandKind.Mute&&status==200)ConfirmMute(Pending.Entity,Pending.A==1);
                read.Bytes(Extra,0,ExtraCount);Pending=null;queued=false;ReplySerial++;
                if(status==200&&(RepliedKind==OnlineCommandKind.ToolStatus||RepliedKind==OnlineCommandKind.EquipTool))
                {
                    var tools=new OnlinePacketReader(Extra,0,ExtraCount);
                    int outcome=tools.Int(),item=tools.Int(),mask=tools.Int();tools.End();
                    if(outcome!=(int)OnlineToolOutcome.Equipped||item!=0&&!Catalog.Valid(item))throw new InvalidOperationException("Invalid tool status.");
                    EquippedTool=item;unlockedTools=mask;ToolsKnown=true;
                }
                if(RepliedKind==OnlineCommandKind.Replay&&Recovering)
                {replayWatermark=status==200?revision:State.Cursor;if(status!=200||State.CalendarRevision>0)State.ExpectSnapshot();}
                if(RepliedKind==OnlineCommandKind.Snapshot&&status!=200)snapshotPending=false;
            }
            Array.Clear(replyBytes,0,count);
        }
        if(!State.NeedsSnapshot)
        {
            // Gate the next command on a fresh authority snapshot even if
            // nobody is moving or the boundary notification was delayed.
            long now=Clock.Timestamp;
            if(State.CalendarRevision!=calendarRevision)
            {
                calendarRevision=State.CalendarRevision;
                long boundary=Math.Min(State.HomeBoundaryUtc,State.HostBoundaryUtc);
                nextCalendarSync=now+(boundary-State.CalendarUtc)*1000000L;
            }
            else if(snapshotPending&&calendarRevision==0)
            {
                // Older snapshots rely on the server's new-day event.
                // Periodically refresh in case that event was missed.
                nextCalendarSync=now+300000000L;
            }
            snapshotPending=false;
            if(now>=nextCalendarSync)State.ExpectSnapshot();
        }
        if(Recovering&&replayNeeded&&Connection.Epoch!=0)
        {replayNeeded=false;Send(new OnlineCommand{Kind=OnlineCommandKind.Replay,Revision=State.Cursor});}
        bool replayComplete=!Recovering||replayWatermark>=0&&(State.Cursor>=replayWatermark||State.ReplayGap);
        if(Recovering&&replayComplete&&!State.NeedsSnapshot&&Pending==null)
        {Recovering=false;if(retryAfterReplay!=null){Pending=retryAfterReplay;retryAfterReplay=null;queued=false;}}
        if(Pending==null&&State.NeedsSnapshot&&replayComplete&&!snapshotPending&&Connection.Epoch!=0)
        {if(Send(new OnlineCommand{Kind=OnlineCommandKind.Snapshot,A=1})){snapshotPending=true;State.ExpectSnapshot();}}
        if(Pending==null&&!State.NeedsSnapshot&&!Recovering&&!Reviewing&&refreshTools&&State.World!=null)
        {if(Send(new OnlineCommand{Kind=OnlineCommandKind.ToolStatus}))refreshTools=false;}
        if(Pending!=null&&!queued)
        {int size=OnlineGameplayCodec.WriteCommand(commandBytes,Pending);queued=Connection.Queue(OnlineGameplayCodec.CommandFrame(size),commandBytes,0,size,out _);}
        var world=State.World;if(world==null)return;
        world.Name=State.Name;world.Species=State.Species;world.Palette=State.Palette;world.Shirt=State.Shirt;world.BackpackTier=State.Capacity/10-1;
        world.Wallet=State.Wallet;world.Savings=State.Savings;world.Debt=State.Debt;world.Tool=ToolUnlocked(EquippedTool)?EquippedTool:0;
        Array.Copy(State.Pockets,world.Pockets,world.Pockets.Length);
        if(Connection.TryGetActor(Slot,out var pose))
            State.Movement.Reconcile(world,pose,Clock.Timestamp);
        // Rejoin with a fresh pose instead of overwriting unconfirmed history.
        if(State.Movement.Full)Disconnect();
    }
    internal void Disconnect(){Connected=false;Connection?.Dispose();}
    public void Dispose(){Disconnect();State.Dispose();Array.Clear(commandBytes,0,commandBytes.Length);Array.Clear(replyBytes,0,replyBytes.Length);Array.Clear(Extra,0,Extra.Length);}
}
#endif
