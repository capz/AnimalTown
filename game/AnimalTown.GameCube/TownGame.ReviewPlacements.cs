#if ANIMALTOWN_ONLINE_PLAY
using System;
using AnimalTown;
using AnimalTown.Online;

internal sealed partial class TownGame
{
    int reviewHiddenPending=-1,reviewOriginalGroundCount=-1;
    bool[]? reviewDisplaced;
    GroundItem[]? reviewOriginalGround;

    internal void ResetReviewPlacement()
    {
        reviewHiddenPending=-1;
        if(reviewDisplaced!=null)Array.Clear(reviewDisplaced,0,reviewDisplaced.Length);
        if(reviewOriginalGroundCount<0)return;
        var town=state.Town;
        Array.Copy(reviewOriginalGround!,town.Ground,town.Ground.Length);
        town.GroundCount=reviewOriginalGroundCount;
        reviewOriginalGroundCount=-1;
        town.NotifyCastersChanged();town.NotifyObjectsChanged();
    }

    internal void SetReviewPlacement(ReviewOutline pending,bool showPending,bool displaceConflicts)
    {
        ResetReviewPlacement();
        FocusAuditSpot(pending);
        if(showPending&&!displaceConflicts)return;
        int selected=-1;
        // The list reviews the first pending row, and the scene appends rows
        // in that same order after the saved placements. An exact match from
        // the end distinguishes this pending row from local furniture.
        for(int i=state.Town.PlacedCount-1;i>=0;i--)
            if(SameReviewPlacement(state.Town.Placed[i],pending)){selected=i;break;}
        if(selected<0)throw new FormatException("The placement review scene changed.");
        if(!showPending)reviewHiddenPending=selected;
        if(!displaceConflicts)return;
        var town=state.Town;
        reviewDisplaced??=new bool[town.Placed.Length];
        for(int i=0;i<selected;i++)reviewDisplaced[i]=OnlineTownMerge.Overlaps(town.Placed[i],town.Placed[selected]);
        if(pending.Room!=0)return;

        // The chosen outcome also clears ordinary ground items at this spot.
        // Keep a reversible view of this public projection; never mutate the
        // selected card, scene bytes or any of the original ground records.
        int kept=0;
        for(int i=0;i<town.GroundCount;i++)
        {
            var item=town.Ground[i];
            if(item.Kind!=4&&item.X>=pending.X&&item.X<pending.X+pending.Width&&item.Z>=pending.Z&&item.Z<pending.Z+pending.Depth)
            {
                if(reviewOriginalGroundCount<0)CaptureReviewGround(town);
            }
            else town.Ground[kept++]=item;
        }
        if(reviewOriginalGroundCount<0)return;
        town.GroundCount=kept;town.NotifyCastersChanged();town.NotifyObjectsChanged();
    }

    internal void SetReviewGround(ReviewOutline before,bool remove)
    {
        ResetReviewPlacement();
        FocusAuditSpot(before);
        if(!remove)return;
        var town=state.Town;
        int index=town.FindGround(before.X,before.Z,before.GroundKind);
        if(index<0||town.Ground[index].Item!=before.Item)throw new FormatException("The ground review scene changed.");
        CaptureReviewGround(town);
        // The preview borrows the projected records. Keep their contents and
        // just omit the selected record from rendering until the next choice.
        var original=town.Ground[index];int last=--town.GroundCount;
        town.Ground[index]=town.Ground[last];town.Ground[last]=original;
        town.NotifyCastersChanged();town.NotifyObjectsChanged();
    }

    void CaptureReviewGround(Town town)
    {
        reviewOriginalGround??=new GroundItem[town.Ground.Length];
        Array.Copy(town.Ground,reviewOriginalGround,town.Ground.Length);
        reviewOriginalGroundCount=town.GroundCount;
    }

    internal void SetReviewGroundConflict(int x,int z,GroundItem? online,bool showOnline)
    {
        ResetReviewPlacement();
        FocusAuditSpot(new ReviewOutline(0,x,z,1,1,online?.Item??0,0,false,online?.Kind??0));
        if(!showOnline)return;
        var town=state.Town;
        int index=town.FindGround(x,z);
        CaptureReviewGround(town);
        if(online!=null)
        {
            if(index<0){if(town.GroundCount==town.Ground.Length)return;index=town.GroundCount++;}
            town.Ground[index]=online;
        }
        else if(index>=0)
        {
            var old=town.Ground[index];int last=--town.GroundCount;
            town.Ground[index]=town.Ground[last];town.Ground[last]=old;
        }
        town.NotifyCastersChanged();town.NotifyObjectsChanged();
    }

    static bool SameReviewPlacement(Placement placement,ReviewOutline outline)=>
        placement.Item==outline.Item&&placement.Room==outline.Room&&placement.X==outline.X&&
        placement.Z==outline.Z&&placement.Rotation==outline.Rotation;

    bool ShowReviewPlacement(int index)=>index!=reviewHiddenPending&&(reviewDisplaced==null||!reviewDisplaced[index]);
}
#endif
