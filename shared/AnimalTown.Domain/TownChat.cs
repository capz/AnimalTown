namespace AnimalTown;

public enum TownChatKind { Player,Attend,Error,Time,Season,Stats,Cloud,Network,Home,Cash,Helipad,Shop,Koban,Calendar,Event }

// Parsing has no side effects. The game applies debug actions only after
// checking the live debug flag on submission.
public readonly struct TownChatLine
{
    public readonly TownChatKind Kind;
    public readonly string Speaker,Text;
    public readonly int Villager,Value;
    public TownChatLine(TownChatKind kind,string speaker,string text,int villager=-1,int value=0)
    {Kind=kind;Speaker=speaker;Text=text;Villager=villager;Value=value;}
}

public static class TownChat
{
    public const int MaximumLength=120;
    public const string AttendUsage="Use /attend lowercase-name text";
    public static bool Supported(string text)
    {for(int i=0;i<text.Length;i++)if(text[i]<' '||text[i]>'~')return false;return true;}
    private static TownChatLine Error(string text)=>new TownChatLine(TownChatKind.Error,"",text);
    private static TownChatLine DebugCommand(string command,string argument)
    {
        TownChatKind kind;
        int value=0;
        switch(command){
            case "/calendar":
                if(argument.Length!=0&&!CalendarPreview.TryDate(argument,out _))return Error("Use /calendar YYYY-MM-DD HH:MM");
                kind=TownChatKind.Calendar;break;
            case "/event":
                value=CalendarPreview.EventId(argument);
                if((uint)value>=TownEventCalendar.EventCount)return Error("Use /event 0 to /event "+(TownEventCalendar.EventCount-1)+".");
                kind=TownChatKind.Event;break;
            case "/tod":
                if(argument.Length!=5||argument[2]!=':')return Error("Use /tod HH:MM (00:00 to 23:59).");
                for(int i=0;i<5;i++)
                    if(i!=2&&(argument[i]<'0'||argument[i]>'9'))return Error("Use /tod HH:MM (00:00 to 23:59).");
                int hour=(argument[0]-'0')*10+argument[1]-'0',minute=(argument[3]-'0')*10+argument[4]-'0';
                if(hour>=24||minute>=60)return Error("Use /tod HH:MM (00:00 to 23:59).");
                kind=TownChatKind.Time;value=hour*60+minute;break;
            case "/season":
                value=argument=="spring"?0:argument=="summer"?1:argument=="fall"?2:argument=="winter"?3:-1;
                if(value<0)return Error("Use /season spring, summer, fall or winter.");
                kind=TownChatKind.Season;break;
            case "/stats":
                if(argument!="on"&&argument!="off")return Error("Use /stats on or /stats off.");
                kind=TownChatKind.Stats;value=argument=="on"?1:0;break;
            default:
                if(argument.Length!=0)return Error("Unexpected command arguments.");
                switch(command){
                    case "/cloudup":kind=TownChatKind.Cloud;break;
                    case "/netup":kind=TownChatKind.Network;break;
                    case "/home":kind=TownChatKind.Home;break;
                    case "/givecash":kind=TownChatKind.Cash;break;
                    case "/heli":kind=TownChatKind.Helipad;break;
                    case "/shop":kind=TownChatKind.Shop;break;
                    case "/koban":kind=TownChatKind.Koban;break;
                    default:return Error("Unknown debug command.");
                }
                break;
        }
        return new TownChatLine(kind,"",argument,-1,value);
    }
    public static TownChatLine Submit(GameState state,string input,bool debugEnabled)
    {
        if(input==null||input.Length>MaximumLength)return Error("Messages can use up to "+MaximumLength+" characters.");
        if(!Supported(input))return Error("Use letters, numbers and punctuation.");
        string text=input.Trim();if(text.Length==0)return Error("Type a message first.");
        // Without debug menus, slash text is ordinary player speech. It never
        // invokes a hidden command, including after the flag changes mid-entry.
        if(!debugEnabled||text[0]!='/')return new TownChatLine(TownChatKind.Player,state.Name,text);
        // Never dispatch more than one command, including within /attend.
        for(int i=1;i<text.Length;i++){
            if(text[i]=='/'&&text[i-1]==' '){text=text.Substring(0,i).Trim();break;}
        }
        int commandEnd=text.IndexOf(' ');
        string command=commandEnd<0?text:text.Substring(0,commandEnd);
        string argument=commandEnd<0?"":text.Substring(commandEnd+1).Trim();
        if(command!="/attend")return DebugCommand(command,argument);
        if(commandEnd<0)return Error(AttendUsage);
        int start=commandEnd+1;while(start<text.Length&&text[start]==' ')start++;
        int end=start;while(end<text.Length&&text[end]!=' ')end++;
        if(start==end||end==text.Length)return Error(AttendUsage);
        for(int i=start;i<end;i++)if(text[i]<'a'||text[i]>'z')return Error("Use the villager's lowercase name.");
        int target=-1;
        for(int i=0;i<Town.NpcActorCount;i++){
            if(!state.NpcPresent(i))continue;
            string name=state.Town.NpcAt(i).Name;if(name.Length!=end-start)continue;
            bool same=true;
            for(int c=0;c<name.Length;c++){
                char value=name[c];if(value>='A'&&value<='Z')value=(char)(value+32);
                if(value!=text[start+c]){same=false;break;}
            }
            if(same){target=i;break;}
        }
        if(target<0)return Error("Villager not found. Use a lowercase name.");
        while(end<text.Length&&text[end]==' ')end++;
        if(end==text.Length)return Error(AttendUsage);
        return new TownChatLine(TownChatKind.Attend,state.Town.NpcAt(target).Name,text.Substring(end),target);
    }
}

// Chat and mail share the same controller keyboard and cached key labels.
// R provides spaces, so multiline entry can use the SP key for a newline.
public sealed class ChatEntry
{
    public const string Screen="chat";
    public const int Columns=10,Rows=5;
    private const string Keys="qwertyuiopasdfghjkl'zxcvbnm,./0123456789 !?-:;()@+";
    private readonly string[] lower=new string[Columns*Rows],upper=new string[Columns*Rows];
    public string Text {get;private set;}="";
    public string CountLabel {get;private set;}
    public int MaximumLength {get;}
    public bool Multiline {get;}
    public string Status="";
    public int Selected {get;private set;}
    public bool Uppercase {get;private set;}
    public ChatEntry(int maximumLength=TownChat.MaximumLength,bool multiline=false)
    {
        if(maximumLength<1)throw new ArgumentOutOfRangeException(nameof(maximumLength));
        MaximumLength=maximumLength;Multiline=multiline;CountLabel="0 / "+MaximumLength;
        for(int i=0;i<Keys.Length;i++){
            char c=Keys[i];lower[i]=c==' '?(multiline?"NL":"SP"):new string(c,1);
            upper[i]=c>='a'&&c<='z'?new string((char)(c-32),1):lower[i];
        }
    }
    public string Label(int index)=>Uppercase?upper[index]:lower[index];
    public void Move(int direction)
    {
        int row=Selected/Columns,col=Selected%Columns;
        if(direction==1)col=(col+Columns-1)%Columns;
        if(direction==2)col=(col+1)%Columns;
        if(direction==4)row=(row+1)%Rows;
        if(direction==8)row=(row+Rows-1)%Rows;
        Selected=row*Columns+col;
    }
    public void ToggleCase(){Uppercase=!Uppercase;}
    public void Type()
    {
        char c=Keys[Selected];if(Uppercase&&c>='a'&&c<='z')c=(char)(c-32);
        Append(Multiline&&c==' '?'\n':c);
    }
    public bool Append(char c)
    {
        if((c<' '||c>'~')&&!(Multiline&&c=='\n')){Status="Use letters, numbers and punctuation.";return false;}
        return Replace(new string(c,1));
    }

    public int Cursor {get;private set;}
    private int anchor;
    public int Start=>Math.Min(anchor,Cursor);
    public int End=>Math.Max(anchor,Cursor);
    public string Selection=>Text.Substring(Start,End-Start);
    private string? previous;
    private int previousCursor;
    private bool undone;
    public void Seek(int position,bool select=false)
    {
        Cursor=Math.Clamp(position,0,Text.Length);
        if(!select)anchor=Cursor;
    }
    public void Step(int direction,bool word,bool select)
    {
        int at=Cursor;
        if(!select&&Start!=End){Seek(direction<0?Start:End);return;}
        if(!word)at+=direction;
        else if(direction<0){
            while(at>0&&Text[at-1]<=' ')at--;
            while(at>0&&Text[at-1]>' ')at--;
        }else{
            while(at<Text.Length&&Text[at]>' ')at++;
            while(at<Text.Length&&Text[at]<=' ')at++;
        }
        Seek(at,select);
    }
    public bool Replace(string value)
    {
        if(Text.Length-(End-Start)+value.Length>MaximumLength){Status="Message full. Erase a character to edit.";return false;}
        for(int i=0;i<value.Length;i++)
            if((value[i]<' '||value[i]>'~')&&!(Multiline&&value[i]=='\n')){Status="Invalid text.";return false;}
        int at=Start;
        previous=Text;previousCursor=Cursor;undone=false;
        Text=Text.Substring(0,at)+value+Text.Substring(End);
        Seek(at+value.Length);Changed();return true;
    }
    public void Undo(bool redo)
    {
        if(previous==null||redo!=undone)return;
        string current=Text;int at=Cursor;
        Text=previous;Seek(previousCursor);previous=current;previousCursor=at;
        undone=!undone;Changed();
    }
    public void Erase()
    {
        if(Start==End&&Cursor>0)anchor=Cursor-1;
        if(Start!=End)Replace("");else Changed();
    }
    public void Delete()
    {
        if(Start==End&&Cursor<Text.Length)anchor=Cursor+1;
        if(Start!=End)Replace("");
    }
    public void RestoreDraft(string value)
    {
        if(value.Length>MaximumLength)throw new ArgumentException("Draft exceeds its text limit.");
        for(int i=0;i<value.Length;i++)if((value[i]<' '||value[i]>'~')&&!(Multiline&&value[i]=='\n'))throw new ArgumentException("Invalid draft text.");
        previous=null;Text=value;Seek(value.Length);Changed();
    }
    private void Changed(){Status="";CountLabel=Text.Length+" / "+MaximumLength;}
}

// Measured wrapping also splits long unbroken words. Each cached page fits
// the existing three-line speech panel; pressing A/B advances normally.
public sealed class ChatSpeech
{
    private readonly string[] pages;
    public int Count=>pages.Length;
    public string Page(int index)=>pages[index];
    public ChatSpeech(string text,float[] advances,float width)
    {
        if(text.Length>TownChat.MaximumLength||!TownChat.Supported(text)||advances.Length!=95||!float.IsFinite(width)||width<=0)throw new ArgumentException("Invalid chat layout");
        for(int i=0;i<advances.Length;i++)if(!float.IsFinite(advances[i])||advances[i]<0)throw new ArgumentException("Invalid glyph width");
        var lines=new string[Math.Max(1,text.Length)];int count=0,start=0;
        while(start<text.Length){
            int end=start,space=-1;float used=0;
            while(end<text.Length){
                float next=advances[text[end]-32];if(end>start&&used+next>width)break;
                if(text[end]==' ')space=end;used+=next;end++;
            }
            if(end<text.Length&&space>start)end=space;
            int stop=end;while(stop>start&&text[stop-1]==' ')stop--;
            lines[count++]=text.Substring(start,stop-start);start=end;
            while(start<text.Length&&text[start]==' ')start++;
        }
        if(count==0){lines[count++]="";}
        pages=new string[(count+2)/3];
        for(int i=0;i<count;i++)pages[i/3]=(i%3==0?"":pages[i/3]+"\n")+lines[i];
    }
}
