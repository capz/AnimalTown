using AnimalTown.Jobs;

namespace AnimalTown;

// Debug simulations always use a separate read-only resolver. They cannot change
// the live clock, receive gifts, change weather, or write a notice receipt.
public static class CalendarPreview
{
    private static int Number(string text,int start,int length)
    {
        int value=0;
        for(int i=start;i<start+length;i++){
            int digit=text[i]-'0';
            if((uint)digit>9)return -1;
            value=value*10+digit;
        }
        return value;
    }
    public static bool TryDate(string text,out long local)
    {
        local=0;
        if(text.Length!=16||text[4]!='-'||text[7]!='-'||text[10]!=' '||text[13]!=':')return false;
        int year=Number(text,0,4),month=Number(text,5,2),day=Number(text,8,2);
        int hour=Number(text,11,2),minute=Number(text,14,2);
        if(year<2000||year>2099||month<1||month>12||day<1||day>31||hour<0||hour>=24||minute<0||minute>=60)return false;
        local=JobCalendar.At(year,month,1,hour,minute)+(day-1)*86400L;
        JobCalendar.Date(local,out _,out int actual,out _);
        return actual==month;
    }
    public static int EventId(string text)=>text.Length==1||text.Length==2?Number(text,0,text.Length):-1;
    public static string Describe(GameState state,long now,TownChatLine line)
    {
        var preview=new TownEventCalendar();
        if(line.Kind==TownChatKind.Event)now=preview.PreviewStart(state,line.Value,now);
        else if(line.Text.Length>0&&!TryDate(line.Text,out now))return "Use /calendar YYYY-MM-DD HH:MM";
        preview.Preview(state,now);
        long reset=(CalendarMath.Day(now)+1L)*86400+CalendarMath.Boundary;
        string title=line.Kind==TownChatKind.Event?preview.Name(line.Value):preview.Summary;
        if(line.Kind==TownChatKind.Event&&preview.Phase(line.Value)==EventPhase.Suppressed)title+=" (superseded)";
        return JobCalendar.Display(now)+" - "+title+". Next reset "+JobCalendar.Display(reset)+".";
    }
}
