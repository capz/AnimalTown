using AnimalTown;

internal sealed partial class TownGame
{
    private bool PickUpFacingItem()
    {
        if(villagers.Doors.Busy(0))return true;
        if(room!=0)return false;
        int x=(int)state.X,z=(int)state.Z;
        int index=state.Town.FindGround(x+faceX,z+faceZ,0);
        if(index<0)index=state.Town.FindGround(x,z,0);
        if(index<0)return false;
        var item=state.Town.Ground[index];
        if(!state.Pickup(item.X,item.Z)&&state.FreeSlot()<0)Say("Backpack","Make room in your pockets first.");
        return true;
    }

    private void DrawFurniture(Placement p,float lift=0,float support=-1)
    {
        float x=p.Left+p.Width*.5f,z=p.Back+p.Depth*.5f;
        if(screen!="decorate"&&!Visible(x,z,1.8f))return;
        float y=(support<0?Furniture.SupportHeight(state.Town,p):support)+lift;
        if(room!=0&&BuildingWorld.InteriorType(state,room)==BuildingCatalog.StarterTentType){
            // Keep the entire stack together under the curved tent ribs.
            float inset=p.Item==Catalog.Bedroll?.15f:.22f;
            if(p.Left==0)x+=inset;else if(p.Left+p.Width==4)x-=inset;
            if(p.Back==0)z+=inset;else if(p.Back+p.Depth==4)z-=inset;
        }
        furnitureModels.Draw(renderer,worldRoot,p.Item,SurfacePoint(x,z,y),SurfaceRotation(z,-p.Rotation*1.57079633f));
    }
}
