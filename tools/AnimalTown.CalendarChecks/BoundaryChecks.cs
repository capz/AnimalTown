using AnimalTown;
using AnimalTown.Jobs;

static partial class Program
{
    static partial void JobChecks();
    static partial void OtherChecks()
    {
        JobChecks();
        var clock=new TownClock();
        clock.Update(0);
        Check(!clock.Valid&&clock.CivilDay==0,"missing RTC has a display date only");
        long instant=JobCalendar.At(2028,2,29,5);
        clock.UpdateLocal(instant);
        clock.Update(0);
        Check(!clock.Valid&&clock.TownDay==instant/86400,"invalid RTC cannot rewind time");
        clock.UpdateLocal(instant);
        Check(clock.Valid,"clock recovers even during the same minute");
        foreach(int zone in new[]{0,1,6,-1051,-1,-1561}){
            foreach(var date in new[]{(2000,1,1),(2028,2,29),(2028,3,1),(2027,1,1),(2099,12,31)}){
                long local=JobCalendar.At(date.Item1,date.Item2,date.Item3,5);
                long utc=CalendarMath.ToUtc(local,zone);
                foreach(int offset in new[]{-18000,-1,0,1}){
                    var host=CalendarMath.FromUtc(utc+offset,zone);
                    clock.UpdateLocal(local+offset);
                    int expected=(int)(local/86400)-(offset<0?1:0);
                    Check(host.LocalSeconds==local+offset&&host.TownDay==expected&&clock.TownDay==expected,"same wall time and gameplay date");
                    var actual=DateTimeOffset.FromUnixTimeSeconds(expected*86400L);
                    Check(host.TownMonth==actual.Year*12+actual.Month-1&&clock.TownMonth==host.TownMonth,"gameplay month");
                    Check(host.NextBoundaryUtc==utc+(offset>=0?86400:0),"exclusive boundary");
                }
            }
        }
        foreach(var transition in new[]{(3,27,23),(10,30,25)}){
            long local=JobCalendar.At(2027,transition.Item1,transition.Item2,5);
            long start=CalendarMath.ToUtc(local,1);
            Check(CalendarMath.FromUtc(start,1).NextBoundaryUtc-start==transition.Item3*3600,"Amsterdam DST");
        }
        Check(CalendarMath.BindOffset(19800,0)==-1051&&CalendarMath.BindOffset(0,0)==-721,"Classic binding");
        Check(CalendarMath.BindOffset(80000,0)==0&&CalendarMath.BindOffset(300,0)==0,"reject implausible samples");
        var state=new GameState(257);
        long now=JobCalendar.At(2028,1,1,5);
        var prior=CalendarMath.FromLocal(now-1);
        var today=CalendarMath.FromLocal(now);
        state.Rollover(prior.TownDay,prior.TownMonth);
        state.Savings=10000;
        state.Rollover(today.TownDay,today.TownMonth);
        state.Rollover(prior.TownDay,prior.TownMonth);
        state.Rollover(today.TownDay,today.TownMonth);
        Check(state.Savings==10050&&state.Town.Day==today.TownDay,"no double interest");
        var old=SplitSaveCodec.Encode(state);
        Check(SplitSaveCodec.ReadVersion(old[0])==11,"unbound legacy");
        state=SplitSaveCodec.Decode(old);
        state.Town.CalendarZone=-1051;
        state.Town.EventReceipts[79]=today.TownDay;
        var copy=SplitSaveCodec.Decode(SplitSaveCodec.Encode(state));
        Check(copy.Town.CalendarZone==-1051&&copy.Town.EventReceipts[79]==today.TownDay,"portable calendar");
        var card=new Card();
        state.Town.SetCardBinding(42,"0123456789ABCDEF0123456789ABCDEF");
        var repo=new SaveRepository(card);
        repo.Save(state);
        state.Town.EventReceipts[19]=today.TownDay;
        repo.SaveFromMenu(state);
        copy=new SaveRepository(card).Load()!;
        Check(copy.Town.CalendarZone==-1051&&copy.Town.EventReceipts.SequenceEqual(state.Town.EventReceipts),"menu checkpoint");
        var line=TownChat.Submit(state,"/calendar 2028-11-18 10:00 /givecash",true);
        var before=SaveCodec.Encode(state);
        Check(line.Kind==TownChatKind.Calendar&&CalendarPreview.Describe(state,now,line).Contains("Harvest"),"debug preview");
        Check(TownChat.Submit(state,"/calendar 2027-02-29 05:00",true).Kind==TownChatKind.Error,"invalid date");
        Check(TownChat.Submit(state,"/calendar",false).Kind==TownChatKind.Player,"debug gate");
        for(int i=0;i<TownEventCalendar.EventCount;i++){
            line=TownChat.Submit(state,"/event "+i,true);
            Check(line.Kind==TownChatKind.Event&&CalendarPreview.Describe(state,now,line).Contains("05:00"),"event preview");
        }
        Check(before.SequenceEqual(SaveCodec.Encode(state)),"simulation is read-only");
    }

    sealed class Card:ISaveStorage
    {
        readonly Dictionary<string,byte[]> files=new();
        public byte[] Read(string name)=>files.TryGetValue(name,out var bytes)?(byte[])bytes.Clone():throw new FileNotFoundException(name);
        public void Write(string name,byte[] bytes)=>files[name]=(byte[])bytes.Clone();
    }
}
