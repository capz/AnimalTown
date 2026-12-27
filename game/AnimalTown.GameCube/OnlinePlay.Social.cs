#if ANIMALTOWN_ONLINE_PLAY
using System;
using System.IO;
using AnimalTown;
using Dolphin.Serialization.Json;

internal sealed partial class OnlinePlay
{
    const string SocialPath="/v1/online/social";

    bool AccountAndService()
    {
        while(true)
        {
            Ui.Set("Account and service","Linked as "+home.Name,"",new[]{"Friends and blocks","Link account","Change service","Permanent town code"},"A: choose   B: back");
            int choice=Ui.Choose();
            if(choice<0)return false;
            if(choice==0)
            {
                try{FriendsAndBlocks();}
                catch(OperationCanceledException){}
                catch(IOException error){Message("Friends and blocks",Describe(error));}
                continue;
            }
            if(choice==3)
            {
                string code=home.Town.TownLinkCode;
                if(code.Length==0){Message("Permanent town code","Sync this town before restoring it.");continue;}
                string display="";
                for(int i=0;i<32;i+=4)display+=(i==0?"":i==16?"\n":" ")+code.Substring(i,4);
                Message("Permanent town code","Keep this private. Save a copy away from your card.\n"+display+"\nSync your town before changing cards.");
                continue;
            }
            if(choice==2&&!ChangeService(api.Origin))continue;
            if(choice==1)session.OnlineCredentials=null;
            DropService();
            return true;
        }
    }

    void FriendsAndBlocks()
    {
        string code=Request("GET",SocialPath+"/code",title:"Friends and blocks",detail:"Reading your friend code…").Field("code").Text;
        if(code.Length!=8)throw new FormatException("Invalid friend code.");
        string details="Your friend code   "+code.Substring(0,4)+"–"+code.Substring(4)+"\nShare it with a friend on the same hosted service.";
        while(true)
        {
            Ui.Set("Friends and blocks","Linked as "+home.Name,details,new[]{"Friends","Add a friend","Blocked players"},"A: choose   B: back");
            int choice=Ui.Choose();
            if(choice<0)return;
            if(choice==1)AddFriend();else SocialList(choice==2);
        }
    }

    void SocialList(bool blocked)
    {
        string key=blocked?"blocks":"friends", title=blocked?"Blocked players":"Friends";
        int page=0;
        while(true)
        {
            var response=Request("GET",SocialPath+"/"+key+"?page="+page,title:title,detail:"Loading players…");
            var rows=response.Field(key);
            if(rows.Kind!=JsonTokenType.StartArray||rows.Children.Count>3)throw new FormatException("Invalid player list.");
            int count=rows.Children.Count;
            if(count==0&&page>0){page--;continue;}
            bool more=response.Field("more").Flag;
            var labels=new string[count+1];var tags=new string[count];
            for(int i=0;i<count;i++)
            {
                var row=rows.Children[i];labels[i]=row.Field("name").Text;
                tags[i]=blocked?"Blocked":row.Field("sent").Flag?(row.Field("received").Flag?"Mutual":"Invitation sent"):"Invitation received";
            }
            labels[count]=more?(blocked?"More blocked players":"More friends"):page>0?"First page":"Back";
            string subtitle=blocked?"Choose a blocked account to unblock":"Manage account friends here. Use Friendly towns for visits.";
            Ui.Set(title,subtitle,count==0?(blocked?"No blocked players.":"No friends yet."):"",labels,blocked?"A: unblock   B: back":"A: choose   B: back");
            Ui.RowDetails(tags);
            int choice=Ui.Choose();
            if(choice<0)return;
            if(choice==count){if(!more&&page==0)return;page=more?page+1:0;continue;}
            var selected=rows.Children[choice];string id=SocialId(selected),name=labels[choice];
            if(blocked)SocialMutation("DELETE","blocks",id);
            else FriendActions(selected,id,name,tags[choice]);
        }
    }

    void FriendActions(OnlineJson row,string id,string name,string status)
    {
        bool sent=row.Field("sent").Flag;
        Ui.Set(name,status,"",new[]{sent?"Remove friend":"Add friend","Block player","Back"},"A: choose   B: back");
        int choice=Ui.Choose();
        if(choice==0)SocialMutation(sent?"DELETE":"PUT","friends",id);
        if(choice!=1)return;
        Ui.Set("Block "+name,"Block this account from visiting your town","Current visits between your towns will end.\nAccepted progress is kept.",
            new[]{"Block "+name,"Cancel"},"A: choose   B: back");
        Ui.SelectRow(1);
        if(Ui.Choose()==0)SocialMutation("PUT","blocks",id);
    }

    void AddFriend()
    {
        string draft="";
        while(true)
        {
            string? code=Ui.EnterFriendCode(draft);
            if(code==null)return;
            draft=code;
            OnlineJson player;
            try{player=Request("POST",SocialPath+"/lookup","{\"code\":"+OnlineApi.Quote(code)+"}","Add a friend","Looking up the friend code…");}
            catch(IOException error)
            {
                if(error.Message!="friend-unavailable"&&error.Message!="invalid-friend-code")throw;
                Message("Add a friend","That friend code is unavailable. Check it and try again.");
                continue;
            }
            string name=player.Field("name").Text,id=SocialId(player);
            Ui.Set(name,"Add this player as a friend?","Use Friendly towns at the helipad for visits.",new[]{"Add friend","Cancel"},"A: choose   B: back");
            if(Ui.Choose()==0)SocialMutation("PUT","friends",id);
            return;
        }
    }

    void SocialMutation(string method,string kind,string id)=>Request(method,SocialPath+"/"+kind+"/"+id,title:"Friends and blocks",detail:"Saving your choice…",saving:true);

    static string SocialId(OnlineJson row)
    {string id=row.Field("id").Text;if(!OnlineCardCredential.Identifier(id))throw new FormatException("Invalid player identity.");return id;}
}
#endif
