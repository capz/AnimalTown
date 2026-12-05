#if ANIMALTOWN_ONLINE_PLAY
using System;
using AnimalTown;
using AnimalTown.Online;
using Dolphin.Graphics;

internal sealed partial class TownGame
{
    const int PeopleMenu=12,ChatSettings=13,ReportMessages=14,ConfirmReport=15,ReportSent=16;
    readonly OnlineId[] peopleChoices=new OnlineId[3];
    readonly string[] peopleNames=new string[3];
    readonly OnlineChatMessage[] reportMessages=new OnlineChatMessage[3];
    readonly TextPages moderationText=new TextPages(29);
    readonly WrappedText moderationStatus=new WrappedText(36);
    OnlineId moderationPlayer;
    OnlineChatMessage reportMessage;
    string moderationName="",shownModerationDetail="",wrappedModerationDetail="";
    int playerChoices,messageChoices;

    void OpenPeople()
    {
        var visit=session.Online!;
        playerChoices=0;
        foreach(var human in visit.State.Humans)
        {
            if(!human.Present)continue;
            peopleChoices[playerChoices]=human.Id;
            peopleNames[playerChoices]=human.Name;
            onlineLabels[playerChoices++]=human.Name+(human.Id.Same(visit.Self)?"  ·  You":visit.IsMuted(human.Id)?"  ·  Muted":"");
        }
        onlineLabels[playerChoices]=visit.Owner?"Gate / guests":"Back";
        OnlineList(PeopleMenu,"People","Choose someone to manage chat.",playerChoices+1);
    }

    void OpenChatSettings()
    {
        bool muted=session.Online!.IsMuted(moderationPlayer);
        OnlineList(ChatSettings,muted?"Chat muted":"Chat settings",muted?moderationName+"’s chat is hidden for you.":"Mute hides "+moderationName+"’s chat for you. Other players can still see it.",muted?3:4);
        if(muted){onlineLabels[0]="Unmute chat";onlineLabels[1]="Report a message";onlineLabels[2]="Back";}
        else{onlineLabels[0]="Mute chat";onlineLabels[1]="Unmute chat";onlineLabels[2]="Report a message";onlineLabels[3]="Back";}
    }

    void OpenReportMessages()
    {
        var state=session.Online!.State;
        messageChoices=0;
        for(int i=state.ChatCount-1;i>=0&&messageChoices<reportMessages.Length;i--)
        {
            var message=state.ChatAt(i);
            if(!message.Sender.Same(moderationPlayer))continue;
            reportMessages[messageChoices]=message;
            onlineLabels[messageChoices++]=message.Text.Length>28?message.Text.Substring(0,27)+"…":message.Text;
        }
        onlineLabels[messageChoices]="Back";
        OnlineList(ReportMessages,moderationName+" · recent chat",messageChoices==0?"There are no received messages to report.":"Only the selected message is sent.",messageChoices+1);
    }

    void ChooseModeration(int choice)
    {
        var visit=session.Online!;
        if(onlineMode==PeopleMenu)
        {
            if(choice==playerChoices)
            {
                if(!visit.Owner){OpenOnlineMenu();return;}
                OnlineList(11,"Your gate","The backend and tunnel keep the town running.",4);
                onlineLabels[0]="Review town";onlineLabels[1]="Remove a guest";onlineLabels[2]="Close gate";onlineLabels[3]="Continue playing";return;
            }
            if(peopleChoices[choice].Same(visit.Self)){onlineStatus="This is your account.";return;}
            moderationPlayer=peopleChoices[choice];moderationName=peopleNames[choice];OpenChatSettings();return;
        }
        if(onlineMode==ChatSettings)
        {
            if(choice==onlineRows-1){OpenPeople();return;}
            if(choice==onlineRows-2){OpenReportMessages();return;}
            OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.Mute,Entity=moderationPlayer,A=onlineRows==4&&choice==0?1:0});return;
        }
        if(onlineMode==ReportMessages)
        {
            if(choice==messageChoices){OpenChatSettings();return;}
            reportMessage=reportMessages[choice];
            OnlineList(ConfirmReport,"Send this report?","“"+reportMessage.Text+"”",2);
            onlineLabels[0]="Send report";onlineLabels[1]="Cancel";onlineSelected=1;return;
        }
        if(onlineMode==ConfirmReport)
        {
            if(choice==1){OpenReportMessages();return;}
            OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.Report,Entity=reportMessage.Sender,Revision=reportMessage.Cursor});return;
        }
        if(onlineMode==ReportSent)
        {
            if(choice==0)OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.Mute,Entity=moderationPlayer,A=1});
            else OpenPeople();
        }
    }

    void ModerationBack()
    {
        if(onlineMode==PeopleMenu)OpenOnlineMenu();
        else if(onlineMode==ReportMessages)OpenChatSettings();
        else if(onlineMode==ConfirmReport)OpenReportMessages();
        else OpenPeople();
    }

    void ModerationReply(OnlinePlayVisit visit,bool ok,string failure)
    {
        if(!ok){onlineStatus=visit.Error=="chat-evidence-expired"?"This message expired. Choose another received message.":failure;return;}
        if(onlineMode<PeopleMenu||moderationPlayer.IsEmpty){OnlineNotice(visit.RepliedKind==OnlineCommandKind.Report?"The selected message was sent.":"Your chat setting was saved.");return;}
        if(visit.RepliedKind==OnlineCommandKind.Mute){OpenChatSettings();return;}
        OnlineList(ReportSent,"Message submitted","The selected message was sent.",2);
        onlineLabels[0]="Mute chat";onlineLabels[1]="Done";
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
