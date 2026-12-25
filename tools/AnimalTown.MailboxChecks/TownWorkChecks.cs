using AnimalTown;
using AnimalTown.Jobs;

internal static class TownWorkChecks
{
    private static void Require(bool ok,string message)
    {
        if(!ok)throw new Exception(message);
    }

    private static GameState Start()
    {
        var s=new GameState(7319);
        s.Rollover(20900,2027*12+3);
        s.ResidentJobs.Enable(98765,JobCalendar.At(2027,4,1,12));
        Require(!s.ResidentJobs.WorkAvailable,"Finish opening employment first");
        s.Tutorial=7;
        Require(s.ResidentJobs.WorkAvailable,"Local town work unlocked");
        return s;
    }

    private static GameState Reload(GameState state)
    {
        state.ResidentJobs.EndConversation();
        var copy=SplitSaveCodec.Decode(SplitSaveCodec.Encode(state));
        copy.ResidentJobs.Enable(copy.Town.Jobs.TownId,state.ResidentJobs.Now);
        return copy;
    }

    private static void OrdersAndCoffee()
    {
        var s=Start();
        var service=s.ResidentJobs;
        int original=service.OrderItem;
        Array.Clear(s.Pockets);
        s.Pockets[0]=original;
        Require(service.DoWork(WorkKind.Order)==WorkResult.WrongPlace,"Real counter required");
        s.Space=TownShop.Room;
        ShopLayout.Approach(ShopLayout.Counter,out s.X,out s.Z);
        s.X+=1;
        Require(service.DoWork(WorkKind.Order)==WorkResult.WrongPlace&&
            service.ServeCoffee(s.Town.Day,0,0)==WorkResult.WrongPlace,"Orders and coffee require reaching Hearth");
        s.X=s.Shopkeeper.X;
        s.Wallet=GameState.WalletLimit;
        Require(service.DoWork(WorkKind.Order)==WorkResult.WalletFull&&s.Pockets[0]==original&&s.Jobs==0,"Backpressure preserves the order");
        s.Wallet=0;
        Require(service.DoWork(WorkKind.Order)==WorkResult.Paid&&s.Pockets[0]==0&&s.Wallet==800&&original!=service.OrderItem,"Different second order");
        s.Pockets[0]=service.OrderItem;
        Require(service.DoWork(WorkKind.Order)==WorkResult.Paid&&service.DoWork(WorkKind.Order)==WorkResult.Finished&&s.Wallet==1600,"Daily order cap");
        int day=s.Town.Day;
        Require(service.ServeCoffee(day,0,service.CoffeeChoice)==WorkResult.Correct&&
            service.ServeCoffee(day,0,service.CoffeeChoice)==WorkResult.Unavailable,"Coffee cannot be served twice");
        s=Reload(s);service=s.ResidentJobs;
        Require(s.Shopkeeper.InReach(s),"A customer saved at the counter can resume a shift beside Hearth");
        Require(service.ServeCoffee(day,1,(service.CoffeeChoice+1)%3)==WorkResult.Incorrect,"A missed order reduces the bonus");
        s.Wallet=GameState.WalletLimit;
        Require(service.ServeCoffee(day,2,service.CoffeeChoice)==WorkResult.WalletFull&&service.Progress.Cups==2,"Final cup waits for wallet space");
        s.Wallet=0;
        Require(service.ServeCoffee(day,2,service.CoffeeChoice)==WorkResult.Correct&&s.Wallet==700&&service.Progress.CafeShifts==1,"Two correct orders plus base pay");
        s.Rollover(day+1,s.Town.Month);
        Require(service.Progress.CafeShifts==1&&service.Progress.Cups==0&&s.Jobs==0&&service.OrderItem!=original&&
            service.ServeCoffee(day,0,0)==WorkResult.Unavailable,"Next day keeps experience and rejects old orders");
    }

    private static void CheckCard(GameState s)
    {
        var card=new Blocks(48);
        var disk=new MailStore(card,true);
        new SaveRepository(disk).Save(s);
        var store=new SaveRepository(new SaveReadCache(new MailStore(card)));
        store.SaveFromMenu(s);
        var restored=new SaveRepository(new SaveReadCache(new MailStore(card))).Load()!;
        restored.ResidentJobs.Enable(restored.Town.Jobs.TownId,s.ResidentJobs.Now);
        Require(restored.ResidentJobs.Progress.Route==s.ResidentJobs.Progress.Route,"Card publication preserves work");
        var data=disk.Read("AT-Jobs0");
        var preview=new VisitorRosterReader(data);
        preview.Skip(7+IncrementalSaveCodec.JobHeaderWords);
        int words=preview.Int();
        OfflineJobLedger.ReadNpcVisitGrant(preview,preview.Position+words,out ulong town,out _,out _);
        Require(town==s.Town.Jobs.TownId,"Visitor preview skips the optional work section");
    }

    private static void PostalRoute()
    {
        var s=Start();
        s.Space=25;s.X=2;s.Z=2;
        s.Town.Jobs.MarkReleaseNoteSeen("0.203.0");
        var service=s.ResidentJobs;
        Require(service.DoWork(WorkKind.Post)==WorkResult.Progress,"Start route at town hall");
        CheckCard(s);
        int first=service.PostalRecipient;
        for(int i=0;i<2;i++){
            s=Reload(s);service=s.ResidentJobs;
            int npc=service.PostalRecipient;
            Require(npc>=0&&(i==0?first==npc:first!=npc)&&!service.DeliverPost(npc),"In-person route with distinct recipients");
            var v=s.Town.Residents[npc];
            s.X=v.PosX;s.Z=v.PosZ;s.Space=v.Space;
            Require(service.BeginConversation(npc,out _)&&service.DeliverPost(npc)&&!service.DeliverPost(npc),"One letter per recipient");
            service.EndConversation();
        }
        Require(service.DoWork(WorkKind.Post)==WorkResult.WrongPlace,"Return to the hall");
        s.Space=25;
        Require(service.DoWork(WorkKind.Post)==WorkResult.Paid&&service.DoWork(WorkKind.Post)==WorkResult.Finished&&
            Reload(s).Town.Jobs.HasSeenReleaseNote("0.203.0"),"Postal wages once, with release history intact");
    }

    private static void TentInterior()
    {
        var s=Start();
        for(int z=20;z<Town.Height-13&&!s.HousePlaced;z++)
            for(int x=4;x<20&&!s.HousePlaced;x++)s.PlaceHouse(x,z,false);
        Require(s.HousePlaced,"Tent test plot");
        s.Space=1;s.X=2;s.Z=3.35f;
        s.FurnishStarterTent();s.FurnishStarterTent();
        Require(s.Town.PlacedCount==4&&BuildingWorld.CanStand(s,1,2,2),"One kit with a walkable rug");
        Require(!BuildingWorld.CanStand(s,1,.5f,1.5f),"Bedroll blocks its footprint");
        var demand=new BuildingGraphicsDemand();
        demand.Prepare(s,null,null,0,false,false);
        Require(demand.Parts[BuildingCatalog.StarterTentType]==124,"Tent floor and walls without a cottage door");
        s=Reload(s);
        Require(s.PickupCampItem(3,0,out _)&&s.Find(Catalog.CampLantern)>=0,"Lift lantern before crate");
        Require(s.Place(s.Find(Catalog.CampLantern),3,0,1,1),"Restack lantern");
        Require(s.PickupCampItem(0,2,out _)&&s.Place(s.Find(Catalog.Bedroll),0,0,2,1),"Move bedroll");
        Require(s.PickupCampItem(1,1,out _),"Take rug");
        s=Reload(s);s.FurnishStarterTent();
        Require(s.Town.PlacedCount==3&&s.Find(Catalog.BraidedRug)>=0,"No duplicate after saving");
        Array.Fill(s.Pockets,1);
        Require(!s.PickupCampItem(3,0,out bool full)&&full&&s.Town.PlacedCount==3,"Full pockets leave stack intact");
        s.HouseTier=1;
        demand.Prepare(s,null,null,0,false,false);
        Require(demand.Parts[0]==126&&demand.Parts[BuildingCatalog.StarterTentType]==0,"Expanded home uses cottage room");
    }

    private static void Decorate()
    {
        var s=Start();
        bool placed=false;
        for(int z=20;z<Town.Height-13&&!placed;z++)for(int x=4;x<20&&!placed;x++)placed=s.PlaceHouse(x,z,false);
        Require(placed,"Showroom plot");
        int home=BuildingWorld.PlayerBuilding(s.ActiveProfile);
        Require(s.BuildingTypes[home]==BuildingCatalog.StarterTentType&&
            Reload(s).BuildingTypes[home]==BuildingCatalog.StarterTentType,"First home saves as a tent");
        Require(s.BuildingTypes[1]==0&&BuildingWorld.Size(s,1)==4,"Resident cottages and starter room stay unchanged");
        s.Space=1;s.X=2;s.Z=2;
        var service=s.ResidentJobs;
        s.Pockets[0]=service.DecorItem;s.Pockets[1]=service.DecorItem==10?12:10;
        Require(s.Place(0,0,0,1,1)&&service.DoWork(WorkKind.Decorating)==WorkResult.MissingItem,"A feature piece needs a different neighbour");
        Require(s.Place(1,1,0,0,1)&&service.DoWork(WorkKind.Decorating)==WorkResult.Paid&&
            Reload(s).ResidentJobs.DoWork(WorkKind.Decorating)==WorkResult.Finished,"Adjacent items qualify once and stay in the room");
    }

    private static void Community()
    {
        var s=Start();
        Require(!s.ResidentJobs.BeachDay,"Planting day");
        for(int profile=0;profile<2;profile++){
            s.SelectProfile(profile);s.Tutorial=7;s.EnsureJobIdentities(s.Town.Jobs.TownId);
            Require(s.ResidentJobs.Progress.Contribution==0,"New contributor");
            for(int z=18;z<Town.Height&&s.ResidentJobs.Progress.Contribution<4;z++){
                for(int x=4;x<Town.Width&&s.ResidentJobs.Progress.Contribution<4;x++){
                    s.Pockets[0]=2;
                    s.Use(0,1,x,z);
                }
            }
            Require(s.ResidentJobs.Progress.Contribution==4,"Successful plantings count");
            s=Reload(s);
        }
        for(int profile=0;profile<2;profile++){
            s.SelectProfile(profile);s.Space=25;
            Require(s.ResidentJobs.ProjectTotal==8&&s.ResidentJobs.DoWork(WorkKind.Project)==WorkResult.Paid&&
                s.ResidentJobs.DoWork(WorkKind.Project)==WorkResult.Finished,"Each contributor can collect once");
        }
        s.Rollover(s.Town.Day+1,s.Town.Month);
        Require(s.ResidentJobs.BeachDay&&s.ResidentJobs.ProjectTotal==0,"Project rotation");
        s.Space=0;Array.Clear(s.Pockets);
        for(int i=0;i<s.Town.GroundCount;i++){
            var item=s.Town.Ground[i];
            if(item.Item!=17||!item.IsGenerated)continue;
            int x=item.X,z=item.Z;
            Require(s.Pickup(x,z)&&s.ResidentJobs.ProjectTotal==1,"Beach cleanup");
            Require(s.Use(s.Find(17),0,x,z)&&s.Pickup(x,z)&&s.ResidentJobs.ProjectTotal==1,"Dropped shells cannot farm credit");
            return;
        }
        throw new Exception("No generated shells");
    }

    private static void Shopkeeper()
    {
        var state=new GameState(209){Space=TownShop.Room,X=4,Z=7};
        state.Rollover(100,100);
        Require(BuildingWorld.Segment(state,TownShop.Room,1.5f,1.35f,3.25f,1.35f)&&
            BuildingWorld.CanStand(state,TownShop.Room,4.75f,1.3f),"Guest aisle and previous counter saves remain walkable");
        var duty=state.Shopkeeper;
        ShopLayout.Bounds(ShopLayout.Counter,out float left,out float back,out float width,out float depth,out float height);
        Require(Math.Abs(width-3.5f*3/5)<.0001f&&Math.Abs(height-.9f*2/3)<.0001f&&
            Math.Abs(left+width/2-4.75f)<.0001f&&Math.Abs(back+depth-.8f)<.0001f,"Counter proportions, center and front edge");
        foreach(float side in new[]{left-.4f,left+width+.4f})
            Require(BuildingWorld.CanStand(state,TownShop.Room,side,.8f)&&!BuildingWorld.CanStand(state,TownShop.Room,side,.35f),
                "The space beside the counter is open up to the staff lane");
        Require(!duty.InReach(state)&&!BuildingWorld.CanStand(state,TownShop.Room,duty.X,ShopkeeperDuty.Back),"Service lane stays reserved");
        for(int tick=0;tick<1800;tick++){
            duty.Tick(state);
            Require(duty.X==ShopLayout.CounterCenter&&duty.Yaw==0,"Hearth stays idle at the center when the counter is empty");
        }
        ShopLayout.Approach(ShopLayout.Counter,out state.X,out state.Z);
        foreach(float side in new[]{-.7f,0,.7f}){
            state.X=ShopLayout.CounterCenter+side;
            duty.Tick(state);
            Require(duty.CanTalk(state,MathF.PI)&&BuildingWorld.CanStand(state,state.Space,state.X,state.Z),"Hearth can be approached from either side");
            Require(duty.X==ShopLayout.CounterCenter&&Math.Sign(duty.Yaw)==Math.Sign(side),"Hearth turns toward customers in place");
        }
        state.X=left;
        duty.Tick(state);
        Require(!duty.InReach(state)&&duty.Yaw==0&&ShopLayout.NearStock(state,state.X,state.Z)<0,"The empty end of the counter cannot open a menu");
        state.X=duty.X;
        state.Z=1.85f;
        Require(!duty.CanTalk(state,0)&&duty.CanTalk(state,MathF.PI),"Facing separates displays from conversation");
        state.Space=0;duty.Tick(state);
        Require(!duty.InReach(state)&&duty.X==ShopkeeperDuty.Center,"Leaving the shop resets the attendant");
        int lod=-1;
        for(int i=0;i<4;i++){
            lod=ShopkeeperDuty.SelectLod(0,1.5f+i*1.75f,lod);
            Require(lod==i,"The shop can use each authored level");
        }
        Require(ShopkeeperDuty.SelectLod(0,5.9f,3)==3&&ShopkeeperDuty.SelectLod(0,5.4f,3)==2&&ShopkeeperDuty.SelectLod(0,1,3)==0,"LOD return guard and fast approach");
    }

    private static void RoomCamera()
    {
        var camera=new InteriorCamera();
        foreach(var definition in new[]{BuildingCatalog.Cottage,BuildingCatalog.Koban,BuildingCatalog.Shop}){
            camera.Configure(definition);
            foreach(int size in definition==BuildingCatalog.Cottage?new[]{4,6,8}:new[]{definition.InteriorSize}){
                camera.Reset();
                float center=size*.5f;
                float back=size*definition.CameraBackScale+definition.CameraBackOffset;
                float rise=size*definition.CameraHeightScale+definition.CameraHeightOffset-InteriorCamera.TargetY;
                for(int turn=0;turn<4;turn++){
                    float dx=camera.EyeX(size)-center,dz=camera.EyeZ(size)-center;
                    Require(camera.TargetX(size)==center&&camera.TargetZ(size)==center&&
                            Math.Abs(Math.Sqrt(dx*dx+dz*dz)-back*.9f)<.001f&&
                            Math.Abs(camera.EyeY(size)-InteriorCamera.TargetY-rise*.9f)<.001f,
                            "Each room moves one tenth closer along the original sight line");
                    Require(camera.Sphere(center,1,size-definition.DoorInset,.2f,size),"The doorway stays in view");
                    camera.Tick(1,false);
                    for(int i=0;i<40;i++)camera.Tick(0,false);
                }
            }
        }
    }

    private static void ShopCamera()
    {
        var state=new GameState(209){Space=TownShop.Room,Z=1.3f};
        const float size=8;
        var camera=new InteriorCamera();
        camera.Configure(BuildingCatalog.Shop);
        foreach(bool wide in new[]{true,false}){
            RenderView.SetWidescreen(wide);
            for(int turn=0;turn<4;turn++){
                camera.Tick(1,false);
                for(int i=0;i<40;i++)camera.Tick(0,false);
                float x=camera.EyeX(size),y=camera.EyeY(size),z=camera.EyeZ(size);
                foreach(float side in new[]{-.85f,0,.85f}){
                    state.X=state.Shopkeeper.X+side;
                    camera.TickShopConversation(true);
                    Require(camera.EyeY(size)==y,"Direct browsing leaves the room camera alone");
                    camera.BeginShopConversation(state);
                    float previous=y;
                    for(int i=0;i<15;i++){
                        camera.TickShopConversation(true);
                        float height=camera.EyeY(size);
                        Require(height<previous&&previous-height<.3f,"Conversation eases in without snapping");
                        previous=height;
                        Require(camera.Sphere(state.Shopkeeper.X,1.35f,ShopkeeperDuty.Back,.2f,size),
                            "Hearth stays in the camera frustum throughout the turn");
                    }
                    float dx=camera.EyeX(size)-camera.TargetX(size),dz=camera.EyeZ(size)-camera.TargetZ(size);
                    float back=MathF.Sqrt(dx*dx+dz*dz),drop=previous-InteriorCamera.TargetY;
                    Require(Math.Abs(previous-5.6f)<.001f&&Math.Abs(back-5.6f)<.001f,"Hearth keeps the original close-up after the room zoom");
                    float sx=state.Shopkeeper.X-camera.EyeX(size),sz=ShopkeeperDuty.Back-camera.EyeZ(size);
                    float depth=(-sx*dx-sz*dz+(previous-1.35f)*drop)/MathF.Sqrt(back*back+drop*drop);
                    float screenX=.5f+.5f*(sx*dz-sz*dx)/(back*depth*RenderView.TanX);
                    Require(Math.Abs(screenX-.7f)<.001f&&camera.Sphere(state.Shopkeeper.X,1.35f,ShopkeeperDuty.Back,.2f,size),
                        "Hearth is visible in the right half at every angle and aspect");
                    camera.TickShopConversation(true);
                    Require(camera.EyeY(size)==previous,"Changing submenus keeps the view");
                    for(int i=0;i<15;i++){
                        Require(camera.FramingShopkeeper,"Keep room parts through the return");
                        camera.TickShopConversation(false);
                    }
                    Require(!camera.FramingShopkeeper,"Release the conversation view after the return");
                    Require(camera.EyeX(size)==x&&camera.EyeY(size)==y&&camera.EyeZ(size)==z&&camera.TargetX(size)==4&&camera.TargetZ(size)==4,
                        "Closing restores the exact room view");
                }
            }
        }
        camera.BeginShopConversation(state);
        for(int i=0;i<6;i++)camera.TickShopConversation(true);
        float partial=camera.EyeY(size);
        camera.TickShopConversation(false);
        camera.BeginShopConversation(state);
        camera.TickShopConversation(true);
        Require(camera.EyeY(size)==partial,"A quick reopen reverses smoothly");
        camera.Reset();
        camera.TickShopConversation(true);
        Require(camera.Angle==0&&camera.EyeX(size)==4&&Math.Abs(camera.EyeY(size)-7.63f)<.001f,"Room changes clear the conversation");
    }

    internal static void Run()
    {
        Shopkeeper();
        RoomCamera();
        ShopCamera();
        OrdersAndCoffee();
        PostalRoute();
        TentInterior();
        Decorate();
        Community();
        Console.WriteLine("Daily orders, cafe service, decorating, mail routes and shared projects passed.");
    }
}
