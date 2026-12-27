using System;
using AnimalTown;
using Dolphin.Graphics;
using Dolphin.Timing;

internal sealed partial class TownGame
{
    private static readonly Color32 DecorGold=new Color32(255,195,77);
    private void DecorPanel(float x,float y,float width,float height)
    {
        float r=Math.Min(height*.5f,30);
        Rounded(x-2,y-2,width+4,height+5,r+2,TitleArt.Ink);
        Rounded(x,y,width,height,r,TitleArt.Cream);
    }
    private void DecorArrow(float x,float y,int dx,int dy,float r,Color32 color)
    {
        ui.FillTriangle(new Vector2(x+dx*r,y+dy*r),new Vector2(x-(dx+dy)*r,y+(dx-dy)*r),
            new Vector2(x+(dy-dx)*r,y-(dx+dy)*r),color);
    }
    private void DecorPad(float x,float y,int vertical)
    {
        var ink=TitleArt.Ink;
        ui.FillRectangle(new RectF(x-4,y-11,8,22),ink);
        ui.FillRectangle(new RectF(x-11,y-4,22,8),ink);
        if(vertical!=0)DecorArrow(x,y+7*vertical,0,vertical,3,DecorGold);
        else{DecorArrow(x-7,y,-1,0,3,DecorGold);DecorArrow(x+7,y,1,0,3,DecorGold);}
    }
    private void DecorBadge()
    {
        DecorPanel(483,22,129,36);
        DecorPad(505,40,1);
        Strong("Decorate",525,29,TitleArt.Ink,1.35f);
    }
    private void DrawDecorating()
    {
        var ink=TitleArt.Ink;
        DecorPanel(24,22,285,40);
        for(int i=0;i<4;i++){
            float x=38+i%2*11,y=32+i/2*11;
            Rounded(x,y,10,10,3,ink);
            Rounded(x+1,y+1,8,8,2,i==0?DecorGold:new Color32(222,198,150));
        }
        Heading("Decorating",67,29,ink,.93f);
        Rounded(207,25,98,34,17,new Color32(250,220,147));
        DecorPad(225,42,0);Strong(decor.HalfTiles?"1/2 tile":"1 tile",243,31,ink,1.25f);
        DecorPanel(room==0?521:414,22,room==0?95:202,40);
        if(room!=0){
            bool dark=Decoration.Dark(state);
            var bulb=dark?TitleArt.Cream:ink;
            Rounded(418,25,102,34,17,dark?new Color32(58,78,100):new Color32(255,219,129));
            DecorPad(436,42,-1);
            Rounded(454,33,13,13,6,bulb);
            Rounded(456,35,9,9,4,dark?new Color32(58,78,100):TitleArt.Cream);
            Rounded(457,46,7,3,1,bulb);
            Strong(dark?"Off":"On",476,31,bulb,1.3f);
        }
        DecorPad(540,42,1);Strong("Done",558,31,ink,1.3f);
        if(decor.Carrying){
            DecorPanel(77,416,486,40);
            Rounded(94,428,16,16,8,ink);Rounded(97,431,10,10,5,new Color32(144,157,144));
            Strong(decor.HalfTiles?"Move 1/2 tile":"Move 1 tile",117,426,ink,1.19f);
            ButtonGlyph("R",232,429);Strong("Turn",258,426,ink,1.19f);
            if(dragging)Strong("Release",310,426,ink,1.19f);
            ButtonGlyph("A",379,429);Strong(dragging?"to place":"Place",400,426,ink,1.19f);
            ButtonGlyph("B",475,429);Strong("Cancel",495,426,ink,1.19f);
        }else{
            DecorPanel(65,416,510,40);
            ButtonGlyph("A",81,429);Strong("Turn",102,426,ink,1.19f);
            Strong("Hold",151,426,ink,1.19f);ButtonGlyph("A",191,429);Strong("Move",212,426,ink,1.19f);
            ButtonGlyph("X",269,429);Strong("Furniture",290,426,ink,1.19f);
            ButtonGlyph("Y",381,429);Strong("Pack",402,426,ink,1.19f);
            if(room!=0){ButtonGlyph("C",468,429);Strong("View",489,426,ink,1.19f);}
        }
        if(decorStock)DrawFurnitureStock();
        else DrawDecorCursor();
    }
    private void DrawDecorCursor()
    {
        var p=decor.Selected(state);
        float x=p?.Left??decor.HandLeft,z=p?.Back??decor.HandBack;
        float w=p?.Width??decor.Step*.5f,d=p?.Depth??decor.Step*.5f;
        float h=p==null?0:Furniture.SupportHeight(state.Town,p);
        var center=DecorPoint(x+w*.5f,z+d*.5f,h);
        var corner=DecorPoint(x+w,z+d,h);
        float rx=Math.Abs(corner.X-center.X),ry=Math.Abs(corner.Y-center.Y);
        if(decor.Carrying){
            DecorArrow(center.X-rx-9,center.Y,-1,0,6,DecorGold);
            DecorArrow(center.X+rx+9,center.Y,1,0,6,DecorGold);
            DecorArrow(center.X,center.Y-ry-9,0,-1,6,DecorGold);
            DecorArrow(center.X,center.Y+ry+9,0,1,6,DecorGold);
        }
        float px=Math.Clamp(center.X+rx-3,20,582),py=Math.Clamp(center.Y+ry-7,65,382);
        // Outlined glove, always in screen space as the room turns.
        for(int pass=2;pass>=0;pass-=2){
            var color=pass==0?TitleArt.Cream:TitleArt.Ink;
            Rounded(px-pass,py-pass,8+pass*2,20+pass*2,4+pass,color);
            for(int i=0;i<3;i++)Rounded(px+7+i*6-pass,py+7+i*2-pass,8+pass*2,15+pass*2,4+pass,color);
            Rounded(px-pass,py+14-pass,26+pass*2,13+pass*2,6+pass,color);
        }
        Rounded(px+4,py+25,20,6,2,DecorGold);
        string? reason=decor.Carrying?decor.Block(state):Clock.Timestamp<noticeUntil?decorNotice:null;
        if(p==null&&reason==null)return;
        string label=reason??Catalog.Items[p!.Item].Name;
        float width=strongFont.Measure(label,.86f)+28;
        float left=Math.Clamp(center.X-width*.5f,16,624-width);
        float top=center.Y-ry-81;
        if(top<70)top=center.Y+ry+25;
        var fill=reason!=null?new Color32(157,57,50):decor.Carrying?TitleArt.Leaf:TitleArt.Cream;
        Rounded(left,top,width,31,15,fill);
        DecorArrow(center.X,top+(top<center.Y?33:-2),0,top<center.Y?1:-1,4,fill);
        strongFont.DrawCentered(ui,label,left+width*.5f,top+15,reason!=null||decor.Carrying?Color32.White:TitleArt.Ink,.86f,0);
    }
    private void DrawFurnitureStock()
    {
        var ink=TitleArt.Ink;
        ui.FillRectangle(new RectF(0,0,640,480),new Color32(14,32,28,133));
        int rows=Math.Max(2,(stockCount+4)/5);
        float pitch=rows<=3?68:rows==4?58:46;
        float height=107+rows*pitch,top=240-height*.5f;
        DecorPanel(115,top,410,height);
        Heading("Furniture",140,top+14,ink,1.1f);
        Strong("Backpack",413,top+18,ink,1.25f);
        for(int i=0;i<rows*5;i++){
            float x=142+(i%5)*73,y=top+54+(i/5)*pitch;
            bool focus=i==stockIndex&&stockCount!=0;
            if(focus)Rounded(x-3,y-3,69,pitch,14,DecorGold);
            Rounded(x,y,63,pitch-6,12,focus?Color32.White:new Color32(234,229,199));
            if(i<stockCount){
                float side=Math.Min(52,pitch-7);
                itemIcons.Draw(ui,state.Pockets[stockSlots[i]],new RectF(x+(63-side)*.5f,y+(pitch-6-side)*.5f,side,side));
            }else Rounded(x+29,y+pitch*.5f-6,6,6,3,new Color32(178,187,154));
        }
        float foot=top+height-37;
        if(stockCount==0)Strong("No furniture in your backpack",141,foot,ink,1.2f);
        else{
            Strong(Catalog.Items[state.Pockets[stockSlots[stockIndex]]].Name,141,foot,ink,1.22f);
            ButtonGlyph("A",335,foot+3);Strong("Choose",355,foot,ink,1.2f);
        }
        ButtonGlyph("B",432,foot+3);Strong("Back",453,foot,ink,1.2f);
    }
}
