#if ANIMALTOWN_ONLINE_PLAY
using System;
using System.IO;
using Dolphin.Serialization.Json;

internal sealed partial class OnlinePlay
{
    const string TownsPath="/v1/online/towns";
    const string TownRequestsPath=TownsPath+"/requests";

    static string DisplayTownCode(string code)
    {
        if(code.Length>=4&&code.Length<=7)return code;
        if(code.Length!=8)throw new FormatException("Invalid town code.");
        return code.Substring(0,4)+"-"+code.Substring(4);
    }

    string? ChooseFriendlyTown(bool allowVisit=true)
    {
        while(true)
        {
            var response=Request("GET",TownsPath+"?page=0",title:"Friendly towns",detail:"Reading your town’s list…");
            string code=DisplayTownCode(response.Field("code").Text);
            Ui.TownMenu("Friendly towns",home.Town.Name+"   ·   Your code "+code,"",
                new[]{"Recent towns","Add by code","Requests","Back"});
            Ui.RowDetails(new[]{response.Field("count").Int32+" / 20","",response.Field("requests").Int32.ToString()});
            int choice=Ui.Choose();
            if(choice<0||choice==3)return null;
            if(choice==1){AddFriendlyTown();continue;}
            string? destination=BrowseFriendlyTowns(choice==2,code,choice==0?response:null,allowVisit);
            if(destination!=null)return destination;
        }
    }

    string? BrowseFriendlyTowns(bool incoming,string code,OnlineJson? firstPage,bool allowVisit)
    {
        int page=0;
        string title=incoming?"Requests":"Recent towns";
        string path=incoming?TownRequestsPath:TownsPath;
        while(true)
        {
            var response=firstPage??Request("GET",path+"?page="+page,title:title,detail:"Reading your town’s list…");
            firstPage=null;
            var list=response.Field("towns");
            var towns=list.Children;
            if(list.Kind!=JsonTokenType.StartArray||towns.Count>3)throw new FormatException("Invalid town list.");
            if(towns.Count==0)
            {
                if(page>0){page--;continue;}
                Message(title,incoming?"No pending friend requests.":"Choose Add by code to send a friend request.");
                return null;
            }
            bool more=response.Field("more").Flag;
            var labels=new string[towns.Count+1];
            var status=new string[towns.Count];
            for(int i=0;i<towns.Count;i++)
            {
                var town=towns[i];
                labels[i]=town.Field("name").Text;
                status[i]=incoming?DisplayTownCode(town.Field("code").Text):
                    town.Field("unavailable").Flag?"Unavailable":!town.Field("mutual").Flag?"Waiting":
                    town.Field("full").Flag?"Full":town.Field("open").Flag?"Open":"Gate closed";
            }
            labels[towns.Count]=more?"More towns":page>0?"First page":"Back";
            string subtitle=(incoming?"":response.Field("count").Int32+" / 20   ·   ")+"Your code "+code;
            Ui.TownMenu(title,subtitle,"",labels);
            Ui.RowDetails(status);
            int selected=Ui.Choose();
            if(selected<0||selected==towns.Count&&!more&&page==0)return null;
            if(selected==towns.Count){page=more?page+1:0;continue;}

            var row=towns[selected];
            string id=SocialId(row),name=labels[selected];
            if(incoming)
            {
                if(AnswerTownRequest(id,name,status[selected])&&towns.Count==1&&!more&&page==0)return null;
                continue;
            }
            bool unavailable=row.Field("unavailable").Flag;
            bool waiting=!unavailable&&!row.Field("mutual").Flag;
            bool open=!unavailable&&!waiting&&row.Field("open").Flag;
            string detail=unavailable?"This town is unavailable.":
                waiting?"Waiting for "+name+" to accept your request.":
                row.Field("full").Flag?"This town is full. Try again later.":
                open&&!allowVisit?"The gate is open. Visit from the helipad.":
                open?"Both towns are friendly. The gate is open.":"Ask them to open their gate.";
            Ui.TownMenu(name,unavailable?"":DisplayTownCode(row.Field("code").Text),detail,
                open&&allowVisit?new[]{"Visit","Remove","Back"}:new[]{"Back",waiting?"Cancel request":"Remove"});
            int action=Ui.Choose();
            if(action==0&&open&&allowVisit)return id;
            if(action!=1)continue;
            Ui.TownMenu(waiting?"Cancel request?":"Remove town?",name,
                waiting?"Withdraw your town’s request to "+name+"?":"This ends visits between the two towns for everyone who lives here.",
                new[]{"Back",waiting?"Cancel request":"Remove"});
            if(Ui.Choose()==1)Request("DELETE",TownsPath+"/"+id,title:"Friendly towns",detail:"Removing town…",saving:true);
        }
    }

    bool AnswerTownRequest(string id,string name,string code)
    {
        Ui.TownMenu("Friend request",name+"   ·   "+code,name+" wants to be friends with "+home.Town.Name+".",
            new[]{"Accept","Decline","Back"});
        int choice=Ui.Choose();
        if(choice<0||choice==2)return false;
        try
        {
            Request("POST",TownRequestsPath+"/"+id+(choice==0?"/accept":"/decline"),"{}",
                "Friend request","Saving your choice…",saving:true);
            if(choice==0)Message("Request accepted",name+" is in Recent towns. Open your gate when you want visitors.");
            else Message("Request declined","You declined the request from "+name+".");
        }
        catch(IOException error)
        {
            if(error.Message=="friendly-towns-full")
            {
                FriendlyTownListFull();
                return false;
            }
            if(error.Message!="request-unavailable"&&error.Message!="town-unavailable")throw;
            Message("Friend request","This request is no longer available.");
        }
        return true;
    }

    void FriendlyTownListFull()=>Message("List full","Remove a town from Recent towns before adding another.");

    void AddFriendlyTown()
    {
        string draft="";
        while(true)
        {
            string? code=Ui.EnterTownCode(draft);
            if(code==null)return;
            draft=code;
            try
            {
                var town=Request("POST",TownsPath+"/lookup","{\"code\":"+OnlineApi.Quote(code)+"}",
                    "Add a friendly town","Looking up the town code…");
                string name=town.Field("name").Text,publicCode=town.Field("code").Text;
                Ui.TownMenu("Send request?",name+"   ·   "+DisplayTownCode(publicCode),
                    "Ask "+name+" to be friends with "+home.Town.Name+"?",
                    new[]{"Send request","Cancel"});
                if(Ui.Choose()!=0)return;
                Request("POST",TownsPath,"{\"code\":"+OnlineApi.Quote(publicCode)+"}",
                    "Friendly towns","Sending request…",saving:true);
                Message("Request sent","You can check the status of your request to "+name+" in Recent towns.");
                return;
            }
            catch(IOException error)
            {
                if(error.Message=="friendly-towns-full"){FriendlyTownListFull();return;}
                if(error.Message=="already-friendly"){Message("Already friends","This town is in Recent towns.");return;}
                if(error.Message=="request-sent"){Message("Already sent","Your town is waiting for a reply. Check Recent towns.");return;}
                if(error.Message=="request-received"){Message("Request received","This town has already asked to be friends. Choose Requests to reply.");return;}
                if(error.Message!="invalid-town-code"&&error.Message!="town-unavailable")throw;
                Message("Check the code","Check the capital letters and make sure both towns use the same service.");
            }
        }
    }
}
#endif
