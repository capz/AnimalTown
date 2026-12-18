using System;
using AnimalTown;
using Dolphin.Graphics;
using Dolphin.Timing;

internal sealed partial class OnboardingUi
{
    private StartupKoban? counter;
    private string greeting="",followup="",townName="",welcome="";
    private static readonly Color32 Shadow=new Color32(49,72,62,130);
    internal void PrepareStage(int stage,GameState state,bool founding)
    {
        counter!.SetSurprised(stage==Arrival);
        townName=state.Town.Name;
        if(stage==Look)PrepareLook(state.Species);
        else if(stage==Tint)PrepareTints(state.Species);
        else if(stage==Name){
            greeting=founding?"Excuse me! Just a couple":"Excuse me! I just need";
            followup=founding?"of routine questions.":"one detail for your card.";
        }
        else if(stage==Destination)greeting="Thanks, "+state.Name+"!";
        else if(stage==Arrival)greeting=townName+"?";
        else if(stage==Farewell){
            greeting="Here you go, "+state.Name+"!";
            welcome="Welcome to "+townName+".";
        }
        Dolphin.Diagnostics.DebugOverlay.WriteLine("ANIMALTOWN INTERVIEW "+stage);
    }

    private void Line(string text,float x,float centerY,float scale,float width,Color32 ink)
    {
        scale=Math.Min(scale,width/Math.Max(1,heading!.Measure(text)));
        var box=heading.GlyphBounds(text,scale);
        heading.Draw(ui!,text,x-box.X,centerY-box.Y-box.Height*.5f,ink,scale);
    }
    private void Say(string text,float y,float scale=.84f)=>Line(text,306,y,scale,292,TitleArt.Ink);
    private void Bubble(float top,float height)
    {
        float tail=top+height-38;
        TitleArt.Rounded(ui!,284,top+4,338,height+1,28,Shadow);
        TitleArt.Rounded(ui!,281,top-1,339,height+2,29,TitleArt.Ink);
        ui!.FillTriangle(new Vector2(286,tail-18),new Vector2(251,tail),new Vector2(286,tail+8),TitleArt.Ink);
        TitleArt.Rounded(ui,283,top+1,335,height-2,27,TitleArt.Cream);
        ui.FillTriangle(new Vector2(286,tail-15),new Vector2(257,tail-.5f),new Vector2(286,tail+6),TitleArt.Cream);
    }
    internal void DrawCounter(int stage,NameKeyboard input,GameState state,bool exitPrompt,bool discardSelected,string message)
    {
        UiNoise.Prepare();GraphicsDevice.Default.BeginFrame(TitleBackdrop.Color);
        do{
            counter!.Draw();ui!.Begin();
            if(stage==Name||stage==Destination){
                Bubble(44,139);
                if(stage==Name){
                    Say(greeting,78,.79f);
                    Say(followup,103,.79f);
                    Say("What's your name?",144);
                }else{
                    Say(greeting,82);Say("Where are you headed?",111);
                    font!.Draw(ui,"This will be your town name.",306,139,TitleArt.Leaf,.84f);
                }
                Keyboard(input,stage==Name?"Your name":"Town name",message);
            }else{
                if(stage==Arrival){
                    Bubble(72,166);Rays(115,136,1);
                    Say(greeting,102);Say("But that's THIS town!",130);
                    Say("Let's pick a photo for",178,.8f);Say("your residence card.",204,.8f);
                }else{
                    Bubble(82,138);Say(greeting,115);Say(welcome,157);Say("Have a great day!",185);
                    DrawCard(state.Name,state.Species,290,245,.72f,state.Palette);
                }
                TitleArt.Rounded(ui,500,426,118,34,17,TitleArt.Ink);
                TitleArt.ButtonGlyph(ui,font!,"A",518,443);
                font!.Draw(ui,"Continue",538,433,TitleArt.Cream,.8f);
            }
            if(exitPrompt)DrawExit(discardSelected);
            End();
        }while(GraphicsDevice.Default.NextFramePart());
        GraphicsDevice.Default.EndFrame();
    }

    private void Keyboard(NameKeyboard input,string hint,string message)
    {
        string entry=input.Entry;
        TitleArt.Rounded(ui!,284,202,337,48,24,Shadow);
        TitleArt.Rounded(ui!,282,198,337,48,24,TitleArt.Ink);
        TitleArt.Rounded(ui!,284,200,333,44,22,Honey);
        TitleArt.Rounded(ui!,286,202,329,40,20,new Color32(255,253,244));
        if(cachedEntry!=entry){cachedEntry=entry;entryScale=Math.Min(1.06f,236/Math.Max(1,font!.Measure(entry)));}
        if(message.Length>0)font!.Draw(ui!,message,303,212,Clay,.82f);
        else{
            if(entry.Length>0)font!.Draw(ui!,entry,303,222-11*entryScale,TitleArt.Ink,entryScale);
            else font!.Draw(ui!,hint,306,211,new Color32(49,72,62,120));
            if(Clock.Timestamp%1000000<650000){
                float x=303+font.Measure(entry,entryScale)+3;ui!.FillRectangle(new RectF(x,210,2,24),Clay);
            }
        }
        Text(counts![entry.Length],576,214,.66f,49,TitleArt.Leaf);
        TitleArt.Panel(ui!,36,262,568,198);
        for(int i=0;i<keys!.Length;i++){
            float x=57+i%NameKeyboard.Columns*53,y=277+i/NameKeyboard.Columns*31;
            bool selected=i==input.Selected;
            if(selected)TitleArt.Rounded(ui!,x-2,y-2,52,29,11,Honey);
            TitleArt.Rounded(ui!,x,y,48,25,9,selected?new Color32(255,216,136):Warm);
            Text(keys[i],x+24,y+2,i==36?.66f:.91f,42,TitleArt.Ink);
        }
        Footer();Button("A","Type",103);Button("X","Erase",233);Button("START","Done",365);Button("B","Back",486);
    }
}
