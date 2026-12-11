#if ANIMALTOWN_ONLINE_PLAY
using System;
using Dolphin.Graphics;
using Dolphin.Timing;

internal sealed partial class OnlineMenuUi
{
    private const string AuditIntroduction="Oh, while you were away, a few things happened around town, let's take a look.";
    private static readonly Color32 AuditGold=new Color32(246,211,113);
    private readonly TextPages auditParagraphs=new TextPages(31);
    private StartupKoban? auditCounter;
    private string auditDialogue="";
    private bool auditSaving;

    internal bool AuditOnLocation=>auditDialogue.Length!=0&&reviewWorld?.AuditOfficerAvailable==true;

    internal int ShowReviewIntroduction(Action? tick,long until)
    {
        EndReview();
        Set("Town review","",AuditIntroduction,null,"A: continue");
        auditParagraphs.Set(AuditIntroduction);
        auditDialogue=auditParagraphs.Window(0,auditParagraphs.Lines);
        using var counter=new StartupKoban();
        auditCounter=counter;
        try{return Choose(tick,false,until);}
        finally{auditCounter=null;auditDialogue="";}
    }

    internal void AuditDecision(string dialogue)
    {
        auditParagraphs.Set(dialogue);
        auditDialogue=auditParagraphs.Window(0,auditParagraphs.Lines);
        reviewWorld?.PrepareAuditOfficer();
    }

    internal void PresentAuditSave(Action? tick=null)
    {
        auditSaving=true;
        try
        {
            var pad=Present(tick);
            reviewWorld?.InspectReview(pad);
        }
        finally{auditSaving=false;}
    }

    private void FinishFrame()
    {
        if(auditSaving)DrawAuditSpinner();
        FrameProfile.Draw(ui);
        ui.End();
    }

    private void DrawAuditCounter()
    {
        AuditBalloon(282,82,337,152,new Vector2(253,197),auditDialogue);
        AuditAction("Continue",118);
    }

    private void DrawAuditDecision()
    {
        var officer=reviewWorld!.AuditOfficerScreen;
        float subject=reviewWorld.AuditSpotScreen.X;
        bool right=officer.X+subject<620;
        float left=right?300:22;
        float nearEdge=right?left:left+318;
        var tail=new Vector2(Math.Clamp(officer.X,nearEdge-75,nearEdge+75),Math.Clamp(officer.Y,114,234));
        AuditBalloon(left,77,318,137,tail,auditDialogue);
        for(int i=0;i<rows.Length;i++)
        {
            const float width=280,height=42;
            float x=left+19,y=231+i*48;
            bool focus=i==selected;
            TitleArt.Rounded(ui,x+2,y+3,width,height,20,new Color32(31,47,39,135));
            TitleArt.Rounded(ui,x,y,width,height,20,focus?AuditGold:TitleArt.Ink);
            float inset=focus?3:1;
            TitleArt.Rounded(ui,x+inset,y+inset,width-inset*2,height-inset*2,20-inset,focus?TitleArt.Leaf:TitleArt.Cream);
            if(focus)CenterAuditText(UiFont.Currency,x+9,y,27,height,1.04f,AuditGold);
            CenterAuditText(rows[i],x+34,y,width-68,height,.94f,focus?TitleArt.Cream:TitleArt.Ink);
        }
        TitleArt.Rounded(ui,20,426,132,34,17,TitleArt.Ink);
        CenterAuditText("Stick: inspect",20,426,132,34,.81f,TitleArt.Cream);
        if(!auditSaving)AuditAction("Choose",106);
    }

    private void AuditBalloon(float x,float y,float width,float height,Vector2 tip,string dialogue)
    {
        const float radius=28;
        float edge=tip.X<x+width*.5f?x:x+width,inside=edge< x+width*.5f?13:-13;
        float tailY=Math.Clamp(tip.Y,y+radius+7,y+height-radius-16);
        TitleArt.Rounded(ui,x+3,y+5,width,height,radius,new Color32(31,47,39,125));
        ui.FillTriangle(tip,new Vector2(edge+inside,tailY-15),new Vector2(edge+inside,tailY+16),TitleArt.Ink);
        TitleArt.Rounded(ui,x,y,width,height,radius,TitleArt.Ink);
        TitleArt.Rounded(ui,x+2,y+2,width-4,height-4,radius-2,TitleArt.Cream);
        ui.FillTriangle(new Vector2(tip.X+(tip.X<edge?5:-5),tip.Y),
            new Vector2(edge+inside,tailY-11),new Vector2(edge+inside,tailY+12),TitleArt.Cream);

        float scale=Math.Min(.75f,(width-44)/Math.Max(1f,heading.Measure(dialogue)));
        var ink=heading.GlyphBounds(dialogue,scale);
        if(ink.Height>height-34)
        {
            scale*=(height-34)/ink.Height;
            ink=heading.GlyphBounds(dialogue,scale);
        }
        heading.Draw(ui,dialogue,x+22-ink.X,y+(height-ink.Height)*.5f-ink.Y,TitleArt.Ink,scale);
    }

    private void AuditAction(string label,float width)
    {
        float x=618-width;
        TitleArt.Rounded(ui,x,426,width,34,17,TitleArt.Ink);
        TitleArt.Ellipse(ui,x+18,443,11,11,TitleArt.Cream);
        CenterAuditText("A",x+7,432,22,22,.80f,TitleArt.Ink);
        CenterAuditText(label,x+30,426,width-35,34,.85f,TitleArt.Cream);
    }

    private void CenterAuditText(string text,float x,float y,float width,float height,float scale,Color32 color)
    {
        scale=Math.Min(scale,(width-4)/Math.Max(1f,font.Measure(text)));
        var ink=font.GlyphBounds(text,scale);
        font.Draw(ui,text,x+(width-ink.Width)*.5f-ink.X,y+(height-ink.Height)*.5f-ink.Y,color,scale);
    }

    private void DrawAuditSpinner()
    {
        TitleArt.Rounded(ui,16,14,106,32,16,TitleArt.Ink);
        int phase=(int)(Clock.Timestamp/95000%8);
        for(int i=0;i<8;i++)
        {
            float angle=i*.7853982f;
            float x=33+8*(float)Math.Cos(angle),y=30+8*(float)Math.Sin(angle);
            int age=(phase-i+8)%8;
            TitleArt.Ellipse(ui,x,y,age==0?2.3f:1.55f,age==0?2.3f:1.55f,
                age==0?AuditGold:new Color32(255,245,221,(byte)(185-age*19)));
        }
        CenterAuditText("Saving",44,14,68,32,.77f,TitleArt.Cream);
    }
}
#endif
