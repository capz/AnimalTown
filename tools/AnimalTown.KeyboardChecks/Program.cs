using AnimalTown;

static void Check(bool condition,string message)
{
    if(!condition)throw new InvalidOperationException(message);
}

var keyboard=new PhysicalKeyboard();
void Frame(int second,int third,int fourth,string expected)
{
    keyboard.BeginFrame();
    keyboard.Sample(1,second);keyboard.Sample(2,third);keyboard.Sample(3,fourth);
    Check(keyboard.Connected==((second|third|fourth)!=0),"Unexpected connection state");
    Check(keyboard.Count==expected.Length,"Unexpected key count for "+expected);
    for(int i=0;i<expected.Length;i++)Check(keyboard.Key(i)==expected[i],"Incorrect key");
}
const int idle=1<<24;
Frame(0,0,0,"");
Frame(idle,idle,idle,"");
Frame(0x1105400,0x1110000,0x1120000,"Abc");
Frame(0x1541000,0x1110000,0x1120000,"");
Frame(0x1542a00,0x1530000,0x1610000,"!\r");
Frame(0,0x1100000,0x1610000,"A");
Frame(0,0,0,"");
Frame(idle,idle,idle,"");
Frame(0,0x1101000,0x1504c00,"a\b\u001b");
Frame(idle,idle,idle,"");
Frame(0x1101112,0x1131415,0x1161718,"abcdefghi");

// Removing one keyboard must not release keys held on another port.
Frame(0,idle,idle,"");
Frame(0x1610000,0x1610000,0,"\r");
Frame(0,0x1610000,0,"");
Frame(0,0,0,"");
Frame(0,0,0x1610000,"");
Frame(0,0,idle,"");
Frame(0,0,0x1610000,"\r");
Frame(0,0,0x1610000,"");
Frame(0,0,0,"");

Frame(idle,0,0,"");
keyboard.BeginFrame();
foreach(int code in new[]{0x61,0x3e,0x17,0x17,0x18,0x1e,0x1f,0x61}){
    keyboard.Sample(1,idle|(code<<16));
    keyboard.Sample(1,idle);
}
const string burst="\r/hhiop\r";
Check(keyboard.Count==burst.Length,"Dropped buffered tap");
for(int i=0;i<burst.Length;i++)Check(keyboard.Key(i)==burst[i],"Buffered key order");
Frame(idle,0,0,"");

var state=new GameState(73){Name="Emi"};
var draft=new ChatEntry();
for(int i=0;i<120;i++)Check(draft.Append('W'),"Draft ended early");
Check(!draft.Append('x')&&draft.Text.Length==120,"Draft overflow");
var line=TownChat.Submit(state,draft.Text,false);
Check(line.Kind==TownChatKind.Player&&line.Speaker==state.Name&&line.Text==draft.Text,"Lost speech");
Check(TownChat.Submit(state,draft.Text+"x",false).Kind==TownChatKind.Error,"Oversized speech");
draft.Erase();
Check(draft.Append('W')&&draft.Text==line.Text,"Cannot edit a full draft");
var speech=new ChatSpeech(line.Text,Enumerable.Repeat(22f,95).ToArray(),520);
Check(string.Concat(Enumerable.Range(0,speech.Count).Select(speech.Page)).Replace("\n","")==draft.Text,"Lost page text");
Console.WriteLine("Keyboard reports and speech checks passed.");

TownChatLine Parse(string message)=>TownChat.Submit(state,message,true);
foreach(var (input,kind,value) in new[]{
    ("/tod 00:00",TownChatKind.Time,0),("/tod 23:59",TownChatKind.Time,1439),
    ("/season spring",TownChatKind.Season,0),("/season summer",TownChatKind.Season,1),
    ("/season fall",TownChatKind.Season,2),("/season winter",TownChatKind.Season,3),
    ("/stats on",TownChatKind.Stats,1),("/stats off",TownChatKind.Stats,0),
    ("/cloudup",TownChatKind.Cloud,0),("/netup",TownChatKind.Network,0),
    ("/home",TownChatKind.Home,0),("/givecash",TownChatKind.Cash,0),
    ("/heli",TownChatKind.Helipad,0),("/shop",TownChatKind.Shop,0),("/koban",TownChatKind.Koban,0)
}){
    var parsed=Parse(input+" /givecash /home");
    Check(parsed.Kind==kind&&parsed.Value==value,"Wrong first command "+input);
    Check(TownChat.Submit(state,input,false).Kind==TownChatKind.Player,"Debug gate "+input);
}
foreach(var invalid in new[]{"/tod 24:00","/tod 8:00","/tod 02:60","/tod 1x:11","/tod","/season autumn","/stats yes","/givecash 500","/bad /home"})
    Check(Parse(invalid).Kind==TownChatKind.Error,"Accepted "+invalid);
Check(Parse("hi /givecash").Kind==TownChatKind.Player,"Inline command");
Check(Parse("/givecash /givecash").Kind==TownChatKind.Cash,"Multiple commands");
var preview=new RenderDebugOptions();
preview.SetTime(Parse("/tod 13:47").Value);
Check(preview.EffectiveMinute(0)==827&&preview.TimeSelection==827,"Minute precision");
Console.WriteLine("Debug message parsing and time preview passed.");

var edit=new ChatEntry(12,true);
edit.RestoreDraft("Hello Town");
edit.Step(-1,true,false);
edit.Seek(10,true);
Check(edit.Selection=="Town"&&edit.Replace("Mia"),"Word selection");
edit.Undo(false);Check(edit.Text=="Hello Town","Undo");
edit.Undo(true);Check(edit.Text=="Hello Mia","Redo");
edit.Seek(5);edit.Delete();edit.Append('\n');
Check(edit.Text=="Hello\nMia"&&!edit.Replace("1234"),"Multiline limits");
Frame(idle,0,0,"");
Frame(0x1400000,0,0,"\0");
Check(keyboard.Code(0)==64,"F1 shortcut");

var repeat=new Dolphin.Input.KeyboardInput();
repeat.Sample(1,idle);
repeat.Sample(1,idle|(0x10<<16));
repeat.BeginFrame();
repeat.Advance(1,466);
Check(repeat.Count==1&&repeat.Repeat(0),"First repeat");
repeat.BeginFrame();
repeat.Advance(1,33);
Check(repeat.Count==0,"Early repeat");
repeat.Advance(1,1);
Check(repeat.Count==1&&repeat.Character(0)=='a',"Repeat cadence drift");
