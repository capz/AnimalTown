using System;
using System.IO;
using AnimalTown;
using Dolphin.Diagnostics;
using Dolphin.Graphics;
using Dolphin.Input;
using Dolphin.Timing;

// Town resources remain deferred until Start; the title owns its health check.
internal sealed partial class TitleScreen : IDisposable,Hypercube.GameCube.IFrameScene
{
    private readonly GraphicsDevice device=GraphicsDevice.Default;
    private readonly Draw2D ui=new Draw2D(GraphicsDevice.Default,new Draw2DOptions{VertexCapacity=4096,SpriteCapacity=UiFont.BatchCapacity});
    private readonly Camera2D composition=new Camera2D();
    private float canvasMargin;
    private readonly SaveIndicator saveIndicator=new SaveIndicator();
    private readonly UiFont font=UiFont.FromSystem();
    private readonly CachedTexture logo=TextureCache.Load(AnimalTown.ContentPaths.Asset("wordmark.dndtex"),true);
    private readonly TitleBackdrop background=new TitleBackdrop();
    private readonly MenuNavigation navigation=new MenuNavigation();
    private readonly DevConfig config;
    private readonly UserOptions options;
    private UiFont? optionsHeading;
    private OptionsSnapshot originalOptions;
    private readonly int[] rows=new int[DevConfig.SettingCount+2];
#if ANIMALTOWN_ONLINE_PAIRING
    private string originalOrigin="",onlineOrigin="",onlineChannel="Unavailable";
    private readonly OnlineServiceStatus onlineStatus=new OnlineServiceStatus();
#endif
    private string buildBadge="";
    private int selected,debugSelected,optionRow,optionChoice;
    private bool debugOpen,dirty,optionsOpen,confirmDelete,deleteFocus,deleting;
    private int deleteDevice;
    private bool twoDeleteCards;
    private ulong deleteSerialA,deleteSerialB;
    private string optionsStatus="";
    private string status="";
    private const float BodyScale=1.2f,HelpScale=1;
    private const int TitleColumnX=140,TitleColumnWidth=360,TitleRowHeight=34,TitleRowStep=42;
    private const int DebugPageSize=6;
    private const int VideoOptionCount=3;
#if ANIMALTOWN_ONLINE_PAIRING
    private const int OnlineChannelRow=VideoOptionCount,DeleteOptionRow=OnlineChannelRow+1;
#else
    private const int DeleteOptionRow=VideoOptionCount;
#endif
    private const int OptionCount=DeleteOptionRow+1;
    internal static bool LinkRequested {get;private set;}
    internal static bool RestoreRequested {get;private set;}
    private readonly PhysicalKeyboard keyboard=new PhysicalKeyboard();
    private readonly ClockPlayIcon statusIcons=new ClockPlayIcon();
    private bool hasTown,showOnlineAction,eligibleOnlineAction,serviceReachable;
    private bool Restoring=>showOnlineAction&&!hasTown&&selected==1;
    private int UpdateIndex=>showOnlineAction?2:1;
    private bool Linking=>hasTown&&showOnlineAction&&selected==1;
    private void RefreshTowns()
    {
        var a=SaveCards.InspectTitleTown(4);
        var b=SaveCards.InspectTitleTown(5);
        hasTown=a!=SaveCards.TitleTown.None||b!=SaveCards.TitleTown.None;
#if ANIMALTOWN_ONLINE_PAIRING
        eligibleOnlineAction=!hasTown||a==SaveCards.TitleTown.Unlinked||b==SaveCards.TitleTown.Unlinked;
#else
        eligibleOnlineAction=false;
#endif
        showOnlineAction=eligibleOnlineAction&&serviceReachable;
        selected=optionsOpen?OptionsIndex:0;
    }
    private bool showUpdate;
    private void RefreshNetworkRows(bool reachable,bool update)
    {
        if(serviceReachable==reachable&&showUpdate==update)return;
        // Remember the action, since either network row may appear or disappear.
        bool options=selected==OptionsIndex,debug=selected==DebugIndex;
        bool updating=showUpdate&&selected==UpdateIndex;
        bool linking=Linking,restoring=Restoring;
        bool connected=reachable&&!serviceReachable;
        serviceReachable=reachable;
        if(connected)RefreshTowns();
        showOnlineAction=reachable&&eligibleOnlineAction;
        showUpdate=update;
        selected=options?OptionsIndex:debug?DebugIndex:updating&&showUpdate?UpdateIndex:
            showOnlineAction&&((hasTown&&linking)||(!hasTown&&restoring))?1:0;
    }
    private int OptionsIndex=>showUpdate?UpdateIndex+1:UpdateIndex;
    private int DebugIndex=>OptionsIndex+1;
    private int MenuCount=>DebugIndex+(DebugMenuSettings.Visible?1:0);
    private int lastTitleLayout=-1;
    private string statusSource="",statusLine1="",statusLine2="";
    private float statusWidth;
    private TitleScreen(DevConfig config,UserOptions options)
    {
        this.config=config;this.options=options;status=VideoOptions.Status;
        RefreshTowns();
        int at=0;
#if ANIMALTOWN_ONLINE_PAIRING
        RefreshOnlineChannel();
#else
        buildBadge=OnlineServiceChannel.BuildLabel("Offline",BuildInfo.Version);
#endif
        rows[at++]=0;
        for(int i=1;i<DevConfig.Count;i++)if(DevConfig.IsSetting(i)&&i!=DevConfig.GroundMipBandsIndex&&i!=DevConfig.SnowEnabledIndex){
            if(i==DevConfig.SnowDarknessIndex)rows[at++]=DevConfig.SnowEnabledIndex;
            rows[at++]=i;if(i==23)rows[at++]=DevConfig.GroundMipBandsIndex;
            if(i==DevConfig.SdkPerformanceIndex)rows[at++]=DevConfig.TexturePreloadOption;
        }
        rows[at]=DevConfig.Mem1Option;
    }
    internal static bool Run(DevConfig config,UserOptions options,out StartupTown? selectedTown,out bool saveConfig)
    {
        string launchError="";
        while(true){
            bool start=RunMenu(config,options,launchError,out selectedTown,out saveConfig,out bool update);
            if(!update)return start;

            // RunMenu has returned, so its title, network client and texture
            // leases are gone before the native launcher stages the entire DOL.
            AnimalTown.GameCube.NativeTexturePages.Collect();
            try{
                UiNoise.ReleaseForUpdater();
                UpdaterLaunch.Request();
                return false;
            }catch(Exception error){
                launchError=error.Message??"";
                if(launchError.Length==0)launchError="Update failed: "+UpdaterLaunch.Operation+".";
            }
        }
    }
    private static bool RunMenu(DevConfig config,UserOptions options,string launchError,
        out StartupTown? selectedTown,out bool saveConfig,out bool update)
    {
        update=false;
        LinkRequested=false;RestoreRequested=false;
        selectedTown=null;saveConfig=false;
        using var title=new TitleScreen(config,options);
        if(TownDataStorage.Status.Length>0){title.status=TownDataStorage.Status;TownDataStorage.Status="";}
        if(launchError.Length>0){
            title.status=launchError;
            title.showUpdate=true;
            title.selected=title.UpdateIndex;
        }
        DebugOverlay.WriteLine("ANIMALTOWN TITLE READY (town assets deferred)");
        DebugOverlay.WriteLine("ANIMALTOWN TITLE LOGO "+title.logo.SourceWidth+"x"+title.logo.SourceHeight+" bytes "+title.logo.Bytes);
        while(true){
            title.Draw();RuntimeOptions.Wait();Controller.Update();var p=Controller.GetState(0);
#if ANIMALTOWN_ONLINE_PAIRING
            if(!title.cardOpen){
                title.onlineStatus.Update(title.onlineOrigin,Clock.Timestamp);
                title.RefreshNetworkRows(title.onlineStatus.Reachable,title.onlineStatus.UpdateAvailable||launchError.Length>0);
            }
#endif
            if(!title.cardOpen&&DebugMenuSettings.Read(p)){
                if(!DebugMenuSettings.Visible){if(title.debugOpen)title.Save();title.debugOpen=false;title.selected=Math.Min(title.selected,title.MenuCount-1);}
                continue;
            }
            int direction=title.navigation.Read(title.cardOpen?"save-card":title.confirmDelete?"delete-town":title.optionsOpen?"title-options":title.debugOpen?"dev-config":"title",0,p.Stick.X,p.Stick.Y,(int)p.PressedButtons,Clock.Timestamp,true);
            if(title.cardOpen){
                if(!title.CardInput(direction,p.A.WasPressed||p.Start.WasPressed,p.B.WasPressed,p.X.WasPressed))continue;
                if(title.StartTown(out selectedTown,out saveConfig))return true;
                continue;
            }
            if(title.optionsOpen){title.OptionsInput(direction,p.A.WasPressed,p.B.WasPressed);continue;}
            if(title.debugOpen){
                if(p.B.WasPressed||p.Start.WasPressed){title.Save();title.debugOpen=false;continue;}
                if(direction==MenuNavigation.Up)title.debugSelected=(title.debugSelected+title.rows.Length-1)%title.rows.Length;
                if(direction==MenuNavigation.Down)title.debugSelected=(title.debugSelected+1)%title.rows.Length;
                if(p.A.WasPressed||direction==MenuNavigation.Left||direction==MenuNavigation.Right||p.X.WasPressed){
                    int row=title.rows[title.debugSelected];
                    if((p.X.WasPressed&&DevConfig.IsSlider(row))||(p.A.WasPressed&&DevConfig.IsSnowSlider(row)))config.Reset(row);
                    else if(!p.X.WasPressed)config.Adjust(row,direction==MenuNavigation.Left?-1:1);
                    else continue;
                    if(!DevConfig.SessionOnly(row))title.dirty=true;
                    if(row==DevConfig.Mem1Option)NativeMemory.SetMem1(config.Mem1Enabled);
                    DevConfigStorage.ApplyGlobal(config);
                }
                continue;
            }
            if(direction==MenuNavigation.Up)title.selected=(title.selected+title.MenuCount-1)%title.MenuCount;
            if(direction==MenuNavigation.Down)title.selected=(title.selected+1)%title.MenuCount;
            if(!p.A.WasPressed&&!(p.Start.WasPressed&&title.selected==0))continue;
            if(title.selected==title.DebugIndex&&DebugMenuSettings.Visible){title.debugOpen=true;continue;}
            if(title.selected==title.OptionsIndex){
                title.optionsHeading=UiFont.Load("gorditas-bold");title.optionsOpen=true;title.optionRow=0;title.ResetOptionChoice();
                title.originalOptions=new OptionsSnapshot(options);
                title.optionsStatus=VideoOptions.Status;
#if ANIMALTOWN_ONLINE_PAIRING
                title.RefreshOnlineChannel();title.originalOrigin=title.onlineOrigin;
#endif
                continue;
            }
#if ANIMALTOWN_ONLINE_PLAY
            if(title.Restoring){
                title.Save();RestoreRequested=true;LoadingScreen.Draw();return false;
            }
#endif
            if(title.selected==0||title.Linking){
                if(title.ChooseStartCard()&&title.StartTown(out selectedTown,out saveConfig))return true;
                continue;
            }
            if(!title.showUpdate||title.selected!=title.UpdateIndex)continue;
            title.Save();
            title.PresentUpdater();
            update=true;
            return false;
        }
    }
    private bool StartTown(out StartupTown? selectedTown,out bool saveConfig)
    {
        selectedTown=selectedStartupTown;saveConfig=false;
        if(Linking){
            if(selectedTown==null){RefreshTowns();status="Insert a card with an unlinked town.";return false;}
            saveConfig=dirty;
            LinkRequested=true;
            LoadingScreen.Draw();
            return true;
        }
        if(selectedTown==null&&TownDataStorage.Pending()){status="Finish town deletion in Options before starting.";return false;}
        DevConfigStorage.ApplyGlobal(config);LoadingScreen.Draw();
        if(selectedTown==null)Save();
        else saveConfig=dirty;
        return true;
    }
    private void Save()
    {
        if(!dirty)return;
        bool saved=false;
        saveIndicator.Run(()=>saved=DevConfigStorage.Save(config),Draw);
        if(saved)dirty=false;
        status=DevConfigStorage.Status;
    }
    private void Draw()
    {
        keyboard.Poll();
        statusIcons.Prepare(serviceReachable?ClockPlayStatus.Online:ClockPlayStatus.Local,keyboard.Connected);
        UiNoise.Prepare();background.Prepare();Hypercube.GameCube.FrameRenderer.Draw(GraphicsDevice.Default,TitleBackdrop.Color,this);FrameProfile.PollMemory();
    }
    private void BeginComposition()
    {
        var size=ui.LogicalSize;composition.Zoom=size.Y/480;canvasMargin=(size.X/composition.Zoom-640)*.5f;
        composition.Position=new Vector2(-canvasMargin,0);ui.Begin(composition);
    }
    public void SubmitFramePart()
    {
        DebugOverlay.TextVisible=false;DebugOverlay.PerformanceVisible=false;
        if(presentingUpdater){DrawUpdater();return;}
        if(cardScene!=null)cardScene.Draw();
        else{ui.Begin();background.Draw(ui);ui.End();}
        // Reuse one batch for the full backdrop and centered composition. Scale
        // height as Fit would, while retaining the full display for modal shade.
        BeginComposition();
        if(cardOpen){DrawCards();if(saveIndicator.Busy)saveIndicator.Draw(ui,font,aboveControls:true);ui.End();return;}
        bool showStatus=status.Length>0&&!optionsOpen&&!debugOpen;
        int menuY=Math.Min(296,(showStatus?395:450)-TitleRowHeight-TitleRowStep*(MenuCount-1));
        int logoHeight=Math.Min(logo.SourceHeight,menuY-70),logoY=menuY-36-logoHeight;
        // TitleArt.Logo centers the fitted artwork inside its bounds.
        float drawnHeight=Math.Min(logoHeight,TitleColumnWidth*(float)logo.SourceHeight/logo.SourceWidth);
        int panelY=logoY+(int)(logoHeight*.5f+drawnHeight/6);
        int panelHeight=(showStatus?464:menuY+TitleRowStep*(MenuCount-1)+TitleRowHeight+18)-panelY;
        TitleArt.Panel(ui,104,panelY,432,panelHeight);
        int logoX=TitleColumnX+(TitleColumnWidth-logo.SourceWidth)/2;
        TitleArt.Logo(ui,logo,new RectF(logoX,logoY,logo.SourceWidth,logoHeight));
        const string tagline="A little life, well rooted.";
        CenteredText(tagline,new RectF(TitleColumnX,menuY-32,TitleColumnWidth,26),TitleArt.Ink,1.1f);
        MenuRow(0,hasTown?"Continue":"Start",menuY);
#if ANIMALTOWN_ONLINE_PAIRING
        if(showOnlineAction)MenuRow(1,hasTown?"Link town":"Restore save",menuY+TitleRowStep);
#endif
        if(showUpdate)MenuRow(UpdateIndex,"Update",menuY+TitleRowStep*UpdateIndex);
        MenuRow(OptionsIndex,"Options",menuY+TitleRowStep*OptionsIndex);
        if(DebugMenuSettings.Visible)MenuRow(DebugIndex,"Debug configuration",menuY+TitleRowStep*DebugIndex);
        int layout=MenuCount+(showStatus?8:0);
        if(!optionsOpen&&!debugOpen&&!cardOpen&&layout!=lastTitleLayout){
            lastTitleLayout=layout;
            DebugOverlay.WriteLine("ANIMALTOWN TITLE LAYOUT rows "+MenuCount+" status "+(showStatus?1:0)+" panel 104,"+panelY+",432,"+panelHeight+" logo "+logoX+","+logoY+","+logo.SourceWidth+","+logoHeight+" menu 140,"+menuY+",360,34 step 42");
        }
        if(optionsOpen)DrawOptions();
        else if(debugOpen)DrawDebug();
        else{
            if(showStatus)DrawStatus(status,TitleColumnX,402,TitleColumnWidth,true);
            DrawBuildBadge(12);
            statusIcons.Draw(ui,32-canvasMargin,432,255,new Color32(18,35,27,150));
        }
        if(saveIndicator.Busy)saveIndicator.Draw(ui,font,aboveControls:true);
        ui.End();
    }
    private RectF ScreenBounds()=>new RectF(-canvasMargin,0,640+2*canvasMargin,480);
    private void DrawBuildBadge(float y)
    {
        const float scale=.72f;
        var ink=font.GlyphBounds(buildBadge,scale);
        // Center the service indicator and build label above the logo.
        float x=TitleColumnX+(TitleColumnWidth-ink.Width-16)*.5f;
        bool reachable=false;
#if ANIMALTOWN_ONLINE_PAIRING
        reachable=onlineStatus.Reachable;
#endif
        TitleArt.Ellipse(ui,x+4,y+7,4,4,reachable?new Color32(75,155,97):new Color32(72,76,74));
        font.Draw(ui,buildBadge,x+16-ink.X,y+(14-ink.Height)*.5f-ink.Y,TitleArt.Ink,scale);
    }
    private void MenuRow(int index,string label,float y)
    {
        bool focus=index==selected;
        TitleArt.Rounded(ui,TitleColumnX,y,TitleColumnWidth,TitleRowHeight,17,focus?TitleArt.Leaf:new Color32(236,226,197));
        CenteredText(label,new RectF(TitleColumnX,y,TitleColumnWidth,TitleRowHeight),focus?TitleArt.Cream:TitleArt.Ink,BodyScale);
    }
    private void CenteredText(string text,RectF bounds,Color32 color,float scale)
    {
        var ink=font.GlyphBounds(text,scale);
        font.Draw(ui,text,bounds.X+(bounds.Width-ink.Width)*.5f-ink.X,
            bounds.Y+(bounds.Height-ink.Height)*.5f-ink.Y,color,scale);
    }
    private void ResetOptionChoice()
    {
#if ANIMALTOWN_ONLINE_PAIRING
        if(optionRow==OnlineChannelRow){optionChoice=ActiveChannelChoice;return;}
#endif
        optionChoice=optionRow==0?Math.Max(0,VideoOptions.ActiveResolution-1):optionRow==1?device.Display.Widescreen?0:1:VideoOptions.FullResolutionAa?0:1;
    }
    private void OptionsInput(int direction,bool activate,bool back)
    {
        if(confirmDelete){
            if(back){confirmDelete=false;return;}
            if(twoDeleteCards&&(direction==MenuNavigation.Up||direction==MenuNavigation.Down)){
                deleteDevice=deleteDevice==4?5:4;deleteFocus=false;return;
            }
            if(direction==MenuNavigation.Left||direction==MenuNavigation.Up)deleteFocus=false;
            if(direction==MenuNavigation.Right||direction==MenuNavigation.Down)deleteFocus=true;
            if(!activate)return;
            if(deleteFocus){
                deleting=true;Draw();
                TownDataStorage.Delete(deleteDevice,deleteDevice==4?deleteSerialA:deleteSerialB);
                RefreshTowns();optionsStatus=TownDataStorage.Status;TownDataStorage.Status="";
                deleting=false;
            }
            confirmDelete=false;return;
        }
        if(back){CloseOptions();return;}
        if(direction==MenuNavigation.Up||direction==MenuNavigation.Down){
            optionRow=(optionRow+(direction==MenuNavigation.Up?OptionCount-1:1))%OptionCount;ResetOptionChoice();
        }
#if ANIMALTOWN_ONLINE_PAIRING
        if(optionRow==OnlineChannelRow){
            if(direction==MenuNavigation.Left)optionChoice=0;
            if(direction==MenuNavigation.Right)optionChoice=1;
            if(activate)ApplyOnlineChannel();
            return;
        }
#endif
        if(optionRow<VideoOptionCount&&(direction==MenuNavigation.Left||direction==MenuNavigation.Right))optionChoice=1-optionChoice;
        if(!activate)return;
        if(optionRow==DeleteOptionRow){
            bool a=TownDataStorage.HasData(4,out deleteSerialA),b=TownDataStorage.HasData(5,out deleteSerialB);
            if(!a&&!b){optionsStatus="No town data found. Check your memory card.";return;}
            twoDeleteCards=a&&b;
            deleteDevice=b&&(!a||SaveCards.Device==5)?5:4;
            confirmDelete=true;deleteFocus=false;return;
        }
        if(optionRow==2){
            if(!VideoOptions.ApplyEdgeSmoothing(options,optionChoice==0)){optionsStatus=VideoOptions.Status;return;}
        }else{
            int resolution=optionRow==0?optionChoice+1:options.Resolution;
            bool wide=optionRow==1?optionChoice==0:device.Display.Widescreen;
            if(!VideoOptions.Apply(resolution,wide,optionRow==0)){optionsStatus=VideoOptions.Status;return;}
            options.Resolution=resolution;options.Widescreen=wide;
        }
        UpdateOptionsStatus();
    }
    private bool ChannelChanged {
        get{
#if ANIMALTOWN_ONLINE_PAIRING
            return originalOrigin!=onlineOrigin;
#else
            return false;
#endif
        }
    }
    private void UpdateOptionsStatus()
    {
        optionsStatus=!originalOptions.Changed(options)&&!ChannelChanged?"":SaveCards.Enabled?
            "Applied. Changes will be saved on exit.":"Applied for this session. Saving is disabled.";
    }
    private void CloseOptions()
    {
        bool preferences=originalOptions.Changed(options);
        bool channel=ChannelChanged;
        if(preferences||channel){
            string result="";
            saveIndicator.Run(()=>{
                if(preferences){UserOptionsStorage.Save(options);result=UserOptionsStorage.Status;}
#if ANIMALTOWN_ONLINE_PAIRING
                if(channel){
                    try{
                        if(!OnlineServiceOrigin.TrySwitchChannel(onlineOrigin))result="This town is linked. The channel was not changed.";
                        else if(!preferences)result="Selected "+onlineChannel+" on "+SaveCards.Slot+".";
                    }catch(Exception){result="Could not save the channel. Check the memory card.";}
                }
#endif
            },Draw);
#if ANIMALTOWN_ONLINE_PAIRING
            if(channel)RefreshOnlineChannel();
#endif
            status=result;
        }
        optionsOpen=false;optionsHeading?.Release();optionsHeading=null;TextureCache.TrimUnused();
    }
    private void DrawOptions()
    {
        ui.FillRectangle(ScreenBounds(),new Color32(25,44,36,155));
        TitleArt.Panel(ui,44,24,552,432);
        optionsHeading!.Draw(ui,"Options",74,40,TitleArt.Ink,1.4f);
        font.Draw(ui,"Video",76,89,TitleArt.Leaf,1.25f);
        OptionRow(0,"Resolution","480p","576p",127,VideoOptions.ActiveResolution-1);
        OptionRow(1,"Widescreen","Yes","No",175,device.Display.Widescreen?0:1);
        OptionRow(2,"Edge smoothing","On","Off",223,VideoOptions.FullResolutionAa?0:1);
#if ANIMALTOWN_ONLINE_PAIRING
        OptionRow(OnlineChannelRow,"Online channel","Prod","Staging",271,ActiveChannelChoice);
#else
        font.Draw(ui,"Online channel",82,271,TitleArt.Ink,BodyScale);
        const string offline="Offline build";
        font.Draw(ui,offline,558-font.Measure(offline,HelpScale),271,new Color32(128,135,112),HelpScale);
#endif
        font.Draw(ui,"Data",76,305,TitleArt.Leaf,1.25f);
        TitleArt.Rounded(ui,62,331,516,44,19,optionRow==DeleteOptionRow?new Color32(232,202,168):new Color32(236,226,197));
        font.Draw(ui,"Delete town data",82,338,TitleArt.Ink,BodyScale);
        if(!saveIndicator.Busy)DrawStatus(optionsStatus,74,383,492);
        DrawOptionsLegend();
        if(confirmDelete)DrawDeleteConfirmation();
    }
    private void DrawOptionsLegend()
    {
        const float y=437,diameter=20,pairGap=3,labelGap=6,groupGap=28;
        float select=font.Measure("Select",HelpScale),apply=font.Measure("Apply",HelpScale);
        float width=4*diameter+pairGap+3*labelGap+2*groupGap+select+apply+font.Measure("Back",HelpScale);
        float x=(640-width)*.5f;
        TitleArt.ButtonGlyph(ui,font,"<",x+diameter*.5f,y,onCream:true);
        x+=diameter+pairGap;
        TitleArt.ButtonGlyph(ui,font,">",x+diameter*.5f,y,onCream:true);
        x+=diameter+labelGap;
        font.Draw(ui,"Select",x,y-11,TitleArt.Ink,HelpScale);
        x+=select+groupGap;
        TitleArt.ButtonGlyph(ui,font,"A",x+diameter*.5f,y,onCream:true);
        x+=diameter+labelGap;
        font.Draw(ui,"Apply",x,y-11,TitleArt.Ink,HelpScale);
        x+=apply+groupGap;
        TitleArt.ButtonGlyph(ui,font,"B",x+diameter*.5f,y,onCream:true);
        font.Draw(ui,"Back",x+diameter+labelGap,y-11,TitleArt.Ink,HelpScale);
    }
    private void OptionRow(int row,string label,string first,string second,float y,int active)
    {
        if(optionRow==row)TitleArt.Rounded(ui,62,y-7,516,44,19,new Color32(221,231,188));
        font.Draw(ui,label,82,y,TitleArt.Ink,BodyScale);
        float secondWidth=font.Measure(second,BodyScale),firstWidth=font.Measure(first,BodyScale);
        float secondX=558-secondWidth,firstX=secondX-30-firstWidth;
        OptionValue(row,0,first,firstX,y,firstWidth,active);
        OptionValue(row,1,second,secondX,y,secondWidth,active);
    }
    private void OptionValue(int row,int value,string label,float x,float y,float width,int active)
    {
        if(optionRow==row&&optionChoice==value)TitleArt.Rounded(ui,x-8,y-5,width+16,35,12,new Color32(244,238,204));
        font.Draw(ui,label,x,y,TitleArt.Ink,BodyScale);
        if(active==value)ui.FillRectangle(new RectF(x,y+28,width,3),TitleArt.Leaf);
    }
    private void DrawDeleteConfirmation()
    {
        ui.FillRectangle(ScreenBounds(),new Color32(25,44,36,165));
        TitleArt.Panel(ui,44,108,552,268);
        optionsHeading!.Draw(ui,deleting?"Deleting town...":"Delete town data?",76,132,TitleArt.Ink,1.25f);
        string slot=deleteDevice==5?"Slot B":"Slot A";
        font.Draw(ui,"Erase the town and ALL villagers on "+slot+"?\nThis erases only this card. Cloud saves\nexpire after 4 months without a sync."+
            (twoDeleteCards?"\nUp / Down to change slot":""),76,177,TitleArt.Ink,1.05f);
        if(deleting)return;
        TitleArt.Rounded(ui,76,298,216,48,22,!deleteFocus?TitleArt.Leaf:new Color32(236,226,197));
        TitleArt.Rounded(ui,348,298,216,48,22,deleteFocus?new Color32(162,69,55):new Color32(236,226,197));
        font.Draw(ui,"Cancel",184-font.Measure("Cancel",BodyScale)/2,307,!deleteFocus?TitleArt.Cream:TitleArt.Ink,BodyScale);
        font.Draw(ui,"Delete",456-font.Measure("Delete",BodyScale)/2,307,deleteFocus?TitleArt.Cream:TitleArt.Ink,BodyScale);
    }
    private void DrawDebug()
    {
        ui.FillRectangle(ScreenBounds(),new Color32(25,44,36,150));
        TitleArt.Panel(ui,44,24,552,432);
        font.Draw(ui,"Debug configuration",74,45,TitleArt.Ink,1.4f);
        int first=debugSelected/DebugPageSize*DebugPageSize;
        for(int i=first;i<Math.Min(rows.Length,first+DebugPageSize);i++){
            float y=124+(i-first)*36;
            if(i==debugSelected)TitleArt.Rounded(ui,62,y-4,516,34,15,new Color32(221,231,188));
            font.Draw(ui,Label(rows[i]),76,y,TitleArt.Ink,1.1f);
        }
        string page=(first+1)+"-"+Math.Min(rows.Length,first+DebugPageSize)+" / "+rows.Length;
        font.Draw(ui,page,558-font.Measure(page,HelpScale),90,TitleArt.Ink,HelpScale);
        font.Draw(ui,DevConfig.IsSnowSlider(rows[debugSelected])?"Left/Right: change   A: reset":"A / Left / Right: change",74,342,TitleArt.Ink,HelpScale);
        font.Draw(ui,rows[debugSelected]==DevConfig.Mem1Option?"B: save   Applies to new loads and captures":
            rows[debugSelected]==DevConfig.TexturePreloadOption?"B: save and close   Restart game to apply":"X: reset slider   B: save and close",74,371,TitleArt.Ink,HelpScale);
        if(!saveIndicator.Busy)DrawStatus(DevConfig.SessionOnly(rows[debugSelected])?"Session only. Resets on restart.":dirty?"Changes will be saved to dev config.":DevConfigStorage.Status,74,404,492);
    }
    // Reflow only when a message changes. Keep two readable lines instead of
    // scaling small status/error text down to fit a TV-sized panel.
    private void DrawStatus(string text,float x,float y,float width,bool centered=false)
    {
        if(statusSource!=text||statusWidth!=width){
            statusSource=text;statusWidth=width;
            // Exception text may contain line breaks. Bound physical lines as
            // well as width so feedback always fits the two-line footer.
            string message=text.Replace('\r',' ').Replace('\n',' ');
            statusLine1=message;statusLine2="";
            int count=FitText(message,width);
            if(count<message.Length){
                for(int i=count-1;i>0;i--)if(message[i]==' '){count=i;break;}
                statusLine1=message.Substring(0,count);int start=count;while(start<message.Length&&message[start]==' ')start++;
                string rest=message.Substring(start);int tail=FitText(rest,width);
                statusLine2=tail<rest.Length?rest.Substring(0,FitText(rest,width-font.Measure("...",HelpScale)))+"...":rest;
            }
        }
        if(centered){
            var first=font.GlyphBounds(statusLine1,HelpScale);var second=font.GlyphBounds(statusLine2,HelpScale);
            float top=first.Y,bottom=first.Y+first.Height;
            if(statusLine2.Length>0){top=Math.Min(top,24+second.Y);bottom=Math.Max(bottom,24+second.Y+second.Height);}
            float originY=y+(46-(bottom-top))*.5f-top;
            font.Draw(ui,statusLine1,x+(width-first.Width)*.5f-first.X,originY,TitleArt.Ink,HelpScale);
            font.Draw(ui,statusLine2,x+(width-second.Width)*.5f-second.X,originY+24,TitleArt.Ink,HelpScale);
        }else{
            font.Draw(ui,statusLine1,x,y,TitleArt.Ink,HelpScale);
            font.Draw(ui,statusLine2,x,y+24,TitleArt.Ink,HelpScale);
        }
    }
    private int FitText(string text,float width)
    {
        int low=0,high=text.Length;
        while(low<high){int count=(low+high+1)/2;if(font.Measure(text.Substring(0,count),HelpScale)<=width)low=count;else high=count-1;}
        return low;
    }
    private string Label(int row)
    {
        if(row==DevConfig.Mem1Option)return config.Mem1Label;
        if(row==DevConfig.TexturePreloadOption)return config.TexturePreloadLabel;
        int value=config.Values[row];string toggle=value==0?"Off":"On";
        switch(row){
            case 0:return "Performance display: "+toggle;
            case 2:return "UV island colors: "+toggle;case 3:return "UV island outlines: "+toggle;
            case 11:return "Frame pacing: "+(value==0?"Yield":"Uncapped");
            case 16:return "Rain preview: "+toggle;case 17:return "Rough ocean in rain: "+toggle;
            case 18:return "Season preview: "+(value==0?"Auto":TerrainTiles.SeasonName(value-1));
            case 19:return "Villager attention bubbles: "+toggle;
            case DevConfig.SdkPerformanceIndex:return "SDK performance overlay: "+(config.SdkPerformanceOverlay?"On":"Off");
            case 22:return "Ground mipmaps: "+toggle;
            case 23:return "Ground mip switch: "+RenderDebugOptions.GroundMipDistanceLabel(value);
            case DevConfig.GroundMipBandsIndex:return "Ground mip bands: "+toggle;
            case DevConfig.SnowEnabledIndex:return "Snow: "+toggle;
            case DevConfig.SnowDarknessIndex:return "Snow darkness: "+value+"%";
            case DevConfig.SnowRimStrengthIndex:return "Snow rim strength: "+(value*25)+"%";
            case DevConfig.SnowRimSpreadIndex:return "Snow rim spread: "+(value*25)+"%";
            case DevConfig.ProfilingModeIndex:return "Profiling: "+FrameProfile.Status+" (session)";
            case 24:return "Freeze landscape motion: "+toggle;case 25:return "Recreate terrain meshes: "+toggle;
            default:throw new InvalidOperationException("Unknown debug setting");
        }
    }
#if ANIMALTOWN_ONLINE_PAIRING
    private void RefreshOnlineChannel()
    {
        onlineOrigin=OnlinePairing.StatusOrigin();
        SelectChannel(onlineOrigin);
    }
    private void SelectChannel(string origin)
    {
        onlineOrigin=origin;
        onlineChannel=origin.Length==0?"Unavailable":OnlineServiceChannel.Label(origin);
        buildBadge=OnlineServiceChannel.BuildLabel(onlineChannel,BuildInfo.Version);
        onlineStatus.Select(onlineOrigin);
    }
    private int ActiveChannelChoice=>onlineOrigin==OnlineServiceChannel.ProdOrigin?0:
        onlineOrigin==OnlineServiceChannel.StagingOrigin?1:-1;

    private void ApplyOnlineChannel()
    {
        if(!SaveCards.Enabled){optionsStatus="Select a memory card before switching channels.";return;}
        if(optionChoice<0){optionsStatus="Use Left or Right to choose Prod or Staging.";return;}
        string next=optionChoice==0?OnlineServiceChannel.ProdOrigin:OnlineServiceChannel.StagingOrigin;
        if(next==onlineOrigin){UpdateOptionsStatus();return;}
        try{
            if(next!=originalOrigin&&!OnlineServiceOrigin.CanSwitchChannel()){
                optionsStatus="This town is linked. Use a separate card for the other channel.";return;
            }
        }catch(Exception){
            optionsStatus="Could not check the channel. Check the memory card.";return;
        }
        SelectChannel(next);
        UpdateOptionsStatus();
    }
#endif
    public void Dispose(){
#if ANIMALTOWN_ONLINE_PAIRING
        onlineStatus.Dispose();
#endif
        statusIcons.Dispose();CloseCards();saveIndicator.Dispose();optionsHeading?.Release();background.Dispose();TextureCache.Release(logo);font.Release();ui.Dispose();TextureCache.TrimUnused();
    }
}
