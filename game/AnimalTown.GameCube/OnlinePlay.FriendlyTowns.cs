#if ANIMALTOWN_ONLINE_PLAY
using System;
using System.IO;

internal sealed partial class OnlinePlay
{
    const string TownsPath="/v1/online/towns";

    static string DisplayTownCode(string code)
    {
        if(code.Length!=8)throw new FormatException("Invalid town code.");
        return code.Substring(0,4)+"-"+code.Substring(4);
    }

    string? ChooseFriendlyTown()
    {
        int page=0;
        bool browsing=false;
        while(true)
        {
            var response=Request("GET",TownsPath+"?page="+page,title:"Friendly towns",detail:"Reading your town’s list…");
            int count=response.Field("count").Int32;
            string code=DisplayTownCode(response.Field("code").Text);
            if(!browsing)
            {
                Ui.Set("Friendly towns",home.Town.Name+"   ·   Town code "+code,
                    "Everyone in your town shares this list. Exchange codes and add each other to visit.",
                    new[]{"Recent towns   "+count+" / 20","Enter town code","Back"},"A: select   B: back");
                int choice=Ui.Choose();
                if(choice<0||choice==2)return null;
                if(choice==1&&!AddFriendlyTown())continue;
                browsing=true;
                continue;
            }

            var towns=response.Field("towns").Children;
            if(towns.Count>3)throw new FormatException("Invalid town list.");
            if(towns.Count==0)
            {
                if(page>0){page--;continue;}
                Message("Recent towns","Enter another town’s public code to save it here.");
                browsing=false;
                continue;
            }
            bool more=response.Field("more").Flag;
            var labels=new string[towns.Count+1];
            var status=new string[towns.Count];
            for(int i=0;i<towns.Count;i++)
            {
                var town=towns[i];
                labels[i]=town.Field("name").Text;
                status[i]=town.Field("unavailable").Flag?"Unavailable":!town.Field("mutual").Flag?"Waiting":
                    town.Field("full").Flag?"Full":town.Field("open").Flag?"Open":"Gate closed";
            }
            labels[towns.Count]=more?"More towns":page>0?"First page":"Back";
            Ui.Set("Recent towns",count+" / 20   ·   Your town code "+code,"",labels,"A: select   B: back");
            Ui.RowDetails(status);
            int selected=Ui.Choose();
            if(selected<0||selected==towns.Count&&!more&&page==0){page=0;browsing=false;continue;}
            if(selected==towns.Count){page=more?page+1:0;continue;}

            var row=towns[selected];
            string id=SocialId(row),name=labels[selected];
            bool open=row.Field("open").Flag;
            string detail=row.Field("unavailable").Flag?"This town is unavailable.":
                !row.Field("mutual").Flag?"Ask them to add "+code+" to their list.":
                row.Field("full").Flag?"This town is full. Try again later.":
                open?"Both towns are friendly. The gate is open.":"Ask them to open their gate.";
            Ui.Set(name,DisplayTownCode(row.Field("code").Text),detail,
                open?new[]{"Visit","Remove","Back"}:new[]{"Back","Remove"},"A: select   B: back");
            int action=Ui.Choose();
            if(action==0&&open)return id;
            if(action!=1)continue;
            Ui.Set("Remove town?",name,"This ends visits between the two towns for everyone who lives here.",
                new[]{"Cancel","Remove"},"A: select   B: back");
            if(Ui.Choose()==1)Request("DELETE",TownsPath+"/"+id,title:"Friendly towns",detail:"Removing town…",saving:true);
        }
    }

    bool AddFriendlyTown()
    {
        string draft="";
        while(true)
        {
            string? code=Ui.EnterTownCode(draft);
            if(code==null)return false;
            draft=code;
            try
            {
                var saved=Request("POST",TownsPath,"{\"code\":"+OnlineApi.Quote(code)+"}",
                    "Friendly towns","Saving town code…",saving:true);
                Message("Town saved",saved.Field("name").Text+" is in Recent towns.");
                return true;
            }
            catch(IOException error)
            {
                if(error.Message=="friendly-towns-full"){
                    Message("List full","Remove a town from Recent towns before adding another.");return false;
                }
                if(error.Message!="invalid-town-code"&&error.Message!="town-unavailable")throw;
                Message("Check the code","Enter another town’s eight-character code from the same service.");
            }
        }
    }
}
#endif
