using AnimalTown.Jobs;

namespace AnimalTown;

public sealed partial class Town
{
    // One high-water mark per event for the public notice and each local profile.
    // The slot and the anchor date, not the content version, identify an occurrence.
    public readonly int[] EventReceipts=new int[ReceiptCount];
    public void ClearEventProfile(int profile)
    {
        if((uint)profile>=GameState.ProfileCount)throw new ArgumentOutOfRangeException(nameof(profile));
        Array.Clear(EventReceipts,(profile+1)*TownEventCalendar.EventCount,TownEventCalendar.EventCount);
    }
}

public enum EventPhase { Inactive, Announced, Preparing, Active, FollowUp, Suppressed }

// All seconds here denote LOCAL civil labels. The server and offline RTC adapters
// supply the very same format. No UTC offset, filesystem or random state is read.
public sealed partial class TownEventCalendar
{
    private const int Annual=0,Nth=1,Weekly=2,Generated=3,Birthday=4;
    private const int Civil=1,MarketFlag=2,Clear=4,Bloom=8;
    private const int Plaza=1,FirstBirthday=10;
    private const long Day=86400L;
    private static int Rule(int id)=>Rows[id*8];
    private static int Kind(int id)=>Rule(id)&255;
    private static int Priority(int id)=>Rows[id*8+6]&255;
    private static int Channel(int id)=>(Rows[id*8+6]>>8)&255;
    private static bool Flag(int id,int flag)=>(Rows[id*8+6]&(flag<<16))!=0;
    private static int Effects(int id)=>Rows[id*8+7];
    private static int Prize(int id)=>(Effects(id)>>16)&255;
    private static int Goal(int id)=>Effects(id)>>24;
    private static int Duration(int id)=>Rows[id*8+2]*60;
    private readonly int[] anchors=new int[EventCount],notices=new int[EventCount];
    private readonly EventPhase[] phases=new EventPhase[EventCount];
    private GameState? current;
    private int seed,roster,highest;
    private long observed;
    private bool preview,canWrite;
    public long NextTransition {get;private set;}
    public int NoticeCount {get;private set;}
    public bool Blossoms {get;private set;}
    public bool Market {get;private set;}
    public bool Festival {get;private set;}
    public int Decoration {get;private set;}
    public int Visitor {get;private set;}=-1;
    public int Weather {get;private set;}=-1;
    public int Music {get;private set;}=-1;

    private static int Weekday(int date)=>(date+3)%7; // Monday=0. RTC covers 2000-2099.
    private static int First(int year,int month)=>(int)(JobCalendar.At(year,month,1)/Day);
    private static int WeekOffset(int seed,int monday)
    {
        uint h=unchecked((uint)seed*2654435761u+(uint)monday*2246822519u);
        h=unchecked((h^(h>>16))*3266489917u);
        return (int)((h^(h>>13))%5);
    }
    private static int BirthdayNumber(GameState state,int resident)
    {
        // Stable across boots and language-independent. The console has no player
        // birthday field. Each resident's own name seeds a date with no leap hole.
        string name=state.Town.Residents[resident].Name;
        uint h=17;
        for(int i=0;i<name.Length;i++)h=unchecked(h*31+name[i]);
        return (int)(h%336);
    }
    private static int Roster(GameState state)
    {
        int value=0;
        for(int i=0;i<Town.LocalResidentCount;i++)
            value=unchecked(value*1009+BirthdayNumber(state,i)*2+(state.ResidentPresent(i)?1:0));
        return value;
    }
    // offset -1/0/+1 considers prior anchors crossing the year, month or week,
    // the current occurrence and the next possible advance notice.
    private static int Anchor(GameState state,int id,int basis,int year,int month,int offset)
    {
        int rule=Rule(id),kind=rule&255,m=(rule>>8)&255,d=(rule>>16)&255;
        if(kind==Weekly||kind==Generated){
            int monday=basis-Weekday(basis)+7*offset;
            return monday+(kind==Weekly?d:1+WeekOffset(state.Town.Seed,monday));
        }
        if(kind==Nth&&m==0){
            int serial=year*12+month-1+offset;
            year=serial/12;m=serial%12+1;
        }else year+=offset;
        if(kind==Birthday){
            int n=BirthdayNumber(state,id-FirstBirthday);
            m=n/28+1;d=n%28+1;
        }
        if(kind==Nth){
            int first=First(year,m);
            d=1+(d+7-Weekday(first))%7+7*((rule>>24)-1);
            if(d>28&&first+d-1>=First(year+(m==12?1:0),m%12+1))return -1;
        }
        if(m==2&&d==29&&year%4!=0)return -1;
        return First(year,m)+d-1;
    }
    private static long Start(int id,int anchor)
    {
        int seconds=Rows[id*8+1]*60;
        return anchor*Day+seconds+(!Flag(id,Civil)&&seconds<CalendarMath.Boundary?Day:0);
    }
    public long PreviewStart(GameState state,int id,long localSeconds)
    {
        if((uint)id>=EventCount)throw new ArgumentOutOfRangeException(nameof(id));
        int basis=Flag(id,Civil)?(int)(localSeconds/Day):CalendarMath.Day(localSeconds);
        JobCalendar.Date(basis*Day,out int year,out int month,out _);
        for(int i=0;i<=8;i++){
            int anchor=Anchor(state,id,basis,year,month,i);
            if(anchor>=0)return Start(id,anchor);
        }
        throw new InvalidOperationException("No valid calendar occurrence");
    }

    private void Transition(long time)
    {
        if(time>observed&&time<NextTransition)NextTransition=time;
    }
    private void Resolve(int id,int basis,int year,int month)
    {
        phases[id]=EventPhase.Inactive;
        for(int i=-1;i<=1;i++){
            int anchor=Anchor(current!,id,basis,year,month,i);
            if(anchor<0)continue;
            long start=Start(id,anchor),end=start+Duration(id);
            long announce=start-Rows[id*8+3]*Day;
            long preparation=start-Rows[id*8+4]*Day;
            long expire=end+Rows[id*8+5]*3600L;
            if(observed>=expire)continue;
            if(observed<announce){Transition(announce);break;}
            anchors[id]=anchor;
            if(observed<preparation){phases[id]=EventPhase.Announced;Transition(preparation);}
            else if(observed<start){phases[id]=EventPhase.Preparing;Transition(start);}
            else if(observed<end){phases[id]=EventPhase.Active;Transition(end);}
            else{phases[id]=EventPhase.FollowUp;Transition(expire);}
            break;
        }
    }
    private static bool Wins(int id,int other)
        =>other<0||Priority(id)>Priority(other)||(Priority(id)==Priority(other)&&id<other);
    private bool Before(int id,int other)
    {
        if(phases[id]!=phases[other]){
            if(phases[id]==EventPhase.Active||phases[other]==EventPhase.FollowUp)return true;
            if(phases[other]==EventPhase.Active||phases[id]==EventPhase.FollowUp)return false;
        }
        long a=Start(id,anchors[id]),b=Start(other,anchors[other]);
        return a<b||a==b&&Wins(id,other);
    }
    private void Activate(GameState state)
    {
        Market=Festival=Blossoms=false;
        Visitor=Music=Weather=highest=-1;Decoration=NoticeCount=0;
        int plaza=-1,decor=-1,music=-1;
        for(int id=0;id<EventCount;id++)
            if(phases[id]==EventPhase.Active&&Channel(id)==Plaza&&Wins(id,plaza))plaza=id;
        for(int id=0;id<EventCount;id++){
            var phase=phases[id];
            if(phase==EventPhase.Inactive)continue;
            if(phase==EventPhase.Active&&Channel(id)==Plaza&&id!=plaza){
                phases[id]=EventPhase.Suppressed;
                continue;
            }
            int slot=NoticeCount++;
            while(slot>0&&Before(id,notices[slot-1])){
                notices[slot]=notices[slot-1];slot--;
            }
            notices[slot]=id;
            if((phase==EventPhase.Active||phase==EventPhase.Preparing)&&(Effects(id)&255)!=0&&
               (decor<0||phase>phases[decor]||phase==phases[decor]&&Wins(id,decor)))decor=id;
            if(phase!=EventPhase.Active)continue;
            if(Wins(id,highest))highest=id;
            if(Flag(id,Bloom))Blossoms=true;
            if(Flag(id,Clear))Weather=0;
            if(((Effects(id)>>8)&255)>0&&Wins(id,music))music=id;
        }
        if(decor>=0)Decoration=Effects(decor)&255;
        if(music>=0)Music=((Effects(music)>>8)&255)-1;
        if(plaza>=0){
            Market=Flag(plaza,MarketFlag);Festival=!Market;
            if(Market){
                int first=WeekOffset(seed,anchors[plaza]);
                for(int n=0;n<Town.LocalResidentCount;n++){
                    int npc=(first+n)%Town.LocalResidentCount;
                    if(state.ResidentPresent(npc)&&phases[FirstBirthday+npc]!=EventPhase.Active){
                        Visitor=npc;break;
                    }
                }
            }
        }
    }

    private bool Refresh(GameState state,long localSeconds,bool simulate)
    {
        int fingerprint=Roster(state);
        bool writer=!simulate&&!state.IsOnlineProjection&&!state.Visiting;
        if(current==state&&preview==simulate&&canWrite==writer&&seed==state.Town.Seed&&
           fingerprint==roster&&localSeconds>=observed&&localSeconds<NextTransition){
            observed=localSeconds;
            return false;
        }
        current=state;seed=state.Town.Seed;roster=fingerprint;
        preview=simulate;canWrite=writer;observed=localSeconds;
        int civil=(int)(localSeconds/Day),town=CalendarMath.Day(localSeconds);
        NextTransition=(civil+1)*Day;
        Transition((town+1)*Day+CalendarMath.Boundary);
        JobCalendar.Date(civil*Day,out int cy,out int cm,out _);
        JobCalendar.Date(town*Day,out int ty,out int tm,out _);
        for(int id=0;id<EventCount;id++){
            if(Flag(id,Civil))Resolve(id,civil,cy,cm);
            else Resolve(id,town,ty,tm);
        }
        Activate(state);
        if(!writer||town<state.Town.Day)return false;
        bool changed=false;
        for(int i=0;i<NoticeCount;i++){
            int id=notices[i];
            if(phases[id]==EventPhase.FollowUp||state.Town.EventReceipts[id]>=anchors[id])continue;
            state.Town.EventReceipts[id]=anchors[id];changed=true;
        }
        return changed;
    }
    public bool Update(GameState state,long localSeconds)=>Refresh(state,localSeconds,false);
    public void Preview(GameState state,long localSeconds)=>Refresh(state,localSeconds,true);
    public EventPhase Phase(int id)=>phases[id];
    public string Name(int id)
    {
        if(Kind(id)==Birthday&&current!=null)return current.Town.Residents[id-FirstBirthday].Name+"'s birthday";
        return Titles[id];
    }
    public string Summary=>highest>=0?Name(highest):NoticeCount>0?"Next: "+Name(notices[0]):"No events today";
    public string NoticeHeading(int index)=>Name(notices[index]);
    public string NoticeBody(int index)
    {
        int id=notices[index];
        long start=Start(id,anchors[id]);
        string text=JobCalendar.Display(start)+" - "+JobCalendar.Display(start+Duration(id))+". ";
        if(phases[id]==EventPhase.FollowUp)return text+"Thank you for celebrating with us!";
        text+=Hints[id];
        if(Flag(id,MarketFlag)&&phases[id]==EventPhase.Active&&Visitor>=0)
            text+=" Hosted by "+current!.Town.Residents[Visitor].Name+".";
        return text;
    }
    public string Rumour(int npc)
    {
        if(NoticeCount==0||(uint)npc>=Town.LocalResidentCount)return "";
        int at=phases[FirstBirthday+npc]==EventPhase.Active?FirstBirthday+npc:notices[npc%NoticeCount];
        if(phases[at]==EventPhase.FollowUp)return "I hope you enjoyed "+Name(at)+"!";
        if(phases[at]==EventPhase.Active){
            if(Flag(at,MarketFlag)&&Visitor>=0)
                return "Ask "+current!.Town.Residents[Visitor].Name+" about "+Name(at)+"!";
            return Hints[at];
        }
        return Name(at)+" starts on "+JobCalendar.Display(Start(at,anchors[at]))+".";
    }
    public string TryCelebrate(GameState state,int npc)=>TryCelebrate(state,state,npc);
    public string TryCelebrate(GameState state,GameState recipient,int npc)
    {
        if(!canWrite||current!=state||state.IsOnlineProjection||recipient.IsOnlineProjection||
           recipient.Visiting||(uint)npc>=Town.LocalResidentCount||!state.ResidentPresent(npc)||
           CalendarMath.Day(observed)<state.Town.Day)return "";
        int best=-1,owner=(recipient.ActiveProfile+1)*EventCount;
        for(int id=0;id<EventCount;id++){
            if(phases[id]!=EventPhase.Active||recipient.Town.EventReceipts[owner+id]>=anchors[id])continue;
            if(Kind(id)==Birthday&&id-FirstBirthday!=npc)continue;
            if(Flag(id,MarketFlag)&&Visitor>=0&&npc!=Visitor)continue;
            if(Goal(id)!=0&&recipient.Find(Goal(id))<0)continue;
            if(Wins(id,best))best=id;
        }
        if(best<0||!recipient.Receive(Prize(best)))return "";
        recipient.Town.EventReceipts[owner+best]=anchors[best];
        string greeting=Kind(best)==Birthday?"Thanks for remembering my birthday!":
            Goal(best)!=0?"You did it! You've won the "+Name(best)+" prize!":"Happy "+Name(best)+"!";
        return greeting+" Here's a little something for you: "+Catalog.Items[Prize(best)].Name+".";
    }
}
