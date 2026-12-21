using System;
using AnimalTown;
using AnimalTown.Jobs;

internal sealed partial class TownGame
{
    private const int WorkRow=3000,CoffeeMenu=4,NextCup=5;
    private int coffeeDay,coffeeCup;

    private void AddWorkRow(WorkKind kind,string label)
    {
        jobRows[jobRowsCount]=WorkRow+(int)kind;
        jobRowLabels[jobRowsCount++]=label;
    }

    private void AddTownWork(bool npcOnly)
    {
        var service=state.ResidentJobs;
        if(!service.WorkAvailable)return;
        if(npcOnly){
            if(jobNpc>=0&&jobNpc==service.PostalRecipient)AddWorkRow(WorkKind.Post,"Postal route · Deliver letter");
            return;
        }
        var p=service.Progress;
        AddWorkRow(WorkKind.Order,"Daily order · "+(state.Jobs==2?"Done":"Hearth"));
        AddWorkRow(WorkKind.Cafe,"Café shift · "+(p.Cups==3?"Done":p.Cups+" of 3"));
        AddWorkRow(WorkKind.Decorating,"Home decorator · "+(p.Decorated?"Done":state.Town.Residents[service.DesignClient].Name));
        AddWorkRow(WorkKind.Post,"Postal route · "+(p.Route==4?"Done":Math.Max(0,p.Route-1)+" of 2"));
        AddWorkRow(WorkKind.Project,"Town project · "+(p.ProjectPaid?"Done":service.ProjectTotal+" of "+VillagerJobService.ProjectGoal));
    }

    private string WorkDetail(WorkKind kind)
    {
        var service=state.ResidentJobs;
        var p=service.Progress;
        string pay=UiFont.Money(service.WorkPay(kind));
        if(kind==WorkKind.Order)return state.Jobs>=2?"Both orders filled! New orders arrive at 06:00.":
            "Order "+(state.Jobs+1)+" of 2. Bring one "+Catalog.Items[service.OrderItem].Name+" to Hearth's counter. Press A here to trade it for "+pay+".";
        if(kind==WorkKind.Cafe)return p.Cups==3?"You matched "+p.Correct+" of 3 orders. You have finished "+p.CafeShifts+" shifts. Come back after 06:00.":
            "Press A here at Hearth's counter to serve three drinks. Earn "+(service.WorkPay(kind)-200*p.Correct)+" acorns plus 200 per correct order.";
        if(kind==WorkKind.Decorating)return p.Decorated?"Your sample room was a hit! You have finished "+p.Designs+" designs. The next brief arrives at 06:00.":
            "In your main room, put a "+Catalog.Items[service.DecorItem].Name+" beside a different piece of furniture. Press A here for "+pay+".";
        if(kind==WorkKind.Post){
            if(p.Route==4)return "All letters delivered! You have finished "+p.Routes+" routes. Come back after 06:00.";
            if(p.Route==0)return "At town hall, press A here to collect two letters. Return before 06:00 for "+pay+".";
            if(p.Route==3)return "Both delivered! Press A here at town hall before 06:00 for "+pay+".";
            int npc=service.PostalRecipient;
            if(npc<0)return "Your next recipient is away. Check again soon.";
            if(screen=="job-actions")return "Press A to hand over the letter from town hall.";
            return "Take a letter to "+state.Town.Residents[npc].Name+". Choose My errands, then Postal route.";
        }
        if(p.ProjectPaid)return "You helped finish the town project! A new one starts at 06:00.";
        if(service.ProjectTotal==VillagerJobService.ProjectGoal)return p.Contribution>0?
            "Project complete! Press A here at town hall before 06:00 to collect "+pay+".":"Project complete! Help with the next one after 06:00.";
        return (service.BeachDay?"Gather seashells from the beach.":"Plant wildflowers on clear grass.")+
            " You added "+p.Contribution+". Contributors collect "+pay+" at town hall before 06:00.";
    }

    private void ActivateTownWork(WorkKind kind)
    {
        var service=state.ResidentJobs;
        if(!service.WorkAvailable){Say("Errands","Check for work in your home town after the introduction.");return;}
        if(kind==WorkKind.Cafe){
            if(service.Progress.Cups<3&&state.Space==TownShop.Room&&ShopLayout.Near(state,state.X,state.Z)==ShopLayout.Counter)BeginCup();
            else Say("Hearth",WorkDetail(kind));
            return;
        }
        string name=kind==WorkKind.Order?"Hearth":kind==WorkKind.Decorating?state.Town.Residents[service.DesignClient].Name:"Town hall";
        string pay=UiFont.Money(service.WorkPay(kind));
        var result=service.DoWork(kind);
        if(result==WorkResult.Paid){
            string thanks=kind==WorkKind.Order?"That's the order!":kind==WorkKind.Post?"Every letter made it home!":
                kind==WorkKind.Decorating?"I love how those pieces look together!":"Thanks for helping everyone!";
            Say(name,thanks+" You earned "+pay+".");
        }else if(result==WorkResult.WalletFull)Say(name,"Make room in your wallet for "+pay+" and try again.");
        else Say(name,WorkDetail(kind));
    }

    private void DeliverRouteLetter()
    {
        var service=state.ResidentJobs;
        if(!service.DeliverPost(jobNpc)){JobSay("Check your postal route again.");return;}
        int next=service.PostalRecipient;
        JobSay(next>=0?"Thanks for the letter! The next one's for "+state.Town.Residents[next].Name+".":
            service.Progress.Route==3?"Thanks! That's the last one. Head back to town hall for your pay.":"Thanks! Check your route for the next stop.");
    }

    private static string CoffeeLabel(int recipe)=>recipe==0?"Black coffee":recipe==1?"Coffee with milk":"Sweet coffee";
    private void BeginCup()
    {
        var service=state.ResidentJobs;
        coffeeDay=state.Town.Day;coffeeCup=service.Progress.Cups;
        int recipe=service.CoffeeChoice;
        string order=recipe==0?"Just coffee today. No milk, no sugar, please.":
            recipe==1?"Something creamy today, please. No sugar!":"A little sugar would make my day. Hold the milk!";
        Say(state.Town.Residents[service.CafeCustomer].Name,order);
        jobMode=CoffeeMenu;jobChoice=0;
    }

    private void ServeCup()
    {
        var service=state.ResidentJobs;
        int before=state.Wallet;
        var result=service.ServeCoffee(coffeeDay,coffeeCup,jobChoice);
        if(result==WorkResult.WalletFull){Say("Hearth","Make room in your wallet, then come back for the last order.");return;}
        if(result!=WorkResult.Correct&&result!=WorkResult.Incorrect){Say("Hearth","The shift changed. Check today's orders in Errands.");return;}
        var p=service.Progress;
        string review=result==WorkResult.Correct?"Just right!":"That wasn't their order.";
        if(p.Cups==3)Say("Hearth",review+" You matched "+p.Correct+" of 3 orders. Here's "+UiFont.Money(state.Wallet-before)+" for your shift.");
        else{Say("Hearth",review+" Time for the next customer!");jobMode=NextCup;}
    }
}
