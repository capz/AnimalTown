using System;
using AnimalTown;
using Dolphin.Diagnostics;
using Dolphin.Graphics;

internal sealed partial class TitleScreen
{
    private bool cardOpen;
    private int cardChoice;
    private UiFont? cardHeading;
    private SaveCardInfo? cardA,cardB;
    private StartupTown? townA,townB,selectedStartupTown;
    private StartupKoban? cardScene;
    private bool noCards;
    private string cardMessage="";
    private bool ChooseStartCard()
    {
        selectedStartupTown=null;
        var a=SaveCards.Inspect(4);var b=SaveCards.Inspect(5);
        cardA=a;cardB=b;cardMessage="";
        DebugOverlay.WriteLine("ANIMALTOWN SAVE CARD A "+a.Status+" / B "+b.Status);
        if(!Linking&&SaveCards.TryAutoSelect(a,b)){
            DebugOverlay.WriteLine("ANIMALTOWN SAVE CARD AUTO "+SaveCards.Device);
            return FinishCardChoice();
        }
        noCards=!a.Present&&!b.Present;
        townA=townB=null;
        if(Linking||a.CanSave&&b.CanSave){
            townA=SaveCards.ReadStartupTown(a,Linking);
            AnimalTown.GameCube.NativeTexturePages.Collect();
            townB=SaveCards.ReadStartupTown(b,Linking);
            AnimalTown.GameCube.NativeTexturePages.Collect();
        }
        bool twoTowns=townA!=null&&townB!=null;
        if(Linking&&!twoTowns){
            selectedStartupTown=townA??townB;
            if(selectedStartupTown!=null)SaveCards.Select(townA!=null?a:b);
            return FinishCardChoice();
        }
        if(noCards||twoTowns){
            if(cardScene==null){
                cardScene=new StartupKoban(config.TextureFreeBuildings);
                cardScene.PreparePortrait(ui,background);
            }
        }else{cardScene?.Dispose();cardScene=null;}
        cardHeading??=UiFont.Load("gorditas-bold");
        cardOpen=true;
        cardChoice=noCards?0:twoTowns?(SaveCards.Chosen&&SaveCards.Device==5?1:0):SaveCards.DefaultChoice(a,b);
        if(noCards)DebugOverlay.WriteLine("ANIMALTOWN SAVE CARD INSERT PROMPT");
        if(twoTowns)DebugOverlay.WriteLine("ANIMALTOWN SAVE CARD TOWNS "+townA!.Name+" / "+townB!.Name);
        DebugOverlay.WriteLine("ANIMALTOWN SAVE CARD CHOOSER default "+cardChoice);
        return false;
    }
    private void CloseCards()
    {
        cardOpen=false;cardHeading?.Release();cardHeading=null;cardA=cardB=null;townA=townB=null;
        cardScene?.Dispose();cardScene=null;TextureCache.TrimUnused();
    }
    private bool FinishCardChoice()
    {
        DebugOverlay.WriteLine(SaveCards.Enabled?"ANIMALTOWN SAVE CARD SELECTED "+SaveCards.Device:"ANIMALTOWN SAVE CARD NONE");
        CloseCards();
        return true;
    }
    private bool CardInput(int direction,bool activate,bool back,bool recheck)
    {
        if(back){CloseCards();RefreshTowns();return false;}
        bool twoTowns=townA!=null&&townB!=null;
        if(recheck)return ChooseStartCard();
        if(direction==MenuNavigation.Up||direction==MenuNavigation.Down){
            if(noCards||twoTowns)cardChoice=1-cardChoice;
            else{
                int step=direction==MenuNavigation.Up?2:1;
                do{cardChoice=(cardChoice+step)%3;}while(cardChoice<2&&!(cardChoice==0?cardA!:cardB!).CanSave);
            }
            cardMessage="";
        }
        if(!activate)return false;
        if(noCards&&cardChoice==0)return ChooseStartCard();
        if(noCards||cardChoice==2){SaveCards.WithoutSaving();return FinishCardChoice();}

        var info=SaveCards.Inspect(cardChoice+4);
        if(twoTowns){
            var expected=cardChoice==0?townA!:townB!;
            if(!expected.Matches(SaveCards.ReadStartupTown(info,Linking))){
                CloseCards();RefreshTowns();status="Memory card changed. Please try again.";return false;
            }
            selectedStartupTown=expected;
        }
        if(cardChoice==0)cardA=info;else cardB=info;
        if(!SaveCards.Select(info)){cardMessage="Check the card, then press X to recheck.";return false;}
        return FinishCardChoice();
    }
    private void DrawCards()
    {
        if(cardScene!=null){DrawStartupCards();return;}
        TitleArt.Panel(ui,76,64,488,352);
        const string heading="Memory card";
        cardHeading!.Draw(ui,heading,320-cardHeading.Measure(heading,1.25f)*.5f,88,TitleArt.Ink,1.25f);
        CenteredText("Choose where to keep your town.",new RectF(100,132,440,28),TitleArt.Ink,.9f);
        if(cardA!=null&&cardB!=null){
            CardRow(0,"Slot A",cardA.Status,cardA.CanSave,178);
            CardRow(1,"Slot B",cardB.Status,cardB.CanSave,232);
            CardRow(2,"Play without saving","",true,286);
        }
        string note=cardMessage.Length>0?cardMessage:cardChoice==2?"Temporary town. Progress will not be saved.":"Your choice is used for all saves this session.";
        CenteredText(note,new RectF(92,345,456,24),TitleArt.Ink,.72f);
        CenteredText("A: continue   X: recheck   B: back",new RectF(100,378,440,24),TitleArt.Ink,.8f);
    }
    private void DrawStartupCards()
    {
        const float bubbleX=282,bubbleY=82,bubbleWidth=337,bubbleHeight=152;
        var gold=new Color32(246,211,113);
        TitleArt.Rounded(ui,bubbleX+3,bubbleY+5,bubbleWidth,bubbleHeight,31,new Color32(31,47,39,125));
        ui.FillTriangle(new Vector2(253,197),new Vector2(302,152),new Vector2(312,205),TitleArt.Ink);
        TitleArt.Rounded(ui,bubbleX,bubbleY,bubbleWidth,bubbleHeight,31,TitleArt.Ink);
        TitleArt.Rounded(ui,bubbleX+2,bubbleY+2,bubbleWidth-4,bubbleHeight-4,29,TitleArt.Cream);
        ui.FillTriangle(new Vector2(260,195),new Vector2(302,157),new Vector2(309,202),TitleArt.Cream);
        const string twoTowns="Oh, one more thing!\n\nI see two towns. Where do\nyou want to go today?";
        const string insert="Please insert a memory card.\n\nIf you play without saving,\nonline play is disabled.";
        string dialogue=noCards?insert:twoTowns;
        var heading=cardHeading!;
        float scale=Math.Min(.73f,293/heading.Measure(dialogue));
        var ink=heading.GlyphBounds(dialogue,scale);
        heading.Draw(ui,dialogue,305-ink.X,bubbleY+(bubbleHeight-ink.Height)*.5f-ink.Y-7,TitleArt.Ink,scale);

        StartupRow(0,noCards?"Check for a card":townA!.Name,noCards?"":"Slot A",254,gold);
        StartupRow(1,noCards?"Continue without saving":townB!.Name,noCards?"":"Slot B",311,gold);
        TitleArt.Rounded(ui,512,414,106,38,19,TitleArt.Ink);
        TitleArt.Ellipse(ui,531,433,12,12,TitleArt.Cream);
        CenteredText("A",new RectF(519,421,24,24),TitleArt.Ink,.82f);
        CenteredText("Select",new RectF(545,414,63,38),TitleArt.Cream,.85f);
    }
    private void StartupRow(int choice,string label,string slot,float y,Color32 gold)
    {
        const float x=301,width=304,height=49;
        bool focus=cardChoice==choice;
        TitleArt.Rounded(ui,x+2,y+4,width,height,24,new Color32(31,47,39,135));
        TitleArt.Rounded(ui,x,y,width,height,24,focus?gold:TitleArt.Ink);
        float border=focus?3:1;
        TitleArt.Rounded(ui,x+border,y+border,width-2*border,height-2*border,24-border,focus?TitleArt.Leaf:TitleArt.Cream);
        if(focus)CenteredText(UiFont.Currency,new RectF(x+11,y,26,height),gold,1.08f);
        var color=focus?TitleArt.Cream:TitleArt.Ink;
        const float scale=1.03f;
        float textX=x+40,textWidth=width-80;
        if(slot.Length==0){CenteredText(label,new RectF(textX,y,textWidth,height),color,scale);return;}

        // The firmware font contains ASCII and the acorn. Draw the separator
        // in the text's midline so the slot labels retain their middle dot.
        const float gap=16;
        float measured=font.Measure(label)+font.Measure(slot);
        float fitted=Math.Min(scale,(textWidth-gap)/measured);
        float nameWidth=font.Measure(label,fitted),slotWidth=font.Measure(slot,fitted);
        float left=x+(width-nameWidth-slotWidth-gap)*.5f;
        CenteredText(label,new RectF(left,y,nameWidth,height),color,fitted);
        TitleArt.Ellipse(ui,left+nameWidth+gap*.5f,y+height*.5f,1.8f,1.8f,color);
        CenteredText(slot,new RectF(left+nameWidth+gap,y,slotWidth,height),color,fitted);
    }
    private void CardRow(int choice,string label,string detail,bool usable,float y)
    {
        bool focus=cardChoice==choice;
        TitleArt.Rounded(ui,100,y,440,42,20,focus&&usable?TitleArt.Leaf:new Color32(236,226,197));
        var ink=focus&&usable?TitleArt.Cream:usable?TitleArt.Ink:new Color32(128,135,112);
        font.Draw(ui,label,120,y+10,ink,.95f);
        if(detail.Length>0)font.Draw(ui,detail,520-font.Measure(detail,.72f),y+13,ink,.72f);
    }
}
