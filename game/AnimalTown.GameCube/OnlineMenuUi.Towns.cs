#if ANIMALTOWN_ONLINE_PLAY
using System;
using Dolphin.Graphics;
using Dolphin.Timing;

internal sealed partial class OnlineMenuUi
{
    internal void TownMenu(string title,string subtitle,string details,string[] rows)
    {
        Set(title,subtitle,details,rows,"A: select   B: back");
        townMenu=true;
    }

    // Only public town codes are case-sensitive. Keep the player code and
    // service address keyboards independent of this smaller four-row layout.
    const int ShiftKey=29,EraseKey=38;
    static readonly string[] TownKeys={
        "1","2","3","4","5","6","7","8","9","0",
        "Q","W","E","R","T","Y","U","I","O","P",
        "A","S","D","F","G","H","J","K","L","shift",
        "Z","X","C","V","B","N","M","-","erase"
    };
    static readonly string[] LowercaseTownKeys={
        "q","w","e","r","t","y","u","i","o","p",
        "a","s","d","f","g","h","j","k","l","shift",
        "z","x","c","v","b","n","m"
    };
    string? townCode;
    string townCodeHint="";
    bool lowercase;
    int townKey;
    string TownKeyLabel(int key)=>lowercase&&key>=10&&key<37?LowercaseTownKeys[key-10]:TownKeys[key];

    void MoveTownKey(int direction)
    {
        int row=townKey/10,column=townKey%10;
        int width=row==3?9:10; // Erase spans two columns.
        if(direction==MenuNavigation.Left)column=(column+width-1)%width;
        if(direction==MenuNavigation.Right)column=(column+1)%width;
        if(direction==MenuNavigation.Up)row=(row+3)%4;
        if(direction==MenuNavigation.Down)row=(row+1)%4;
        townKey=Math.Min(EraseKey,row*10+column);
    }

    static bool ValidTownCodeLength(string code)
    {
        if(code.Length<4||code.Length>9)return false;
        if(code.Length==9&&code[4]!='-')return false;
        for(int i=0;i<code.Length;i++)
            if(code[i]=='-'&&(i!=4||code.Length!=9))return false;
        return true;
    }

    internal string? EnterTownCode(string current)
    {
        townCode=current;townCodeHint="";townKey=10;lowercase=false;
        try
        {
            while(true)
            {
                var pad=Present();
                if(pad.B.WasPressed)return null;
                if(pad.Start.WasPressed)
                {
                    if(ValidTownCodeLength(townCode))return townCode;
                    townCodeHint="Enter the short code or an older eight-character code.";
                    continue;
                }
                MoveTownKey(navigation.Read("town-code",0,pad.Stick.X,pad.Stick.Y,(int)pad.PressedButtons,Clock.Timestamp,true));
                if(pad.L.WasPressed||pad.A.WasPressed&&townKey==ShiftKey)lowercase=!lowercase;
                else if(pad.X.WasPressed||pad.A.WasPressed&&townKey==EraseKey)
                {
                    if(townCode.Length>0)townCode=townCode.Substring(0,townCode.Length-1);
                    townCodeHint="";
                }
                else if(pad.A.WasPressed)
                {
                    if(townCode.Length==9){townCodeHint="Code full. Press X to erase a character.";continue;}
                    townCode+=TownKeyLabel(townKey);
                    townCodeHint="";
                }
            }
        }
        finally{townCode=null;}
    }

    void DrawTownCode()
    {
        heading.Draw(ui,"Add a friendly town",74,45,TitleArt.Ink,.95f);
        Text("Codes are case-sensitive.",76,94,.72f,488,TitleArt.Leaf);
        TitleArt.Rounded(ui,64,126,512,56,16,new Color32(236,226,197));
        Text(townCode!,80,141,1.05f,474,TitleArt.Ink);
        ui.FillRectangle(new RectF(82+font.Measure(townCode!,1.05f),141,2,26),TitleArt.Leaf);
        Text(townCodeHint,76,187,.65f,488,TitleArt.Ink);
        for(int i=0;i<TownKeys.Length;i++)
        {
            float x=67+i%10*51,y=216+i/10*48,width=i==EraseKey?98:47;
            TitleArt.Rounded(ui,x,y,width,42,11,i==townKey?TitleArt.Leaf:new Color32(221,231,188));
            string label=TownKeyLabel(i);
            float scale=i==ShiftKey?.58f:.82f;
            Text(label,x+(width-Math.Min(width-4,font.Measure(label,scale)))*.5f,y+21-11*scale,scale,width-4,
                i==townKey?TitleArt.Cream:TitleArt.Ink);
        }
        Text("A: type   L: shift   X: erase   START: look up   B: back",74,429,.68f,500,TitleArt.Ink);
    }
}
#endif
