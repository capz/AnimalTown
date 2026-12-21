namespace AnimalTown.Jobs;

public sealed partial class OfflineJobLedger
{
    // The verified record is scanned in place. Packed mail bodies and all
    // unrelated sparse records are skipped without materializing their data.
    internal static void ReadNpcVisitGrant(VisitorRosterReader reader,int end,
        out ulong townId,out JobIdentity outboundId,out ulong outboundDestination)
    {
        if(reader.Int()!=Magic)throw new InvalidOperationException("Unsupported NPC visit ledger projection");
        int schema=reader.Range(14,Schema);
        if(reader.Range(0,1)!=1)
            throw new InvalidOperationException("Unsupported NPC visit ledger projection");
        townId=reader.ULong();ulong nextSerial=reader.ULong();
        if(townId==0||nextSerial<7)throw new InvalidOperationException("Invalid NPC visit town identity");
        reader.Range(0,int.MaxValue);
        var players=new JobIdentity[OwnerCount];var residents=new JobIdentity[Town.SavedVillagerCount];
        for(int slot=0;slot<players.Length;slot++)players[slot]=reader.Key();
        for(int slot=0;slot<residents.Length;slot++)
        {residents[slot]=reader.Key(false);reader.Range(0,Catalog.Items.Length-1);}
        for(int slot=0;slot<players.Length+residents.Length;slot++)
        {
            var identity=slot<players.Length?players[slot]:residents[slot-players.Length];
            if(identity.IsEmpty)continue;
            if(identity.Town==townId&&identity.Serial>=nextSerial)throw new InvalidOperationException("Invalid NPC visit identity counter");
            for(int prior=0;prior<slot;prior++)
                if(identity==(prior<players.Length?players[prior]:residents[prior-players.Length]))
                    throw new InvalidOperationException("Duplicate NPC visit identity");
        }
        reader.Skip(27+OwnerCount*17);
        reader.Skip(reader.Range(0,JobCapacity)*79);
        reader.Skip(reader.Range(0,OfferCapacity)*23);
        reader.Skip(reader.Range(0,RewardCapacity)*31);
        reader.Skip(reader.Range(0,OwnerCount*GameState.MaximumPockets)*5);
        reader.Skip(reader.Range(0,OwnerCount*RelationsPerPlayer)*7);
        int letters=reader.Range(0,InboxCount+OutboxCapacity);
        for(int letter=0;letter<letters;letter++){reader.Skip(30);reader.Skip(reader.Range(0,JobTextBody.MaximumWireWords));}
        reader.Skip(2+GameState.ProfileCount*2);
        for(int item=0;item<WorldCapacity;item++)if(reader.Range(0,3)!=0)reader.Skip(14);
        for(int item=0;item<NoticeCapacity;item++)if(!reader.Key().IsEmpty){reader.Skip(6);SkipNpcPreviewText(reader,JobRulesV1.NoticeMaximumScalars);}
        reader.Skip(18);
        if(reader.Range(0,1)!=0)
        {
            reader.Skip(17);int mail=reader.Range(0,MailboxCapacity);reader.Skip(15);
            SkipNpcPreviewText(reader,16);SkipNpcPreviewText(reader,32);
            reader.Skip(GameState.MaximumPockets+64+mail+Town.SavedVillagerCount*4);
        }
        for(int slot=0;slot<Town.SavedVillagerCount;slot++)reader.Range(0,ModelResidencyDemand.SpeciesCount-1);
        int known=reader.Range(0,32);
        for(int item=0;item<known;item++){reader.Skip(6);SkipNpcPreviewText(reader,24);}
        var movingId=reader.Key();ulong firstTown=reader.ULong(),secondTown=reader.ULong();
        reader.Range(0,Town.SavedVillagerCount-1);reader.Range(0,Town.SavedVillagerCount-1);
        int moving=reader.Range(0,4);bool firstSide=reader.Range(0,1)==1;
        var firstMoving=SkipNpcPreviewMoving(reader);var secondMoving=SkipNpcPreviewMoving(reader);
        if(moving>0&&(!movingId.IsValid||!firstMoving.IsValid||!secondMoving.IsValid||firstMoving==secondMoving||firstTown==secondTown||townId!=(firstSide?firstTown:secondTown)))
            throw new InvalidOperationException("Invalid NPC visit moving receipt");
        for(int owner=0;owner<OwnerCount;owner++)reader.Key();
        for(int item=0;item<32;item++)reader.Range(0,1);
        reader.Range(0,TerminalCapacity-1);
        for(int item=0;item<TerminalCapacity;item++)if(!reader.Key().IsEmpty)
        {reader.Key(false);reader.Key(false);reader.Range(0,ResidentJobRules.LastTemplate);reader.Range(1,(int)JobEndReason.ProfileDeleted);reader.ULong();}
        reader.Range(-1,int.MaxValue);
        for(int item=0;item<VisitDecisionCapacity;item++)reader.ULong();
        for(int slot=0;slot<Town.LocalResidentCount;slot++){reader.Range(0,int.MaxValue);reader.ULong();}
        ReadNpcPreviewVisit(reader,townId,nextSerial,players,residents,true,out outboundId,out outboundDestination);
        var incomingHomes=new ulong[Town.VisitorCount];
        for(int slot=0;slot<Town.VisitorCount;slot++)
        {
            ReadNpcPreviewVisit(reader,townId,nextSerial,players,residents,false,out var incoming,out _);
            if(!incoming.IsEmpty&&Array.IndexOf(incomingHomes,incoming.Town)>=0)throw new InvalidOperationException("Duplicate NPC visit source");
            incomingHomes[slot]=incoming.Town;
        }
        if(schema>=15&&ReadNpcPreviewHostedAuthority(reader)&&
            (!outboundId.IsEmpty||(moving>0&&moving<4)))
            throw new InvalidOperationException("Invalid hosted NPC authority");
        if(schema>=16){
            int seen=reader.Range(schema>=17?0:1,SeenReleaseLimit);
            for(int i=0;i<seen;i++)if(SkipNpcPreviewText(reader,ReleaseVersionLimit)==0)
                throw new InvalidOperationException("Missing seen release version");
        }
        if(schema>=17)reader.Skip(TownWork.Words);
        if(reader.Position!=end)throw new InvalidOperationException("Trailing NPC visit ledger data");
    }

    private static bool ReadNpcPreviewHostedAuthority(VisitorRosterReader reader)
    {
        int length=reader.Range(0,36);
        if(length==0)return false;
        if(length!=36)throw new InvalidOperationException("Invalid hosted NPC authority");
        var identifier=new char[36];
        for(int word=0;word<9;word++)
        {
            uint packed=unchecked((uint)reader.Int());
            for(int offset=0;offset<4;offset++)identifier[word*4+offset]=(char)((packed>>(offset*8))&255);
        }
        if(!OnlineCardCredential.Identifier(new string(identifier)))
            throw new InvalidOperationException("Invalid hosted NPC authority");
        return true;
    }

    private static JobIdentity SkipNpcPreviewMoving(VisitorRosterReader reader)
    {
        if(reader.Range(0,1)==0)return default;
        var identity=reader.Key();SkipNpcPreviewText(reader,24);SkipNpcPreviewText(reader,32);
        reader.Range(0,5);reader.Range(0,Catalog.Items.Length-1);reader.Range(0,5);
        reader.Range(0,5000);reader.Range(0,1000);reader.Range(0,15);reader.Range(0,1);return identity;
    }

    private static void ReadNpcPreviewVisit(VisitorRosterReader reader,ulong townId,ulong nextSerial,
        JobIdentity[] players,JobIdentity[] residents,bool outgoing,out JobIdentity id,out ulong destination)
    {
        id=reader.Key();destination=0;if(id.IsEmpty)return;
        destination=reader.ULong();var identity=reader.Key(false);int npc=reader.Range(0,Town.LocalResidentCount-1);
        if(SkipNpcPreviewText(reader,24)==0)throw new InvalidOperationException("Missing NPC visit name");
        SkipNpcPreviewText(reader,32);reader.Range(0,ModelResidencyDemand.SpeciesCount-1);
        reader.Range(0,Catalog.Items.Length-1);reader.Range(0,5);
        long departure=unchecked((long)reader.ULong()),returnAt=unchecked((long)reader.ULong());
        reader.Range(0,20000);int items=reader.Range(0,TownShop.NpcCapacity);
        for(int item=0;item<items;item++)reader.Range(1,Catalog.Items.Length-1);
        int flags=reader.Range(0,outgoing?0:7);
        if((flags&2)!=0){reader.Key(false);reader.Range(1,Catalog.Items.Length-1);}
        if(destination==0||destination==id.Town||townId!=(outgoing?id.Town:destination)||
            (outgoing?(id.Serial>=nextSerial||residents[npc]!=identity):(Array.IndexOf(players,identity)>=0||Array.IndexOf(residents,identity)>=0))||
            departure<SecondsPerDay||returnAt<=departure||returnAt-departure>SecondsPerDay)
            throw new InvalidOperationException("Invalid saved NPC visit evidence");
    }

    private static int SkipNpcPreviewText(VisitorRosterReader reader,int maximum)
    {
        int length=reader.Range(0,maximum*4),at=0,word=0,scalars=0;
        int Byte(){if((at&3)==0)word=reader.Int();return (int)((uint)word>>(8*(at++&3)))&255;}
        while(at<length)
        {
            int lead=Byte(),value,following,minimum;
            if(lead<128){value=lead;following=0;minimum=0;}
            else if(lead>=0xc2&&lead<=0xdf){value=lead&31;following=1;minimum=128;}
            else if(lead>=0xe0&&lead<=0xef){value=lead&15;following=2;minimum=2048;}
            else if(lead>=0xf0&&lead<=0xf4){value=lead&7;following=3;minimum=65536;}
            else throw new InvalidOperationException("Invalid NPC visit UTF-8 text");
            if(at+following>length)throw new InvalidOperationException("Truncated NPC visit text");
            for(int item=0;item<following;item++){int next=Byte();if((next&0xc0)!=0x80)throw new InvalidOperationException("Invalid NPC visit UTF-8 continuation");value=(value<<6)|(next&63);}
            if(value<minimum||value>0x10ffff||value>=0xd800&&value<=0xdfff||++scalars>maximum)
                throw new InvalidOperationException("Invalid NPC visit text scalar");
        }
        return scalars;
    }
}
