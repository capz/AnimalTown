namespace AnimalTown;

// OBS64 is scalar storage inside the existing capture object, not another
// recording buffer. Coordinates are signed Q16.16; protocol evidence contains
// only validated public handshake fields, never identities or payload text.
public sealed partial class ProfileCapture
{
    public const int ObservationWords=64;
    public const uint ObservationStart=1,ObservationEnd=2,ObservationScenes=4,ObservationCamera=8,ObservationWeather=16,
        ObservationDraws=32,ObservationConnection=64,ObservationUpgrade=128,ObservationPong=256,ObservationRoster=512,
        ObservationComplete=1024,ObservationAdapter=2048;
    public const uint ObservationNumericInvalid=1,ObservationSequenceInvalid=2,ObservationCoverageInvalid=4,
        ObservationCameraMissing=8,ObservationRosterMissing=16,ObservationEpochChanged=32,ObservationSlotChanged=64,
        ObservationConnectionChanged=128,ObservationProtocolInvalid=256,ObservationCounterOverflow=512,
        ObservationClockInvalid=1024,ObservationRoomInvalid=2048,ObservationDrawInvalid=4096;
    public const uint WeatherTownWinter=1,WeatherRenderedWinter=2,WeatherSnowDrawn=4,WeatherSnowEnabled=8,
        WeatherRainDrawn=16,WeatherTerrainReady=32,WeatherModelsReady=64,WeatherVisibleTerrainComplete=128;
    private uint obsAvailable,obsInvalid,sceneFrames,firstScene,lastScene,startClockLow,startClockHigh,endClockLow,endClockHigh;
    private uint firstRoom,lastRoom,roomMask,sceneKinds,playerMinX,playerMaxX,playerMinZ,playerMaxZ;
    private uint eyeMinX,eyeMaxX,eyeMinY,eyeMaxY,eyeMinZ,eyeMaxZ,targetMinX,targetMaxX,targetMinY,targetMaxY,targetMinZ,targetMaxZ;
    private uint weatherAll,weatherAny,npcAll,npcAny,remoteAll,remoteAny,rosterAll,rosterAny,rosterScenes,rosterMissing;
    private uint firstEpoch,lastEpoch,epochChanges,firstSlot,lastSlot,slotChanges,upgradeScenes,requestLength,requestHash,responseStatus,responseLength,responseHash;
    private uint pong0,pong1,pong2,pongScenes,firstConnection,lastConnection,connectionChanges,drawCounts;
    private uint adapterCount,adapterSequence,adapterClockLow,adapterClockHigh;
    private uint connectionScenes,cameraScenes;
    private bool connectionObserved;

    private void ObservationIncrement(ref uint value)
    {if(value==uint.MaxValue)obsInvalid|=ObservationCounterOverflow;else value++;}
    private static void ObservationBounds(ref uint minimum,ref uint maximum,int value,bool first)
    {
        if(first){minimum=maximum=unchecked((uint)value);return;}
        minimum=unchecked((uint)Math.Min(unchecked((int)minimum),value));
        maximum=unchecked((uint)Math.Max(unchecked((int)maximum),value));
    }
    public void ObservationInvalid(uint reason){if(!Frozen)obsInvalid|=reason;}
    public void BeginObservationWindow(long clock)
    {
        if(Frozen)return;
        if((obsAvailable&ObservationStart)!=0||clock<0)obsInvalid|=ObservationClockInvalid;
        startClockLow=unchecked((uint)clock);startClockHigh=unchecked((uint)((ulong)clock>>32));obsAvailable|=ObservationStart;
    }
    public void EndObservationWindow(long clock)
    {
        if(Frozen)return;
        ulong start=((ulong)startClockHigh<<32)|startClockLow;
        if(clock<0||(ulong)clock<start||(obsAvailable&ObservationStart)==0)obsInvalid|=ObservationClockInvalid;
        if(adapterCount!=0&&(((ulong)adapterClockHigh<<32)|adapterClockLow)>(ulong)clock)obsInvalid|=ObservationClockInvalid;
        endClockLow=unchecked((uint)clock);endClockHigh=unchecked((uint)((ulong)clock>>32));obsAvailable|=ObservationEnd;
    }
    public void ObserveAdapterBegin(uint sequence,long clock)
    {
        if(Frozen)return;
        ulong start=((ulong)startClockHigh<<32)|startClockLow;
        if(clock<0||(ulong)clock<start||(obsAvailable&ObservationStart)==0)obsInvalid|=ObservationClockInvalid;
        if(adapterCount==0){adapterSequence=sequence;adapterClockLow=unchecked((uint)clock);adapterClockHigh=unchecked((uint)((ulong)clock>>32));}
        ObservationIncrement(ref adapterCount);obsAvailable|=ObservationAdapter;
    }
    public void ObserveScene(uint sequence,int room,int kind,int playerX,int playerZ,bool cameraValid,
        int eyeX,int eyeY,int eyeZ,int targetX,int targetY,int targetZ,uint weather,uint npcDraw,uint remoteDraw)
    {
        if(Frozen)return;
        bool first=sceneFrames==0;
        if(!first&&(!connectionObserved||lastScene==uint.MaxValue||sequence!=lastScene+1))obsInvalid|=ObservationSequenceInvalid;
        connectionObserved=false;
        if(first){firstScene=sequence;firstRoom=unchecked((uint)room);}lastScene=sequence;lastRoom=unchecked((uint)room);
        ObservationIncrement(ref sceneFrames);obsAvailable|=ObservationScenes|ObservationWeather|ObservationDraws;
        if(room<0||room>=32)obsInvalid|=ObservationRoomInvalid;else roomMask|=1u<<room;
        if(kind<0||kind>=32)obsInvalid|=ObservationSequenceInvalid;else sceneKinds|=1u<<kind;
        ObservationBounds(ref playerMinX,ref playerMaxX,playerX,first);ObservationBounds(ref playerMinZ,ref playerMaxZ,playerZ,first);
        if(cameraValid)
        {
            bool firstCamera=cameraScenes==0;
            ObservationBounds(ref eyeMinX,ref eyeMaxX,eyeX,firstCamera);ObservationBounds(ref eyeMinY,ref eyeMaxY,eyeY,firstCamera);ObservationBounds(ref eyeMinZ,ref eyeMaxZ,eyeZ,firstCamera);
            ObservationBounds(ref targetMinX,ref targetMaxX,targetX,firstCamera);ObservationBounds(ref targetMinY,ref targetMaxY,targetY,firstCamera);ObservationBounds(ref targetMinZ,ref targetMaxZ,targetZ,firstCamera);
            ObservationIncrement(ref cameraScenes);obsAvailable|=ObservationCamera;
        }
        else
        {
            uint missing=drawCounts>>16;
            if(missing==65535)obsInvalid|=ObservationCounterOverflow;else drawCounts+=1u<<16;
            // Menu/map/loading presentations are observations too. Their lack
            // of a world camera is explicit, rather than a missing sample.
            if(kind==0||kind==1||kind==5)obsInvalid|=ObservationCameraMissing;
        }
        if((remoteDraw&~7u)!=0||(npcDraw&~((1u<<Town.SavedVillagerCount)-1u))!=0)obsInvalid|=ObservationDrawInvalid;
        weatherAll=first?weather:weatherAll&weather;weatherAny|=weather;
        npcAll=first?npcDraw:npcAll&npcDraw;npcAny|=npcDraw;remoteAll=first?remoteDraw:remoteAll&remoteDraw;remoteAny|=remoteDraw;
        uint npcCount=CountBits(npcDraw),remoteCount=CountBits(remoteDraw);
        if(first)drawCounts=(drawCounts&0xffff0000u)|npcCount|(npcCount<<4)|(remoteCount<<8)|(remoteCount<<12);
        else drawCounts=(drawCounts&0xffff0000u)|Math.Min(drawCounts&15,npcCount)|(Math.Max((drawCounts>>4)&15,npcCount)<<4)|
            (Math.Min((drawCounts>>8)&15,remoteCount)<<8)|(Math.Max((drawCounts>>12)&15,remoteCount)<<12);
    }
    public void ObserveSceneConnection(uint sequence,bool online,uint epoch,uint slot,uint generation,bool rosterFresh,uint roster,
        bool upgradeValidated,int requestProtocolLength,uint requestProtocolHash,int status,int responseProtocolLength,uint responseProtocolHash,
        bool pongValidated,uint header0,uint header1,uint header2)
    {
        if(Frozen)return;
        if(sceneFrames==0||sequence!=lastScene||connectionObserved){obsInvalid|=ObservationSequenceInvalid;return;}
        bool first=connectionScenes==0;connectionObserved=true;ObservationIncrement(ref connectionScenes);obsAvailable|=ObservationConnection;
        if(!online){epoch=0;slot=255;generation=0;roster=0;rosterFresh=false;}
        if(first){firstEpoch=epoch;firstSlot=slot;firstConnection=generation;}
        else
        {
            if(lastEpoch!=epoch){ObservationIncrement(ref epochChanges);obsInvalid|=ObservationEpochChanged;}
            if(lastSlot!=slot){ObservationIncrement(ref slotChanges);obsInvalid|=ObservationSlotChanged;}
            if(lastConnection!=generation){ObservationIncrement(ref connectionChanges);obsInvalid|=ObservationConnectionChanged;}
        }
        lastEpoch=epoch;lastSlot=slot;lastConnection=generation;
        if(online&&(epoch==0||slot>=3||generation==0||(roster&~7u)!=0||(remoteAny&(1u<<(int)slot))!=0))obsInvalid|=ObservationDrawInvalid;
        rosterAll=first?roster:rosterAll&roster;rosterAny|=roster;
        if(online)
        {
            if(rosterFresh){ObservationIncrement(ref rosterScenes);obsAvailable|=ObservationRoster;}
            else{ObservationIncrement(ref rosterMissing);obsInvalid|=ObservationRosterMissing;}
            bool publicUpgrade=upgradeValidated&&requestProtocolLength>0&&requestProtocolLength==responseProtocolLength&&requestProtocolHash==responseProtocolHash&&status==101;
            if(publicUpgrade)
            {
                if(upgradeScenes!=0&&(requestLength!=(uint)requestProtocolLength||requestHash!=requestProtocolHash||responseStatus!=(uint)status||responseLength!=(uint)responseProtocolLength||responseHash!=responseProtocolHash))obsInvalid|=ObservationProtocolInvalid;
                requestLength=(uint)requestProtocolLength;requestHash=requestProtocolHash;responseStatus=(uint)status;responseLength=(uint)responseProtocolLength;responseHash=responseProtocolHash;
                ObservationIncrement(ref upgradeScenes);obsAvailable|=ObservationUpgrade;
            }
            else obsInvalid|=ObservationProtocolInvalid;
            if(pongValidated&&((header0&255)==Online.OnlineWire.Version)&&((header0>>8)&255)==(uint)Online.OnlineFrameType.Pong&&(header0>>16)==0&&header1==epoch&&header2==slot)
            {
                if(pongScenes!=0&&(pong0!=header0||pong1!=header1||pong2!=header2))obsInvalid|=ObservationProtocolInvalid;
                pong0=header0;pong1=header1;pong2=header2;ObservationIncrement(ref pongScenes);obsAvailable|=ObservationPong;
            }
            else obsInvalid|=ObservationProtocolInvalid;
        }
    }
    private static uint CountBits(uint value){uint count=0;while(value!=0){count+=value&1;value>>=1;}return count;}
    private void FreezeObservations()
    {
        if(sceneFrames>0)
        {
            if(sceneFrames==Total&&connectionScenes==sceneFrames&&connectionObserved)obsAvailable|=ObservationComplete;
            else obsInvalid|=ObservationCoverageInvalid;
        }
    }
    public uint ObservationWord(int index)=>index switch
    {
        0=>1,1=>obsAvailable,2=>obsInvalid,3=>sceneFrames,4=>firstScene,5=>lastScene,6=>startClockLow,7=>startClockHigh,8=>endClockLow,9=>endClockHigh,
        10=>firstRoom,11=>lastRoom,12=>roomMask,13=>sceneKinds,14=>playerMinX,15=>playerMaxX,16=>playerMinZ,17=>playerMaxZ,
        18=>eyeMinX,19=>eyeMaxX,20=>eyeMinY,21=>eyeMaxY,22=>eyeMinZ,23=>eyeMaxZ,24=>targetMinX,25=>targetMaxX,26=>targetMinY,27=>targetMaxY,28=>targetMinZ,29=>targetMaxZ,
        30=>weatherAll,31=>weatherAny,32=>npcAll,33=>npcAny,34=>remoteAll,35=>remoteAny,36=>rosterAll,37=>rosterAny,38=>rosterScenes,39=>rosterMissing,
        40=>firstEpoch,41=>lastEpoch,42=>epochChanges,43=>firstSlot,44=>lastSlot,45=>slotChanges,46=>upgradeScenes,47=>requestLength,48=>requestHash,49=>responseStatus,50=>responseLength,51=>responseHash,
        52=>pong0,53=>pong1,54=>pong2,55=>pongScenes,56=>firstConnection,57=>lastConnection,58=>connectionChanges,59=>drawCounts,
        60=>adapterCount,61=>adapterSequence,62=>adapterClockLow,63=>adapterClockHigh,_=>0
    };
}
