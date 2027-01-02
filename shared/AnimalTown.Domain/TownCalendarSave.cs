namespace AnimalTown;

public sealed partial class Town
{
    internal const int ReceiptCount=TownEventCalendar.EventCount*(1+GameState.ProfileCount);
    internal bool HasCalendar
    {
        get{
            if(CalendarZone!=0)return true;
            for(int i=0;i<ReceiptCount;i++)if(EventReceipts[i]!=0)return true;
            return false;
        }
    }
    internal void RestoreCalendarName(string name)
    {
        if(name.Length==0)ChosenName="";
        else RestoreName(name);
    }
    internal void ClearCalendar()
    {
        CalendarZone=0;
        Array.Clear(EventReceipts,0,ReceiptCount);
    }
}
