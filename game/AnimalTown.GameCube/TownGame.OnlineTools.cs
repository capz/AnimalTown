#if ANIMALTOWN_ONLINE_PLAY
using System;
using AnimalTown;
using AnimalTown.Online;
using Dolphin.Input;

internal sealed partial class TownGame
{
    const string LockedToolNotice = "No resident has unlocked this yet.";

    string OnlineToolLock(int item)
    {
        var visit=session.Online;
        if(visit==null||!Catalog.Has(item,ItemFlags.Tool))return "";
        if(!visit.SupportsTools)return "Tools are unavailable on this service.";
        if(!visit.ToolsKnown)return "Checking town tools…";
        return visit.ToolUnlocked(item)?"":LockedToolNotice;
    }

    void OnlineBackpackInput(OnlinePlayVisit visit,ControllerState pad,int direction)
    {
        if(screen=="menu")
        {
            if(pad.B.WasPressed||pad.X.WasPressed){screen="world";return;}
            int step=direction==MenuNavigation.Down?5:direction==MenuNavigation.Up?-5:
                direction==MenuNavigation.Right?1:direction==MenuNavigation.Left?-1:0;
            selected=(selected+state.Capacity+step)%state.Capacity;
            if(pad.A.WasPressed&&state.Pockets[selected]!=0){slot=selected;selected=rotation=0;screen="item";}
            return;
        }
        if(pad.B.WasPressed||pad.X.WasPressed){selected=slot;screen="menu";return;}
        int count=PocketMenu.Count(state,slot,room);
        selected=Math.Clamp(selected,0,count-1);
        if(direction==MenuNavigation.Up)selected=(selected+count-1)%count;
        if(direction==MenuNavigation.Down)selected=(selected+1)%count;
        if(pad.R.WasPressed&&PocketMenu.HasAction(state,slot,room,PocketAction.Place))rotation=(rotation+1)%4;
        if(!pad.A.WasPressed)return;
        var action=PocketMenu.At(state,slot,room,selected);
        int item=state.Pockets[slot],x=(int)state.X+faceX,z=(int)state.Z+faceZ;
        long revision=visit.State.InventoryRevision;
        switch(action)
        {
            case PocketAction.Quit:selected=slot;screen="menu";return;
            case PocketAction.Read:OnlineToolMessage("Letter","Thank you for being a part of our town!");return;
            case PocketAction.WriteLetter:visit.MailPaper=slot;OpenOnlineRecipients();return;
            case PocketAction.Place:
                Furniture.Ahead(state,item,rotation,faceX,faceZ,out x,out z);
                OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.Place,Revision=revision,B=slot,C=x,D=z,E=rotation,F=room});
                return;
            case PocketAction.Equip:
                if(OnlineToolLock(item).Length==0)
                    OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.EquipTool,Revision=revision,A=slot,B=item});
                else visit.RefreshTools();
                return;
            case PocketAction.Plant:
                if(visit.SupportsTools)OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.Plant,Revision=revision,
                    Entity=new OnlineId((ulong)visit.State.WorldCursor,0),A=slot,B=item,C=x,D=z});
                else OnlineToolMessage("Backpack","Planting is unavailable on this service.");
                return;
            case PocketAction.Eat:
            case PocketAction.Wear:
            case PocketAction.OpenMoneyBag:
                if(visit.SupportsTools)OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.UsePocketItem,Revision=revision,A=slot,B=item,E=(int)action});
                else OnlineToolMessage("Backpack","This action is unavailable on this service.");
                return;
        }
    }

    void TryOnlineTool(OnlinePlayVisit visit)
    {
        if(room!=0||!visit.ToolsKnown)return;
        var town=state.Town;
        int x=(int)state.X+faceX,z=(int)state.Z+faceZ;
        if(!town.Inside(x,z))return;
        int index=town.FindGround(x,z);
        int kind=index<0?-1:town.Ground[index].Kind;
        int item=index<0?0:town.Ground[index].Item;
        int tool=state.Tool;
        bool possible=kind==3||kind==0&&item==17||tool==Catalog.Shovel&&(kind==1||kind==2||kind<0&&town.At(x,z)==(int)Terrain.Grass)||
            kind<0&&(tool==Catalog.FishingRod&&WaterSurface.IsWater(town,x,z)||tool==Catalog.BugNet&&town.At(x,z)==(int)Terrain.Grass);
        if(possible)OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.UseTool,Revision=visit.State.InventoryRevision,
            Entity=new OnlineId((ulong)visit.State.WorldCursor,0),A=visit.EquippedTool,C=x,D=z,E=item,F=kind});
    }

    void OnlineToolReply(OnlinePlayVisit visit,bool ok,string fallback)
    {
        if(!ok)
        {
            string reason=visit.Error switch
            {
                "tool-locked-in-town"=>LockedToolNotice,
                "tool-yield-not-ready"=>"Try another spot or come back later.",
                "tool-target-out-of-reach"=>"Move closer to a clear spot in front of you.",
                "ground-removal-already-requested"=>"This is already waiting for the host to review.",
                "ground-review-full"=>"The host needs to review earlier requests first.",
                "town-save-in-progress"=>"The host is saving. Please try again in a moment.",
                "planting-spot-blocked" or "digging-spot-blocked"=>"Choose an open spot on the grass.",
                "tool-target-unavailable"=>"There is nothing to collect here.",
                _=>fallback
            };
            if(visit.Error=="tool-locked-in-town")visit.RefreshTools();
            OnlineToolMessage("Backpack",reason);return;
        }
        var r=new OnlinePacketReader(visit.Extra,0,visit.ExtraCount);
        var outcome=(OnlineToolOutcome)r.Int();int item=r.Int();r.Int();r.End();
        if(outcome==OnlineToolOutcome.Equipped||outcome==OnlineToolOutcome.Dug||outcome==OnlineToolOutcome.Filled||
            outcome==OnlineToolOutcome.Planted||outcome==OnlineToolOutcome.Used){screen="world";return;}
        if(outcome==OnlineToolOutcome.Collected&&Catalog.Valid(item))
            OnlineToolMessage(Catalog.Items[item].Name,"It's in your pockets. You can take it home.");
        else if(outcome==OnlineToolOutcome.RemovalRequested)
            OnlineToolMessage("Removal requested","It stays here until the host reviews it.");
        else if(outcome==OnlineToolOutcome.SentToKoban)
            OnlineToolMessage("Koban","It will stay in this town's lost and found.");
        else throw new InvalidOperationException("Invalid tool result.");
    }

    void OnlineToolMessage(string title,string detail)
    {Say(title,detail);typeAt=message.Length;}
}
#endif
