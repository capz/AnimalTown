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

    private static void Decorate()
    {
        var s=Start();
        bool placed=false;
        for(int z=20;z<Town.Height-13&&!placed;z++)for(int x=4;x<20&&!placed;x++)placed=s.PlaceHouse(x,z,false);
        Require(placed,"Showroom plot");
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

    internal static void Run()
    {
        OrdersAndCoffee();
        PostalRoute();
        Decorate();
        Community();
        Console.WriteLine("Daily orders, cafe service, decorating, mail routes and shared projects passed.");
    }
}
