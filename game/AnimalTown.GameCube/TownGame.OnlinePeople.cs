#if ANIMALTOWN_ONLINE_PLAY
using System;
using AnimalTown;
using AnimalTown.Online;
using Dolphin.Graphics;
using Dolphin.Input;
using Dolphin.Timing;

internal sealed partial class TownGame
{
    Camera? onlinePeopleCamera;
    readonly string[] peopleRows=new string[4],peopleBadges=new string[4],peopleLines=new string[5],peopleQuotes=new string[2];
    readonly TextPages peopleParagraph=new TextPages(32),peopleQuote=new TextPages(31);
    OnlinePeoplePage peopleDrawPage=OnlinePeoplePage.Closed;
    OnlineId peopleDrawPerson;
    long peopleDrawCursor;
    int peopleDrawSelected=-1,peopleDrawCount=-1,peopleRowCount,peopleLineCount;
    string peopleDrawStatus="",peopleTitle="",peopleSubtitle="",peopleFoot="",peopleNotice="";
    bool peopleDrawWaiting;

    bool OnlinePeopleActive=>screen=="online-people"&&session.Online!=null&&onlinePeopleCamera!=null;

    void OpenOnlinePeople()
    {
        if(!session.Online!.People.OpenPeople(session.Online.State))return;
        peopleDrawPage=OnlinePeoplePage.Closed;
        screen="online-people";RestoreOnlinePeople();
    }

    // The visit owns identities, selection and unconfirmed operations. A new
    // TownGame after reconnect only recreates its presentation and camera.
    void RestoreOnlinePeople()
    {
        var visit=session.Online!;
        if(visit.People.Page==OnlinePeoplePage.Closed)
        {if(screen=="online-people")screen="world";return;}
        if(screen!="world"&&screen!="online-people")return;
        screen="online-people";
        if(onlinePeopleCamera==null)
            onlinePeopleCamera=new Camera(CylinderWorld.CameraFieldOfView,device.Display.AspectRatio*.5f,CylinderWorld.Near,CylinderWorld.Far);
    }

    void RestoreOnlinePeopleViewport()
    {
        device.SetViewport(0,0,device.Width,device.Height);
        device.SetScissor(0,0,device.Width,device.Height);
    }

    int PeopleRowCount(OnlineModerationState model)
    {
        if(model.Page==OnlinePeoplePage.People)return model.PeopleCount+1;
        if(model.Page==OnlinePeoplePage.Person)return model.SelfSelected?1:4;
        if(model.Page==OnlinePeoplePage.Muted)return 3;
        if(model.Page==OnlinePeoplePage.Messages)return model.MessageCount+1;
        return 2;
    }

    void SendPeople(OnlineCommand? command)
    {
        if(command!=null&&session.Online!.Send(command))session.Online.People.Sent();
    }

    void OnlinePeopleInput(ControllerState pad)
    {
        var visit=session.Online!;var model=visit.People;
        if(model.Waiting)return;
        if(pad.B.WasPressed){model.Back();RestoreOnlinePeople();return;}
        int direction=menuNavigation.Read("online-people",(int)model.Page,pad.Stick.X,pad.Stick.Y,(int)pad.PressedButtons,Clock.Timestamp,true);
        if(direction==MenuNavigation.Up)model.MoveSelection(-1,PeopleRowCount(model));
        if(direction==MenuNavigation.Down)model.MoveSelection(1,PeopleRowCount(model));
        if(!pad.A.WasPressed)return;
        int selected=model.Selected;
        if(model.Page==OnlinePeoplePage.People)
        {
            if(selected<model.PeopleCount){model.SelectPerson(selected);return;}
            if(!model.Back())return;
            if(visit.Owner)
            {
                OnlineList(11,"Your gate","The backend and tunnel keep the town running.",4);
                onlineLabels[0]="Review town";onlineLabels[1]="Remove a guest";onlineLabels[2]="Close gate";onlineLabels[3]="Continue playing";
            }
            else RestoreOnlinePeople();
            return;
        }
        if(model.Page==OnlinePeoplePage.Person)
        {
            if(model.SelfSelected||selected==3){model.Back();return;}
            if(selected<2)SendPeople(model.PrepareMute(selected==0));
            else model.OpenMessages(visit.State);
            return;
        }
        if(model.Page==OnlinePeoplePage.Muted)
        {
            if(selected==0)SendPeople(model.PrepareMute(false));
            else if(selected==1)model.OpenMessages(visit.State);
            else model.Back();
            return;
        }
        if(model.Page==OnlinePeoplePage.Messages)
        {if(selected<model.MessageCount)model.SelectMessage(selected);else model.Back();return;}
        if(model.Page==OnlinePeoplePage.Confirm)
        {if(selected==1)SendPeople(model.PrepareReport());else model.Back();return;}
        if(model.Page==OnlinePeoplePage.Reported)
        {if(selected==0)SendPeople(model.PrepareMute(true));else model.Done();}
    }

    void PeopleDetails(string text)
    {
        peopleParagraph.Set(text);peopleLineCount=Math.Min(5,peopleParagraph.Lines);
        for(int i=0;i<peopleLineCount;i++)peopleLines[i]=peopleParagraph.Window(i,1);
    }

    void PreparePeoplePanel(OnlineModerationState model)
    {
        var visit=session.Online!;
        bool waiting=model.Waiting||visit.Recovering;
        if(peopleDrawPage==model.Page&&peopleDrawPerson.Same(model.PersonId)&&peopleDrawCursor==model.SelectedMessage.Cursor&&
            peopleDrawSelected==model.Selected&&peopleDrawCount==model.MessageCount&&peopleDrawStatus==model.Status&&peopleDrawWaiting==waiting)return;
        peopleDrawPage=model.Page;peopleDrawPerson=model.PersonId;peopleDrawCursor=model.SelectedMessage.Cursor;
        peopleDrawSelected=model.Selected;peopleDrawCount=model.MessageCount;peopleDrawStatus=model.Status;peopleDrawWaiting=waiting;
        for(int i=0;i<4;i++){peopleRows[i]="";peopleBadges[i]="";}
        peopleRowCount=PeopleRowCount(model);peopleNotice="";peopleFoot="D-pad / A: choose   B: back";
        if(waiting)peopleNotice=visit.Recovering?"Reconnecting. Your selection stays here.":"Waiting for confirmation…";
        else if(model.Status.Length>0)peopleNotice=model.Status;
        if(model.Page==OnlinePeoplePage.People)
        {
            peopleTitle="People here";peopleSubtitle="Current town · "+model.PeopleCount+" players";
            PeopleDetails("Choose someone to manage chat.");
            for(int i=0;i<model.PeopleCount;i++)
            {
                var id=model.PersonIdAt(i);peopleRows[i]=model.PersonNameAt(i);
                peopleBadges[i]=id.Same(visit.Self)?"You":model.ConfirmedMute(id)==OnlineMuteKnowledge.Muted?"Muted":"";
            }
            peopleRows[model.PeopleCount]=visit.Owner?"Gate / guests":"Back";
        }
        else if(model.Page==OnlinePeoplePage.Person)
        {
            peopleTitle=model.PersonName;peopleSubtitle=model.SelfSelected?"You · view only":"Chat settings";
            PeopleDetails(model.SelfSelected?"This is you. Choose another person to manage their chat.":"Mute hides their chat only for you. Other players still see it.");
            if(model.SelfSelected)peopleRows[0]="Back";
            else{peopleRows[0]="Mute chat";peopleRows[1]="Unmute chat";peopleRows[2]="Report a message";peopleRows[3]="Back";}
            if(!model.SelfSelected&&model.ConfirmedMute(model.PersonId)==OnlineMuteKnowledge.Unmuted&&model.Status.Length==0)
                peopleNotice="Chat shown · confirmed this visit";
        }
        else if(model.Page==OnlinePeoplePage.Muted)
        {
            peopleTitle=model.PersonName;peopleSubtitle="Chat muted · confirmed this visit";
            PeopleDetails("Their messages are hidden for you. You can show future messages again at any time.");
            peopleRows[0]="Unmute chat";peopleRows[1]="Report a received message";peopleRows[2]="Back";
        }
        else if(model.Page==OnlinePeoplePage.Messages)
        {
            peopleTitle="Choose a message";peopleSubtitle=model.PersonName+" · received chat";
            PeopleDetails(model.MessageCount==0?"No received messages are available here.":"Choose the message you want to report.");
            int first=model.Selected<model.MessageCount?model.Selected/2*2:Math.Max(0,(model.MessageCount-1)/2*2);
            for(int i=0;i<2;i++)
            {
                int at=first+i;if(at>=model.MessageCount){peopleQuotes[i]="";continue;}
                peopleQuote.Set(model.MessageAt(at).Text);peopleQuotes[i]=peopleQuote.Window(0,4);
            }
            peopleRows[0]="Back";peopleFoot="Only the selected message is sent.";
        }
        else if(model.Page==OnlinePeoplePage.Confirm)
        {
            peopleTitle="Report message?";peopleSubtitle=model.SelectedMessage.Name+" · selected message";
            PeopleDetails("Send this message for review? Only this message is included.");
            peopleQuote.Set(model.SelectedMessage.Text);peopleQuotes[0]=peopleQuote.Window(0,peopleQuote.Lines);
            peopleRows[0]="Cancel";peopleRows[1]=model.Operation==null?"Send report":"Try again";
        }
        else
        {
            peopleTitle="Report sent";peopleSubtitle=model.SelectedMessage.Name+" · message submitted";
            PeopleDetails("Your selected message was sent for review. You can also mute this player's chat.");
            peopleRows[0]="Mute chat";peopleRows[1]="Done";
        }
    }

    void PeopleText(string text,float x,float y,float scale,float width,Color32 ink)
    {float fitted=Math.Min(scale,width/Math.Max(1,font.Measure(text,1)));font.Draw(ui,text,x,y,ink,fitted);}

    void PeopleQuote(string text,float x,float y,float height,Color32 ink)
    {
        var bounds=font.GlyphBounds(text,1);
        float scale=Math.Min(.64f,Math.Min(260/Math.Max(1,bounds.Width),height/Math.Max(1,bounds.Height)));
        font.Draw(ui,text,x,y,ink,scale);
    }

    void PeopleRow(string text,string badge,int selected,int index,float y)
    {
        Rounded(336,y,288,42,14,index==selected?new Color32(221,231,188):new Color32(236,226,197));
        PeopleText(text,350,y+12,.75f,badge.Length>0?178:260,TitleArt.Ink);
        if(badge.Length>0)PeopleText(badge,542,y+14,.58f,68,TitleArt.Leaf);
    }

    void DrawOnlinePeople(Color32 ink)
    {
        var model=session.Online!.People;PreparePeoplePanel(model);
        ui.FillRectangle(new RectF(320,0,320,480),TitleArt.Ink);
        ui.FillRectangle(new RectF(324,0,316,480),TitleArt.Cream);
        Heading(peopleTitle,340,24,ink,Math.Min(.82f,280/Math.Max(1,headingFont.Measure(peopleTitle,1))));
        PeopleText(peopleSubtitle,340,67,.64f,282,TitleArt.Leaf);
        bool messages=model.Page==OnlinePeoplePage.Messages,confirm=model.Page==OnlinePeoplePage.Confirm;
        int lineLimit=messages||confirm?2:peopleRowCount==4?4:5;
        for(int i=0;i<Math.Min(peopleLineCount,lineLimit);i++)PeopleText(peopleLines[i],340,106+i*23,.7f,280,ink);
        if(messages)
        {
            int first=model.Selected<model.MessageCount?model.Selected/2*2:Math.Max(0,(model.MessageCount-1)/2*2);
            for(int i=0;i<2&&first+i<model.MessageCount;i++)
            {
                int at=first+i;float y=159+i*105;
                Rounded(336,y,288,96,14,at==model.Selected?new Color32(221,231,188):new Color32(236,226,197));
                PeopleQuote(peopleQuotes[i],350,y+9,62,ink);
                PeopleText(at==model.MessageCount-1?"Most recent":"Earlier",350,y+75,.56f,260,TitleArt.Leaf);
            }
            PeopleRow("Back","",model.Selected,model.MessageCount,375);
        }
        else
        {
            if(confirm){Rounded(336,160,288,142,14,new Color32(236,226,197));PeopleQuote(peopleQuotes[0],350,171,120,ink);}
            float start=peopleRowCount==4?244:peopleRowCount==3?292:peopleRowCount==1?349:322;
            for(int i=0;i<peopleRowCount;i++)PeopleRow(peopleRows[i],peopleBadges[i],model.Selected,i,start+i*47);
        }
        if(peopleNotice.Length>0)
            PeopleText(model.Operation!=null&&!model.Waiting?"Not confirmed. A: retry   B: cancel":peopleNotice,340,429,.55f,280,ink);
        PeopleText(peopleFoot,340,452,.58f,280,ink);
        Rounded(12,15,296,32,14,TitleArt.Cream);PeopleText("Current town",24,23,.68f,270,ink);
        Rounded(12,398,296,66,16,TitleArt.Cream);PeopleText("Your visit continues",24,412,.72f,270,ink);
        PeopleText("Movement pauses in this menu",24,439,.6f,270,ink);
    }
}
#endif
