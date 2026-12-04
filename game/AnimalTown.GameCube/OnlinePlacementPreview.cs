#if ANIMALTOWN_ONLINE_PLAY
using System;
using AnimalTown;
using Dolphin.Serialization.Json;

internal sealed class OnlinePlacementPreview
{
    internal static readonly ReviewOutline[] NoOutlines=new ReviewOutline[0];
    readonly ReviewOutline pending;
    readonly ReviewOutline[] removed,earlier,conflicts,keepGuest;

    internal bool HasConflictingPlacements=>conflicts.Length!=0;

    internal OnlinePlacementPreview(OnlineJson row)
    {
        var placement=new Placement{Room=row.Field("room").Int32,X=row.Field("x").Int32,Z=row.Field("z").Int32,
            Item=row.Field("item").Int32,Rotation=row.Field("rotation").Int32};
        BuildingWorld.Footprint(placement,out int width,out int depth);
        pending=Outline(placement.Room,placement.X,placement.Z,width,depth,placement.Item,placement.Rotation,false);
        removed=new[]{pending};earlier=conflicts=keepGuest=NoOutlines;
        var before=row.Optional("before");
        if(before==null||before.Null)return;
        if(before.Kind!=JsonTokenType.StartArray||before.Children.Count>9)throw new FormatException("Invalid placement history.");
        var prior=new ReviewOutline[before.Children.Count];
        int previousMoves=0;
        for(int i=0;i<prior.Length;i++)
        {
            var value=ReadOutline(before.Children[i]);
            if(value.Item<=0||value.Room!=pending.Room||value.PreviousMove&&value.Item!=pending.Item)
                throw new FormatException("Invalid placement history.");
            if(value.PreviousMove)previousMoves++;
            prior[i]=value;
        }
        if(previousMoves>1)throw new FormatException("Invalid placement history.");
        earlier=new ReviewOutline[previousMoves];conflicts=new ReviewOutline[prior.Length-previousMoves];
        int conflict=0;
        for(int i=0;i<prior.Length;i++)
        {
            if(prior[i].PreviousMove)earlier[0]=prior[i];
            else conflicts[conflict++]=prior[i];
        }
        keepGuest=prior;
    }

    internal void Show(OnlineMenuUi ui,bool showPending,bool displaceConflicts)
    {
        ui.ReviewPlacement(pending,showPending,displaceConflicts);
        ui.ReviewComparison(!showPending?removed:displaceConflicts?keepGuest:earlier);
    }

    internal static ReviewOutline ReadOutline(OnlineJson value)
    {
        return Outline(value.Field("room").Int32,value.Field("x").Int32,value.Field("z").Int32,
            value.Field("width").Int32,value.Field("depth").Int32,value.Optional("item")?.Int32??0,
            value.Optional("rotation")?.Int32??0,value.Optional("previousMove")?.Flag??false);
    }

    static ReviewOutline Outline(int room,int x,int z,int width,int depth,int item,int rotation,bool previousMove)
    {
        if(!BuildingWorld.ValidSpace(room)||x<0||z<0||width<1||depth<1||width>Town.Width||depth>Town.Height||
            x>Town.Width-width||z>Town.Height-depth||item!=0&&!Catalog.Valid(item)||(uint)rotation>3)
            throw new FormatException("Invalid review outline.");
        return new ReviewOutline(room,x,z,width,depth,item,rotation,previousMove);
    }
}
#endif
