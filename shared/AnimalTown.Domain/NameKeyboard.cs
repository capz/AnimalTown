namespace AnimalTown;

// One edit buffer per question. Navigation and word capitalization are the
// same for a villager and a town, with independent cursors when going back.
public sealed class NameKeyboard
{
    public const int Limit=16,Columns=10;
    public const string Keys="ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 .!?";
    public int Selected {get;private set;}
    public string Entry {get;private set;}

    public NameKeyboard(string initial="")
    {
        if(initial.Length>Limit)throw new ArgumentOutOfRangeException(nameof(initial));
        Entry=initial;
    }
    public void Move(int dx,int dy)
    {
        Selected=(Selected+dx+Columns*dy+Keys.Length)%Keys.Length;
    }
    public void Type()
    {
        if(Entry.Length>=Limit)return;
        char c=Keys[Selected];
        if(c>='A'&&c<='Z'&&Entry.Length>0&&Entry[Entry.Length-1]!=' ')c=(char)(c+32);
        Entry+=new string(new[]{c});
    }
    public bool Insert(char c)
    {
        if(Entry.Length>=Limit)return false;
        if(c>='a'&&c<='z')c=(char)(c-32);
        if(Keys.IndexOf(c)<0)return false;
        if(c>='A'&&c<='Z'&&Entry.Length>0&&Entry[Entry.Length-1]!=' ')c=(char)(c+32);
        Entry+=new string(c,1);return true;
    }
    public void Erase()
    {
        if(Entry.Length>0)Entry=Entry.Substring(0,Entry.Length-1);
    }
}
