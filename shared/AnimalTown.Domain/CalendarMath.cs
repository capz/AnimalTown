namespace AnimalTown;

// LocalSeconds is a wall-clock label expressed on the Unix epoch. Only the
// authority adapter handles actual instants. DaylightZone indexes minutes from 2000.
public readonly struct CalendarSnapshot
{
    public readonly long LocalSeconds, NextBoundaryUtc;
    public readonly int TownDay, TownMonth;
    internal CalendarSnapshot(long local,int zone)
    {
        LocalSeconds=local;
        TownDay=CalendarMath.Day(local);
        TownMonth=CalendarMath.Month(TownDay);
        NextBoundaryUtc=CalendarMath.ToUtc((TownDay+1L)*86400+CalendarMath.Boundary,zone);
    }
}

public static class CalendarMath
{
    public const int Boundary=TownClock.DayRolloverMinute*60;
    public const int EpochDay=10957;
    private const long EpochSeconds=EpochDay*86400L;
    public const int MinZone=-1561;
    public static int Day(long localSeconds)
    {
        long shifted=localSeconds-Boundary;
        return (int)(shifted/86400)-(shifted%86400<0?1:0);
    }
    public static int Month(int townDay)
    {
        Jobs.JobCalendar.Date(townDay*86400L,out int year,out int month,out _);
        return year*12+month-1;
    }
    public static int BindOffset(long localSeconds,long utcSeconds)
    {
        long delta=localSeconds-utcSeconds;
        if(delta < -12*3600-120 || delta > 14*3600+120)return 0;
        int quarters=(int)((delta+(delta<0?-450:450))/900);
        if(Math.Abs(delta-quarters*900L)>120)return 0;
        return -(721+quarters*15);
    }
    public static bool ValidZone(int zone)=>zone>=MinZone&&zone<=DaylightLocations.Count&&(zone>=0||(-zone-721)%15==0);
    private static int Minutes(long seconds)
    {
        long delta=seconds-EpochSeconds;
        return (int)(delta/60)-(delta%60<0?1:0);
    }
    public static long ToUtc(long localSeconds,int zone)
    {
        if(zone==0)return localSeconds;
        if(zone<0)return localSeconds+(zone+721)*60L;
        int minute=Minutes(localSeconds);
        return localSeconds+(DaylightLocations.Get(zone).Zone.ToUtc(minute)-minute)*60L;
    }
    public static CalendarSnapshot FromLocal(long localSeconds)=>new CalendarSnapshot(localSeconds,0);
    public static CalendarSnapshot FromUtc(long unixSeconds,int zone)
    {
        int offset=zone==0?0:zone<0?-zone-721:DaylightLocations.Get(zone).Zone.OffsetAt(Minutes(unixSeconds));
        return new CalendarSnapshot(unixSeconds+offset*60L,zone);
    }
}

public sealed partial class Town
{
    private int calendarZone;
    public int CalendarZone
    {
        get=>calendarZone;
        set{
            if(!CalendarMath.ValidZone(value))throw new InvalidOperationException("Invalid calendar zone");
            calendarZone=value;
        }
    }
}
