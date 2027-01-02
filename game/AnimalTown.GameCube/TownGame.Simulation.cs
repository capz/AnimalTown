using AnimalTown;
using Dolphin.Input;
using Dolphin.Diagnostics;
using Dolphin.Timing;

internal sealed partial class TownGame
{
    internal const int IdleClip=2;
    internal const int AutomaticRunTicks=3*30;
    private int walkingTicks;
    private readonly TownDaylight daylight=new TownDaylight();
    private readonly DebugWeather weather=new DebugWeather();
    private bool weatherClockStarted;
    private readonly KobanDuty kobanDuty=new KobanDuty();
    private bool officerLoaded=false;
    partial void AnimateKobanOfficer();
    partial void StepShopkeeper();
    partial void RetireSnowResources();
    partial void InitializeJobs();
    partial void RecordFallFootstep(float beforeX,float beforeZ);

    internal void Step(ControllerState pad)
    {
#if ANIMALTOWN_ONLINE_PLAY
        if(session.Online!=null){OnlineStep(pad);return;}
#endif
        if(resourcesReady)RefreshResidencyDemand(Clock.Timestamp);
        if(!resourcesReady||room==0&&!terrain.Ready){walkingTicks=0;playerRunning=false;runningMinimap.Update(Clock.Timestamp,false,false);return;}
        bool running=false,movedByInput=false;float beforeX=state.X,beforeZ=state.Z;
        moveClip=-1; // UI focus must not leave the player walking in place.
        bool simulateWorld=session.Draft==null;
        tick++;
        if(tick%30==0||simulateWorld&&!weatherClockStarted)ReadWeatherClock();
        if(simulateWorld&&tick%30==0&&(tick%900==0||townClock.TownDay>state.Town.Day)){
            ReconcileDay();
        }
        if(simulateWorld){
            UpdateWeather();
            // Outdoor snowfall continues while the player is inside.
            if(state.Town.Traffic.Snow!=null)state.Town.Traffic.Snow.TickSnowfall(weather.Snowing(0));
        }
        if(screen=="dialogue"&&typeAt<message.Length){
            typeAt++;
            if(typeAt==message.Length)dialogueVoice.Stop();
            else if(++voiceTick%3==0&&dialogueVoice.Available&&!dialogueVoice.Pulse())DebugOverlay.WriteLine("Dialogue audio unavailable; continuing text");
        }
#if ANIMALTOWN_ONLINE_PLAY
        if(session.PostcardDeparture is { } departure)
        {
            movedByInput=WalkToPostcardFlight(departure);
            if(session.Flight.Active||TravelRestartRequested)return;
        }
        else
#endif
        if(screen=="world"||screen=="plot")
        {
            float inputX=pad.Stick.X,inputY=pad.Stick.Y;
            if(!pad.DPadDown.IsHeld)leavingDecor=false;
            int held=(int)pad.HeldButtons;
            if(leavingDecor)held&=~MenuNavigation.Down;
            if(room!=0&&inputX*inputX+inputY*inputY<PlayerMovement.DeadZone*PlayerMovement.DeadZone){inputX=((held&2)!=0?1:0)-((held&1)!=0?1:0);inputY=((held&8)!=0?1:0)-((held&4)!=0?1:0);}
            if(room!=0){indoorCamera.Configure(BuildingWorld.Definition(state,BuildingWorld.Building(room)));indoorCamera.Tick(pad.L.IsHeld&&pad.R.IsHeld?0:pad.CStick.X,pad.L.WasPressed&&!pad.R.IsHeld);indoorCamera.Movement(inputX,inputY,out inputX,out inputY);}
            bool run=pad.B.IsHeld||walkingTicks>=AutomaticRunTicks;
            if(!villagers.Doors.Busy(0)&&!(pad.L.IsHeld&&pad.R.IsHeld)&&PlayerMovement.Move(state,room,inputX,inputY,room==0?held:0,run,out float dx,out float dz,simulateWorld,officerLoaded?kobanDuty:null))
            {
                facingYaw=PlayerMovement.Yaw(dx,dz);PlayerMovement.Target(dx,dz,out faceX,out faceZ);
                movedByInput=state.X!=beforeX||state.Z!=beforeZ;
                int clip=run?1:0;moveClip=clip;running=run&&movedByInput;desiredPlayerSpeed=1.05f;
                RecordFallFootstep(beforeX,beforeZ);
            }
        }
        // Count completed movement steps, independent of render rate. The
        // first 90 steps walk; the next uses the existing B-run path. Saturate
        // one counter without clock reads, timers, allocations or save fields.
        if(movedByInput){if(walkingTicks<AutomaticRunTicks)walkingTicks++;}
        else walkingTicks=0;
        // Menus own player input, never the live town simulation. Only the
        // uncommitted onboarding preview stays frozen.
        if(simulateWorld){
            RefreshResidencyDemand(Clock.Timestamp);
            int oldRoom=room;villagers.Tick(state);
            kobanDuty.Tick(state,screen=="lost"||screen=="dialogue",villagers.Doors.Owner(KobanSite.Building)>=0);
            AnimateKobanOfficer();
            StepShopkeeper();
            if(room!=oldRoom){walkingTicks=0;facingYaw=state.Facing;faceX=0;faceZ=room==0?1:-1;indoorCamera.Reset();}
        }
        if(villagers.Doors.Busy(0)){
            walkingTicks=0;
            facingYaw=state.Facing;
            if(villagers.Doors.Moving(0)){moveClip=0;desiredPlayerSpeed=1;}
        }
        if(simulateWorld)state.Town.Traffic.Tick(state.Town);
        if(simulateWorld&&state.Town.Jobs.Initialized&&state.ResidentJobs.Enabled)state.ResidentJobs.TickWorld(beforeX,beforeZ);
        if(simulateWorld){
            // The town always runs behind overlays. Only the job cooldown's
            // separate active clock excludes menus, dialogue and loading.
            var jobs=state.Town.JobState;
            if(room==0&&!villagers.Doors.Busy(0))state.ObserveJobAcre((int)state.X/Town.ScreenTileSize+(int)state.Z/Town.ScreenTileSize*Town.ScreenColumns);
            if(screen=="world"&&!villagers.Doors.Busy(0))state.AdvanceJobClock(AnimalTown.Jobs.JobRulesV1.ActiveTicksPerSecond/30);
        }
        runningMinimap.Update(Clock.Timestamp,running,screen=="world"&&room==0&&waterInspection==0&&!cliffPreview);
        playerRunning=running;
        state.Facing=facingYaw;cachedPlayerHeight=PlayerHeight();if(room==0)RenderView.Prepare(state.X,state.Z,cachedPlayerHeight);
        StepActorAnimation(0,state.Species,moveClip);
        for(int i=1;i<BuildingWorld.Actors;i++){
            bool inScene=simulateWorld&&state.NpcPresent(i-1)&&state.Town.NpcAt(i-1).Space==room;
            bool moving=inScene&&villagers.Moving[i-1];
            if(moving!=villagersMoving[i-1]){
                villagersMoving[i-1]=moving;restartClips[i]=moving;
            }
            if(inScene)StepActorAnimation(i,state.NpcSpecies(i-1),moving?0:-1);
            else animationClock.Reset(i);
        }
    }
    private void StepActorAnimation(int actor,int species,int movementClip)
    {
        bool idle=visualOverrides[actor]?visualIdle[actor]:hasIdleClip[species];
        int clip=movementClip<0&&idle?IdleClip:movementClip;
        animationClock.Step(actor,clip,visualOverrides[actor]?visualAnimated[actor]:models[species]?.Animations.Count>0);
    }
    private int weatherDay;
    private int EnvironmentMinute=>renderDebug.EffectiveMinute(townClock.MinuteOfDay);
    private void UpdateDaylight()=>daylight.Update(state.Town.DaylightLocation,townClock,Clock.Timestamp,renderDebug.TimeOverride);
    private void UpdateWeather()
    {
        int season=terrain.SeasonAt(month,renderDebug.SeasonOverride);
        weather.Update(state.Town.Seed,weatherDay,EnvironmentMinute,season,events.Weather==0);
        var traffic=state.Town.Traffic;
        bool hadSnow=traffic.Winter;
        traffic.UpdateSnow(season==3,weather.SnowAllowed);
        if(hadSnow&&!traffic.Winter)RetireSnowResources();
        weatherClockStarted=true;
    }
    private readonly TownEventCalendar events=new TownEventCalendar();
#if ANIMALTOWN_ONLINE_PLAY
    private int calendarRevision=-1;
    private long receivedAt;
#endif
    private int jobClockSecond;
    private long JobNow=>(long)weatherDay*86400+townClock.MinuteOfDay*60+jobClockSecond;
    private void ReadWeatherClock()
    {
        bool missingClock=!townClock.Valid;
#if ANIMALTOWN_ONLINE_PLAY
        var online=session.Online?.State;
        if(online!=null&&online.CalendarRevision>0){
            long now=Clock.Timestamp;
            if(online.CalendarRevision!=calendarRevision){
                receivedAt=now;calendarRevision=online.CalendarRevision;
            }
            // Never project a new day's offers ahead of the host's checkpoint.
            long utc=Math.Min(online.HostBoundaryUtc-1,online.CalendarUtc+(now-receivedAt)/1000000);
            long local=CalendarMath.FromUtc(utc,online.HostZone).LocalSeconds;
            townClock.UpdateLocal(local);
            jobClockSecond=(int)(local%60);
        }else
#endif
        {
            // The native bridge latches seconds alongside the packed date.
            townClock.Update(NativeCalendar.ReadClock());
            if(townClock.Valid)jobClockSecond=NativeCalendar.ReadSecond();
        }
        weatherDay=CalendarMath.EpochDay+townClock.CivilDay;
        UpdateDaylight();
        if(state.IsOnlineProjection){
            day=state.Town.Day;month=state.Town.Month;
            events.Preview(state,JobNow);
        }else if(!townClock.Valid){
            events.Preview(state,JobNow);
        }else if(session.Draft==null){
            if(state.Town.CalendarZone==0&&state.Town.DaylightLocation!=0)
                state.Town.CalendarZone=state.Town.DaylightLocation;
            if(missingClock&&resourcesReady&&!JobsLive)InitializeJobs();
            state.AdvanceNpcVisitClock(JobNow);
            if(state.Town.Jobs.Initialized&&state.ResidentJobs.Enabled)state.ResidentJobs.AdvanceTo(JobNow);
            events.Update(state,JobNow);
        }
        TownMusic.SelectDay(events.Music>=0?events.Music:Math.Max(day,state.Town.Day));
    }
    private void ReconcileDay()
    {
        if(!townClock.Valid)return;
        int prior=state.Town.Day;
        ReadCalendarDate();
        state.Rollover(day,month);
        if(prior!=state.Town.Day){
            TownMusic.SelectDay(events.Music>=0?events.Music:day);
        }
    }
    private void ReadCalendarDate()
    {
        if(state.IsOnlineProjection)return;
        day=Math.Max(townClock.TownDay,state.Town.Day);
        month=CalendarMath.Month(day);
    }
    private void ReadCalendar(){ReadWeatherClock();ReadCalendarDate();}
    private float PlayerHeight()=>room==0?TerrainElevation.At(state.Town,state.X,state.Z):0;
}
