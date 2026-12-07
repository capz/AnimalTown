#if ANIMALTOWN_ONLINE_PLAY
using System;
using AnimalTown;
using AnimalTown.Online;
using Dolphin.Graphics;

internal sealed partial class TownGame
{
    const int PeopleMenu=12,ChatSettings=13,ReportMessages=14,ConfirmReport=15,ReportSent=16;
    readonly TextPages moderationText=new TextPages(29);
    readonly WrappedText moderationStatus=new WrappedText(36);
    string shownModerationDetail="",wrappedModerationDetail="";
    bool restoringModeration;
    OnlineModerationContext Moderation=>session.Online!.Moderation;
    OnlineId[] peopleChoices=>Moderation.People;
    string[] peopleNames=>Moderation.Names;
    OnlineChatMessage[] reportMessages=>Moderation.Messages;
    OnlineId moderationPlayer=>Moderation.Person;
    OnlineChatMessage reportMessage=>Moderation.Message;
    string moderationName=>Moderation.PersonName;
    int playerChoices=>Moderation.PeopleCount;
    int messageChoices=>Moderation.MessageCount;

    void OpenPeople()
    {
        var visit=session.Online!;
        if(!Moderation.CopyPeople(visit.State))return;
        BuildPeople();
    }

    void BuildPeople()
    {
        var visit=session.Online!;
        for(int i=0;i<playerChoices;i++)onlineLabels[i]=peopleNames[i]+(peopleChoices[i].Same(visit.Self)?"  ·  You":visit.IsMuted(peopleChoices[i])?"  ·  Muted":"");
        onlineLabels[playerChoices]=visit.Owner?"Gate / guests":"Back";
        OnlineList(PeopleMenu,"People","Choose someone to manage chat.",playerChoices+1);
        SaveModerationPanel();
    }

    void OpenChatSettings()
    {
        bool muted=session.Online!.IsMuted(moderationPlayer);
        Moderation.SettingsMuted=muted;
        OnlineList(ChatSettings,muted?"Chat muted":"Chat settings",muted?moderationName+"’s chat is hidden for you.":"Mute hides "+moderationName+"’s chat for you. Other players can still see it.",muted?3:4);
        if(muted){onlineLabels[0]="Unmute chat";onlineLabels[1]="Report a message";onlineLabels[2]="Back";}
        else{onlineLabels[0]="Mute chat";onlineLabels[1]="Unmute chat";onlineLabels[2]="Report a message";onlineLabels[3]="Back";}
        SaveModerationPanel();
    }

    void OpenReportMessages()
    {
        if(!Moderation.CopyMessages(session.Online!.State))return;
        BuildReportMessages();
    }

    void BuildReportMessages()
    {
        for(int i=0;i<messageChoices;i++){string text=reportMessages[i].Text;onlineLabels[i]=text.Length>28?text.Substring(0,27)+"…":text;}
        onlineLabels[messageChoices]="Back";
        OnlineList(ReportMessages,moderationName+" · recent chat",messageChoices==0?"There are no received messages to report.":"Only the selected message is sent.",messageChoices+1);
        SaveModerationPanel();
    }

    void BuildReportConfirmation()
    {
        OnlineList(ConfirmReport,"Send this report?","“"+reportMessage.Text+"”",2);
        onlineLabels[0]="Send report";onlineLabels[1]="Cancel";onlineSelected=1;SaveModerationPanel();
    }

    void BuildReportSent()
    {
        OnlineList(ReportSent,"Message submitted","The selected message was sent.",2);
        onlineLabels[0]="Mute chat";onlineLabels[1]="Done";SaveModerationPanel();
    }

    void SaveModerationPanel()
    {
        if(restoringModeration)return;
        if(Moderation.Operation!=null&&onlineMode>=PeopleMenu)
        {
            var operation=Moderation.Operation;
            if(operation.Kind==OnlineCommandKind.Mute)
            {
                if(onlineMode==ChatSettings)onlineSelected=operation.A==0&&!session.Online!.IsMuted(moderationPlayer)?1:0;
                onlineLabels[onlineSelected]=operation.A==1?"Mute chat":"Unmute chat";
            }
            else onlineLabels[onlineSelected]="Send report";
        }
        if(onlineMode>=PeopleMenu)Moderation.RememberPanel(onlineMode,onlineSelected,onlineStatus);
        else Moderation.Close();
    }

    void SendModeration(OnlineCommandKind kind,OnlineId entity,long cursor=0,int mute=0)
    {
        var command=Moderation.Prepare(kind,entity,cursor,mute);
        if(command!=null&&OnlineSend(command)&&!Moderation.Sent())throw new InvalidOperationException("The moderation operation changed before sending.");
        SaveModerationPanel();
    }

    // Called before input and after each network tick. A new renderer rebuilds
    // the existing panel from saved values, never from a reused roster/ring row.
    void RestoreModeration()
    {
        var visit=session.Online!;var context=visit.Moderation;
        if(!context.Active||visit.Recovering||visit.Reviewing)return;
        if(screen!="online-list"||onlineMode!=context.Mode)
        {
            int mode=context.Mode,selected=context.Selected;string status=context.PanelStatus;bool wasMuted=context.SettingsMuted;
            restoringModeration=true;
            try
            {
                if(mode==PeopleMenu)BuildPeople();
                else if(mode==ChatSettings)OpenChatSettings();
                else if(mode==ReportMessages)BuildReportMessages();
                else if(mode==ConfirmReport)BuildReportConfirmation();
                else BuildReportSent();
            }
            finally{restoringModeration=false;}
            if(mode==ChatSettings)selected=OnlineModerationContext.SettingsSelection(wasMuted,context.SettingsMuted,selected);
            onlineSelected=Math.Min(selected,onlineRows-1);onlineStatus=status;SaveModerationPanel();
        }
        if(context.HasResult)
        {
            var kind=context.ResultKind;bool ok=context.ResultStatus>=200&&context.ResultStatus<300;string error=context.ResultError;
            context.ConsumeResult();
            string failure=error=="town-in-review"?"The owner is reviewing the town. Please wait.":"That action could not be confirmed. Check the town and try again.";
            ModerationReply(kind,ok,error,failure);SaveModerationPanel();
        }
    }

    void ChooseModeration(int choice)
    {
        var visit=session.Online!;
        if(Moderation.Operation!=null)
        {
            var retry=Moderation.Operation;
            if(!Moderation.Waiting)SendModeration(retry.Kind,retry.Entity,retry.Revision,retry.A);
            return;
        }
        if(onlineMode==PeopleMenu)
        {
            if(choice==playerChoices)
            {
                if(!visit.Owner){OpenOnlineMenu();return;}
                OnlineList(11,"Your gate","The backend and tunnel keep the town running.",4);
                onlineLabels[0]="Review town";onlineLabels[1]="Remove a guest";onlineLabels[2]="Close gate";onlineLabels[3]="Continue playing";return;
            }
            if(peopleChoices[choice].Same(visit.Self)){onlineStatus="This is your account.";return;}
            if(Moderation.SelectPerson(choice))OpenChatSettings();return;
        }
        if(onlineMode==ChatSettings)
        {
            if(choice==onlineRows-1){OpenPeople();return;}
            if(choice==onlineRows-2){OpenReportMessages();return;}
            SendModeration(OnlineCommandKind.Mute,moderationPlayer,mute:onlineRows==4&&choice==0?1:0);return;
        }
        if(onlineMode==ReportMessages)
        {
            if(choice==messageChoices){OpenChatSettings();return;}
            if(Moderation.SelectMessage(choice))BuildReportConfirmation();return;
        }
        if(onlineMode==ConfirmReport)
        {
            if(choice==1){ModerationBack();return;}
            SendModeration(OnlineCommandKind.Report,reportMessage.Sender,reportMessage.Cursor);return;
        }
        if(onlineMode==ReportSent)
        {
            if(choice==0)SendModeration(OnlineCommandKind.Mute,moderationPlayer,mute:1);
            else OpenPeople();
        }
    }

    void ModerationBack()
    {
        if(!Moderation.Abandon())return;
        if(onlineMode==PeopleMenu)OpenOnlineMenu();
        else if(onlineMode==ReportMessages)OpenChatSettings();
        else if(onlineMode==ConfirmReport)OpenReportMessages();
        else OpenPeople();
        SaveModerationPanel();
    }

    void ModerationReply(OnlineCommandKind kind,bool ok,string error,string failure)
    {
        if(!ok){onlineStatus=error=="chat-evidence-expired"?"This message expired. Choose another received message.":failure;return;}
        if(kind==OnlineCommandKind.Mute){OpenChatSettings();return;}
        BuildReportSent();
    }

    void DrawModeration(Color32 ink)
    {
        Panel(326,24,302,432);
        Heading(onlineTitle,342,48,ink,onlineTitle.Length>23?.72f:.88f);
        if(shownModerationDetail!=onlineDetail)
        {
            shownModerationDetail=onlineDetail;moderationText.Set(onlineDetail);
            wrappedModerationDetail=moderationText.Window(0,moderationText.Lines);
        }
        Text(wrappedModerationDetail,345,105,ink,.88f);
        for(int i=0;i<onlineRows;i++)
        {
            int y=(onlineMode==ConfirmReport?253:211)+i*42;
            if(i==onlineSelected)Rounded(337,y,276,37,13,new Color32(221,231,188));
            string label=onlineLabels[i]??"";
            float width=font.Measure(label,.91f/1.5f);
            Text(label,346,y+8,ink,width>256?.91f*256/width:.91f);
        }
        if(onlineStatus.Length>0)Text(moderationStatus.Get(onlineStatus),345,382,ink,.68f);
        Text("A: choose   B: back",345,425,ink,.85f);
    }
}
#endif
