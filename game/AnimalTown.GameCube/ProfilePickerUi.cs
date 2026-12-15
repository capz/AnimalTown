using System;
using AnimalTown;
using Dolphin.Graphics;

// Portraits are baked from the game's original models. No town, skeleton,
// animation or offscreen render target is loaded to choose a resident.
internal sealed class ProfilePickerUi : IDisposable,Hypercube.GameCube.IFrameScene
{
    private static readonly string[] Species=VillagerSpecies.Models;
    private static readonly string[] DeleteActions={"Cancel","Delete"};
    private static readonly Color32 Honey=new Color32(255,183,64),Warm=new Color32(245,226,186),Sage=new Color32(158,181,136);
    private readonly Draw2D ui=new Draw2D(GraphicsDevice.Default,new Draw2DOptions{Width=640,Height=480,VertexCapacity=8192,SpriteCapacity=UiFont.BatchCapacity});
    private readonly TitleBackdrop background=new TitleBackdrop();
    private readonly CachedTexture?[] portraits=new CachedTexture?[VillagerSpecies.Count];
    private readonly string[] names=new string[4];
    private readonly string[] labels=new string[4];
    private readonly int[] species=new int[4];
    private UiFont? font,heading;
    private bool newTown;
    private SaveIndicator? saving;
    internal bool Delete(TownSession session)
    {
        saving??=new SaveIndicator();
        int slot=Selected;
        bool deleted=false;
        saving.Run(()=>deleted=session.DeleteProfile(slot),Draw);
        return deleted;
    }
    internal int Selected;
    internal const int Confirm=1,Busy=2,Failure=3;
    internal int Modal;
    internal bool DeleteFocus;
    internal string Status="";
    internal bool Occupied=>species[Selected]>=0;

    internal ProfilePickerUi(GameState state,bool savedTown)
    {
        try{
            font=UiFont.FromSystem();heading=UiFont.Load("gorditas-bold");
            Selected=state.ActiveProfile;
            Refresh(state,savedTown);
            Dolphin.Diagnostics.DebugOverlay.WriteLine("ANIMALTOWN SETUP HEADER picker logo bytes "+TextureCache.SourceBytesContaining(ContentPaths.Asset("wordmark.dndtex")));
        }catch{Dispose();throw;}
    }
    internal void Refresh(GameState state,bool savedTown)
    {
        newTown=!savedTown;
        var used=new bool[VillagerSpecies.Count];
        for(int i=0;i<GameState.ProfileCount;i++){
                bool occupied=state.Profiles[i].Created&&(savedTown||i!=0);
                names[i]=occupied?state.ProfileName(i):"New Villager";
                labels[i]=CardLabel(names[i]);
                species[i]=occupied?(i==state.ActiveProfile?state.Species:state.Profiles[i].Species):-1;
                if(species[i]>=0){used[species[i]]=true;if(portraits[species[i]]==null)
                    portraits[species[i]]=TextureCache.Load(AnimalTown.ContentPaths.Asset("picker-"+Species[species[i]]+".dndtex"),true);}
        }
        for(int i=0;i<portraits.Length;i++)if(!used[i]&&portraits[i]!=null){TextureCache.Release(portraits[i]!,true);portraits[i]=null;}
    }
    private string CardLabel(string name)
    {
        // Keep even unusually wide 16-character names legible. The selected
        // resident's full name appears beside the vignette when abbreviated.
        if(font!.Measure(name,.60f)<=80)return name;
        int length=name.Length;
        while(length>0&&font.Measure(name.Substring(0,length)+"...",.60f)>80)length--;
        return name.Substring(0,length)+"...";
    }
    private void Center(string text,float x,float y,float scale,float width)
    {
        scale=Math.Min(scale,width/font!.Measure(text));
        font.Draw(ui,text,x-font.Measure(text,scale)*.5f,y,TitleArt.Ink,scale);
    }
    internal void Draw()
    {
        UiNoise.Prepare();background.Prepare();Hypercube.GameCube.FrameRenderer.Draw(GraphicsDevice.Default,TitleBackdrop.Color,this);
    }
    public void SubmitFramePart()
    {
        var device=GraphicsDevice.Default;ui.Begin();background.Draw(ui);
        TitleArt.Panel(ui,36,18,568,440);
        Leaves(186,62);Leaves(454,62);
        TitleArt.Rounded(ui,174,42,292,37,18,Warm);
        string welcome=newTown?"Welcome, neighbor!":"Welcome back!";
        float headingScale=Math.Min(1.18f,264/heading!.Measure(welcome));
        heading.Draw(ui,welcome,320-heading.Measure(welcome,headingScale)*.5f,44,TitleArt.Ink,headingScale);
        for(int i=0;i<3;i++){TitleArt.Ellipse(ui,146+i*9,60,2,2,Honey);TitleArt.Ellipse(ui,476+i*9,60,2,2,Honey);}
        Vignette();
        Center(newTown?"Who's moving in?":"Who is visiting today?",440,154,1,248);
        Center(newTown?"Choose an empty slot to":"Choose your villager to continue",440,192,.76f,248);
        Center(newTown?"create your first villager.":"playing where you left off.",440,212,.76f,248);
        if(labels[Selected]!=names[Selected])Center(names[Selected],440,238,.82f,248);
        TitleArt.Rounded(ui,61,264,240,2,1,new Color32(187,205,163));TitleArt.Rounded(ui,339,264,240,2,1,new Color32(187,205,163));
        TitleArt.Rounded(ui,318,263,3,8,1,new Color32(183,130,65));
        TitleArt.Ellipse(ui,314,261,6,3,Sage);TitleArt.Ellipse(ui,325,261,6,3,Sage);
        for(int i=0;i<4;i++)Card(i);
        TitleArt.Rounded(ui,66,411,508,35,17,TitleArt.Leaf);
        if(Occupied){Button("A","Select",153);Button("B","Back",312);Button("Z","Delete",450);}
        else{Button("A","Select",205);Button("B","Back",374);}
        if(Status.Length>0)Center(Status,320,397,.58f,500);
        if(Modal!=0)DrawDeletion();
        if(saving?.Busy==true)saving.Draw(ui,font!,aboveControls:true);
        ui.End();
    }
    private void DrawDeletion()
    {
        ui.FillRectangle(new RectF(0,0,640,480),new Color32(25,44,36,160));
        TitleArt.Panel(ui,84,111,472,264);
        string title=Modal==Busy?"Deleting villager...":Modal==Failure?"Check memory card":"Delete villager?";
        float scale=Math.Min(1.08f,416/heading!.Measure(title));
        heading.Draw(ui,title,320-heading.Measure(title,scale)*.5f,132,TitleArt.Ink,scale);
        if(Modal==Failure){
            Center("Couldn't verify every save operation.",320,198,.78f,416);
            Center("The last complete save will load.",320,224,.78f,416);
            Center("Check "+SaveCards.Slot+", then return to the title.",320,250,.78f,416);
            TitleArt.Rounded(ui,179,309,282,38,19,TitleArt.Leaf);
            font!.Draw(ui,"Return to title",320-font.Measure("Return to title",.95f)*.5f,317,TitleArt.Cream,.95f);
            return;
        }
        Center(names[Selected],320,180,1.05f,416);
        if(Modal==Busy){
            Center("Keep the memory card in "+SaveCards.Slot+".",320,229,.88f,416);
            Center("Updating and checking the town's saves.",320,261,.75f,416);return;
        }
        Center("Removes their home, furniture and progress.",320,214,.75f,416);
        Center("The town and other villagers will stay.",320,237,.75f,416);
        Center("This cannot be undone.",320,260,.75f,416);
        for(int i=0;i<2;i++){
            float x=127+i*208;bool focus=DeleteFocus==(i==1);
            TitleArt.Rounded(ui,x,309,178,38,19,focus?(i==0?TitleArt.Leaf:new Color32(195,109,84)):Warm);
            font!.Draw(ui,DeleteActions[i],x+89-font.Measure(DeleteActions[i],.95f)*.5f,317,focus?TitleArt.Cream:TitleArt.Ink,.95f);
        }
        Center("A: confirm    B: cancel",320,355,.65f,416);
    }
    private void Leaves(float x,float y)
    {
        var leaf=new Color32(120,158,104);
        TitleArt.Ellipse(ui,x-5,y-6,8,5,leaf);TitleArt.Ellipse(ui,x+4,y+3,7,4,Sage);
        ui.FillTriangle(new Vector2(x-7,y-5),new Vector2(x+11,y+9),new Vector2(x+12,y+7),leaf);
        TitleArt.Ellipse(ui,x+15,y+5,2,2,Honey);
    }
    private void Vignette()
    {
        TitleArt.Ellipse(ui,207,240,101,16,new Color32(175,202,151));TitleArt.Pine(ui,126,230,.8f);TitleArt.Pine(ui,153,223,1.1f);
        // Tiny original cottage/fence, not loaded world/building resources.
        TitleArt.Rounded(ui,262,210,35,25,2,new Color32(240,201,128));
        ui.FillTriangle(new Vector2(256,211),new Vector2(279,186),new Vector2(303,211),new Color32(85,141,116));
        ui.FillTriangle(new Vector2(263,210),new Vector2(279,194),new Vector2(295,210),new Color32(250,216,153));
        ui.FillRectangle(new RectF(275,219,9,16),new Color32(159,115,65));
        ui.FillRectangle(new RectF(266,217,6,7),new Color32(255,236,172));ui.FillRectangle(new RectF(287,217,6,7),new Color32(255,236,172));
        TitleArt.Rounded(ui,146,232,34,3,1,new Color32(233,183,101));
        for(int i=0;i<4;i++)TitleArt.Rounded(ui,148+i*9,225,3,18,1,new Color32(248,205,127));
        TitleArt.Ellipse(ui,218,249,35,5,new Color32(133,162,111));
        int kind=species[Selected];
        if(kind<0)Silhouette(218,152,1.08f);
        else Portrait(kind,new RectF(0,0,256,256),new RectF(145,112,146,146));
        Rays(259,138,1);
    }
    private void Card(int index)
    {
        float x=86+index*122;bool focus=index==Selected;
        TitleArt.Rounded(ui,x+2,286,108,109,25,new Color32(225,203,157));
        if(focus){TitleArt.Rounded(ui,x-3,280,114,116,27,Honey);TitleArt.Rounded(ui,x,283,108,110,24,TitleArt.Cream);}
        TitleArt.Rounded(ui,x+3,286,102,104,22,focus?new Color32(255,216,136):Warm);
        int kind=species[index];
        if(kind<0)Silhouette(x+54,299,.73f);
        else Portrait(kind,kind==2?new RectF(60,0,136,126):new RectF(32,0,192,174),new RectF(x+7,289,94,85));
        TitleArt.Rounded(ui,x+8,362,92,27,13,TitleArt.Cream);TitleArt.Rounded(ui,x+10,364,88,23,11,new Color32(107,151,90));
        float scale=Math.Min(.94f,80/font!.Measure(labels[index]));
        font.Draw(ui,labels[index],x+54-font.Measure(labels[index],scale)*.5f,365+(20-22*scale)*.5f,TitleArt.Cream,scale);
        if(focus)Rays(x-3,281,.7f);
    }
    private void Portrait(int kind,RectF source,RectF destination)
    {
        var image=portraits[kind]!;float scale=image.SourceWidth/256f;
        image.Draw(ui,new RectF(source.X*scale,source.Y*scale,source.Width*scale,source.Height*scale),destination,Color32.White);
    }
    private void Silhouette(float x,float y,float scale)
    {
        TitleArt.Ellipse(ui,x,y+62*scale,24*scale,26*scale,Sage);TitleArt.Ellipse(ui,x,y+25*scale,25*scale,24*scale,Sage);
        ui.FillTriangle(new Vector2(x-24*scale,y+21*scale),new Vector2(x-23*scale,y-3*scale),new Vector2(x-6*scale,y+9*scale),Sage);
        ui.FillTriangle(new Vector2(x+24*scale,y+21*scale),new Vector2(x+23*scale,y-3*scale),new Vector2(x+6*scale,y+9*scale),Sage);
        TitleArt.Ellipse(ui,x,y+38*scale,13*scale,13*scale,TitleArt.Cream);
        TitleArt.Rounded(ui,x-8*scale,y+35*scale,16*scale,5*scale,2*scale,Sage);TitleArt.Rounded(ui,x-2.5f*scale,y+30*scale,5*scale,16*scale,2*scale,Sage);
    }
    private void Rays(float x,float y,float scale)
    {
        for(int i=0;i<3;i++){
            float a=(-115+i*32)*.017453293f,dx=(float)Math.Cos(a),dy=(float)Math.Sin(a),cx=x+dx*13*scale,cy=y+dy*13*scale;
            ui.FillTriangle(new Vector2(cx-dy*2*scale,cy+dx*2*scale),new Vector2(cx+dy*2*scale,cy-dx*2*scale),new Vector2(cx+dx*10*scale,cy+dy*10*scale),Honey);
        }
    }
    private void Button(string key,string text,float x)
    {
        TitleArt.ButtonGlyph(ui,font!,key,x,428);
        font!.Draw(ui,text,x+20,418,TitleArt.Cream,1);
    }
    public void Dispose()
    {
        for(int i=0;i<portraits.Length;i++)if(portraits[i]!=null)TextureCache.Release(portraits[i]!);
        saving?.Dispose();heading?.Release();font?.Release();background.Dispose();ui.Dispose();TextureCache.TrimUnused();
    }
}
