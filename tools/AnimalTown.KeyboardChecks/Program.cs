using AnimalTown;

static void Check(bool condition,string message)
{
    if(!condition)throw new InvalidOperationException(message);
}

var keyboard=new PhysicalKeyboard();
void Frame(int second,int third,int fourth,string expected)
{
    keyboard.Update(second,third,fourth);
    Check(keyboard.Connected==((second|third|fourth)!=0),"Unexpected connection state");
    Check(keyboard.Count==expected.Length,"Unexpected key count for "+expected);
    for(int i=0;i<expected.Length;i++)Check(keyboard.Key(i)==expected[i],"Incorrect key");
}
const int idle=1<<24;
Frame(0,0,0,"");
Frame(idle,0,0,"");
Frame(0x1105400,0x1110000,0x1120000,"Abc");
Frame(0x1541000,0x1110000,0x1120000,"");
Frame(0x1542a00,0x1530000,0x1610000,"!\r");
Frame(0,0x1100000,0x1610000,"A");
Frame(0,0,0,"");
Frame(0,0x1101000,0x1504c00,"a\b\u001b");
Frame(0x1101112,0x1131415,0x1161718,"abcdefghi");

var state=new GameState(73){Name="Emi"};
var draft=new ChatEntry(TownChat.PhysicalMaximumLength);
for(int i=0;i<200;i++)Check(draft.Append('W'),"Draft ended early");
Check(!draft.Append('x')&&draft.Text.Length==200,"Draft overflow");
var line=TownChat.Submit(state,draft.Text,false,true);
Check(line.Kind==TownChatKind.Player&&line.Speaker==state.Name&&line.Text==draft.Text,"Lost speech");
Check(TownChat.Submit(state,draft.Text+"x",false,true).Kind==TownChatKind.Error,"Oversized speech");
Check(TownChat.Submit(state,draft.Text,false).Kind==TownChatKind.Error,"Changed controller limit");
var speech=new ChatSpeech(line.Text,Enumerable.Repeat(22f,95).ToArray(),520);
Check(string.Concat(Enumerable.Range(0,speech.Count).Select(speech.Page)).Replace("\n","")==draft.Text,"Lost page text");
Console.WriteLine("Keyboard reports and speech checks passed.");
