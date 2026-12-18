using System;
using AnimalTown;
using Dolphin.Graphics;

internal sealed partial class OnboardingUi
{
    // Framing is in the original portrait's 256-unit coordinate space.
    // Long ears and tall heads need different crops to keep the eyes visible.
    private static readonly int[] PhotoWidths={145,169,115,144,154,177,147,181,146,143};
    private static readonly Color32 Paper=new Color32(255,251,235),Mint=new Color32(179,219,202),
        Gold=new Color32(255,213,110),Edge=new Color32(220,198,150);
    private void Photo(int species,float x,float y,float width,float height,int slot=0)
    {
        TitleArt.Rounded(ui!,x,y,width,height,6,Mint);
        float crop=PhotoWidths[species];
        Portrait(species,new RectF(128-crop*.5f,0,crop,crop*height/width),new RectF(x,y,width,height),slot);
    }
    private void DrawCard(string name,int species,float x,float y,float s,int slot=0)
    {
        TitleArt.Rounded(ui!,x+2,y+5,436*s,184*s,19*s,Edge);
        TitleArt.Rounded(ui!,x-2,y-2,436*s+4,184*s+4,19*s,TitleArt.Leaf);
        TitleArt.Rounded(ui!,x,y,436*s,184*s,18*s,Paper);
        TitleArt.Rounded(ui!,x,y,436*s,36*s,18*s,TitleArt.Leaf);
        ui!.FillRectangle(new RectF(x,y+18*s,436*s,18*s),TitleArt.Leaf);
        ui.FillRectangle(new RectF(x,y+35*s,436*s,2*s),Gold);
        font!.Draw(ui,UiFont.Currency,x+15*s,y+3*s,Gold,1.35f*s);
        Line("Residence card",x+49*s,y+17*s,.88f*s,280*s,TitleArt.Cream);
        for(int i=0;i<3;i++){
            float r=(i==1?5:3)*s,cx=x+(365+18*i)*s,cy=y+18*s;
            ui.FillTriangle(new Vector2(cx,cy-1.3f*r),new Vector2(cx-r,cy),new Vector2(cx+r,cy),Gold);
            ui.FillTriangle(new Vector2(cx,cy+1.3f*r),new Vector2(cx-r,cy),new Vector2(cx+r,cy),Gold);
        }
        TitleArt.Rounded(ui,x+15*s,y+48*s,118*s,124*s,9*s,Mint);
        TitleArt.Rounded(ui,x+17*s,y+50*s,114*s,120*s,7*s,Paper);
        Photo(species,x+20*s,y+53*s,108*s,114*s,slot);
        float left=x+153*s;
        font.Draw(ui,"Name",left,y+54*s,TitleArt.Leaf,.7f*s);
        Line(name,left,y+84*s,1.04f*s,185*s,TitleArt.Ink);
        Rule(left,y+103*s,185*s);
        font.Draw(ui,"Town",left,y+110*s,TitleArt.Leaf,.7f*s);
        Line(townName,left,y+141*s,1.04f*s,185*s,TitleArt.Ink);
        Rule(left,y+159*s,185*s);
        float stamp=x+380*s,middle=y+124*s;
        for(int i=0;i<4;i++){
            float radius=(35-i*2)*s;
            TitleArt.Ellipse(ui,stamp,middle,radius,radius,i%2==0?Clay:Paper);
        }
        Text(UiFont.Currency,stamp,middle-20*s,1.8f*s,42*s,Clay);
    }

    private void Arrows(float x,float y,float span,Color32 ink)
    {
        ui!.FillTriangle(new Vector2(x-span,y),new Vector2(x-span+6,y-5),new Vector2(x-span+6,y+5),ink);
        ui.FillTriangle(new Vector2(x+span,y),new Vector2(x+span-6,y-5),new Vector2(x+span-6,y+5),ink);
    }
    private void PhotoTile(int species,float x,bool selected)
    {
        TitleArt.Rounded(ui!,x+1,303,78,95,14,Edge);
        if(selected)TitleArt.Rounded(ui!,x-3,296,84,101,17,Honey);
        TitleArt.Rounded(ui!,x,299,78,95,14,Paper);
        Photo(species,x+4,303,70,68);
        TitleArt.Rounded(ui!,x+3,367,72,24,10,selected?TitleArt.Leaf:new Color32(99,140,93));
        Text(labels![species],x+39,369,.73f,66,TitleArt.Cream);
        if(selected)CheckTile(x);
    }
    private void CheckTile(float x)
    {
        TitleArt.Ellipse(ui!,x+71,305,13,13,Paper);
        TitleArt.Ellipse(ui!,x+71,305,10,10,Honey);
        ui!.FillTriangle(new Vector2(x+65,303),new Vector2(x+70,310),new Vector2(x+70,306),TitleArt.Ink);
        ui.FillTriangle(new Vector2(x+70,310),new Vector2(x+78,299),new Vector2(x+70,306),TitleArt.Ink);
    }
    internal void DrawLook(string name,int species)
    {
        if(!VillagerSpecies.Valid(species)||portraits?[species]==null)throw new InvalidOperationException("Photo was not prepared");
        UiNoise.Prepare();background!.Prepare();GraphicsDevice.Default.BeginFrame(TitleBackdrop.Color);
        do{
            Begin("Choose your photo",-10);
            DrawCard(name,species,102,83,1);Rays(91,103,.9f);
            int first=species/6*6,count=Math.Min(6,VillagerSpecies.Count-first);
            Rule(64,282,220);Rule(356,282,220);Arrows(320,283,28,TitleArt.Leaf);
            Text(first==0?"1 / 2":"2 / 2",320,274,.69f,38,TitleArt.Leaf);
            for(int i=0;i<count;i++)PhotoTile(first+i,324-count*43+i*86,first+i==species);
            BrowseFooter("Use photo");
            End();
        }while(GraphicsDevice.Default.NextFramePart());
        GraphicsDevice.Default.EndFrame();
    }
    private void BrowseFooter(string action)
    {
        Footer();Arrows(121,431,17,TitleArt.Cream);
        TitleArt.Ellipse(ui!,121,431,10,10,TitleArt.Cream);
        TitleArt.Ellipse(ui!,121,431,7,7,TitleArt.Leaf);
        TitleArt.Ellipse(ui!,121,431,5,5,TitleArt.Cream);
        font!.Draw(ui!,"Browse",145,421,TitleArt.Cream,.82f);
        Button("A",action,273);Button("B","Back",456);
    }
    private readonly string[] tintLabels=new string[8];
    private readonly int[] tintSlots=new int[8];
    private int tintCount;
    private void PrepareTints(int species)
    {
        tintCount=0;
        for(int i=0;i<8;i++)if((VillagerTints.Mask(species)&(1<<i))!=0){
            tintLabels[i]=VillagerTints.Label(species,i);
            tintSlots[tintCount++]=i;
        }
    }
    internal void DrawTint(string name,int species,int slot)
    {
        int selected=0;
        for(int i=0;i<tintCount;i++)if(tintSlots[i]==slot)selected=i;
        int first=selected/4*4,count=Math.Min(4,tintCount-first);
        UiNoise.Prepare();background!.Prepare();GraphicsDevice.Default.BeginFrame(TitleBackdrop.Color);
        do{
            Begin("Choose your tint",-10);
            DrawCard(name,species,102,83,1,slot);Rays(91,103,.9f);
            Rule(64,282,186);Rule(390,282,186);Arrows(320,283,55,TitleArt.Leaf);
            Text(labels![species],320,272,.8f,90,TitleArt.Leaf);
            for(int i=0;i<count;i++){
                int current=tintSlots[first+i];
                float x=281+(i-(count-1)*.5f)*96;
                TitleArt.Rounded(ui!,x+1,303,78,95,14,Edge);
                if(current==slot)TitleArt.Rounded(ui!,x-3,296,84,101,17,Honey);
                TitleArt.Rounded(ui!,x,299,78,95,14,Paper);
                TitleArt.Rounded(ui!,x+6,305,66,57,11,VillagerTints.Swatch(species,current));
                if(current==0)Text("/",x+39,313,1.55f,30,Paper);
                TitleArt.Rounded(ui!,x+3,367,72,24,10,current==slot?TitleArt.Leaf:new Color32(99,140,93));
                Text(tintLabels[current],x+39,369,.73f,66,TitleArt.Cream);
                if(current==slot)CheckTile(x);
            }
            BrowseFooter("Use tint");
            End();
        }while(GraphicsDevice.Default.NextFramePart());
        GraphicsDevice.Default.EndFrame();
    }
}
