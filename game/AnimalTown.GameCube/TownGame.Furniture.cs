using AnimalTown;
using Dolphin.Graphics;

internal sealed partial class TownGame
{
    private bool PickUpFacingItem()
    {
        if(slideTicks!=0||villagers.Doors.Busy(0))return true;
        if(Furniture.PickUp(state,faceX,faceZ,out bool full))return true;
        if(full){
            Say("Backpack","Make room in your pockets first.");
            return true;
        }
        if(room!=0)return false;
        int x=(int)state.X,z=(int)state.Z;
        int index=state.Town.FindGround(x+faceX,z+faceZ,0);
        if(index<0)index=state.Town.FindGround(x,z,0);
        if(index<0)return false;
        var item=state.Town.Ground[index];
        if(!state.Pickup(item.X,item.Z)&&state.FreeSlot()<0)Say("Backpack","Make room in your pockets first.");
        return true;
    }

    // Use the shop's stock silhouettes and palette at room scale. Each part
    // turns about the footprint centre before the usual curved-world transform.
    private void FurniturePart(int turn,float cx,float cz,float x,float y,float z,float w,float h,float d,Color32 color)
    {
        if(turn==1)Box(cx-z-d,y,cz+x,d,h,w,color);
        else if(turn==2)Box(cx-x-w,y,cz-z-d,w,h,d,color);
        else if(turn==3)Box(cx+z,y,cz-x-w,d,h,w,color);
        else Box(cx+x,y,cz+z,w,h,d,color);
    }

    private void DrawFurniture(Placement p)
    {
        BuildingWorld.Footprint(p,out int w,out int d);
        float x=p.X+w*.5f,z=p.Z+d*.5f;
        if(slidingFurniture!=null&&(p==slidingFurniture||Furniture.On(p,slidingFurniture))){
            x+=SlideX;z+=SlideZ;
        }
        if(!Visible(x,z,1.8f))return;
        float y=Furniture.SupportHeight(state.Town,p);
        if(Catalog.CampItem(p.Item)){
            campFurnishings.Draw(renderer,worldRoot,p,x,y,z);
            return;
        }
        int r=p.Rotation;
        var wood=new Color32(163,111,65);
        var cream=new Color32(243,219,158);
        var green=new Color32(81,152,119);
        if(p.Item==Furniture.Chair){
            FurniturePart(r,x,z,-.38f,.4f,-.37f,.76f,.11f,.74f,wood);
            FurniturePart(r,x,z,-.38f,.51f,-.37f,.76f,.57f,.1f,wood);
            FurniturePart(r,x,z,-.31f,.52f,-.27f,.62f,.39f,.04f,cream);
            for(int i=0;i<4;i++)FurniturePart(r,x,z,-.34f+(i%2)*.56f,0,-.33f+(i/2)*.54f,.12f,.4f,.12f,wood);
        }else if(p.Item==Furniture.Table||p.Item==Furniture.Stall){
            FurniturePart(r,x,z,-.94f,.65f,-.43f,1.88f,.12f,.86f,wood);
            for(int i=0;i<2;i++)FurniturePart(r,x,z,-.82f+i*1.52f,0,-.33f,.12f,.65f,.66f,wood);
            FurniturePart(r,x,z,-.92f,.65f,.43f,1.84f,.1f,.025f,cream);
            if(p.Item==Furniture.Stall){
                for(int i=0;i<2;i++)FurniturePart(r,x,z,-.82f+i*1.54f,.77f,-.36f,.1f,.88f,.1f,wood);
                FurniturePart(r,x,z,-.97f,1.65f,-.47f,1.94f,.13f,.94f,green);
                for(int i=0;i<4;i++)FurniturePart(r,x,z,-.94f+i*.5f,1.54f,.39f,.36f,.11f,.08f,cream);
            }
        }else{
            FurniturePart(r,x,z,-.22f,y,-.22f,.44f,.07f,.44f,wood);
            if(p.Item==Furniture.Chime){
                FurniturePart(r,x,z,-.045f,y+.07f,-.16f,.09f,.64f,.09f,wood);
                FurniturePart(r,x,z,-.23f,y+.66f,-.16f,.46f,.08f,.32f,green);
                for(int i=0;i<3;i++)FurniturePart(r,x,z,-.17f+i*.14f,y+.35f+i*.05f,.06f,.06f,.31f-i*.05f,.06f,cream);
            }else{
                FurniturePart(r,x,z,-.04f,y+.07f,-.04f,.08f,.46f,.08f,wood);
                FurniturePart(r,x,z,-.26f,y+.53f,-.23f,.52f,.3f,.46f,cream);
                FurniturePart(r,x,z,-.26f,y+.53f,.23f,.52f,.05f,.03f,green);
            }
        }
    }
}
