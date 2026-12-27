using System;
using AnimalTown;
using Dolphin.Graphics;

internal sealed partial class TownGame
{
    private bool drawingDecor;
    private readonly Placement movedChild=new Placement();
    private const float PreviewLift=.27f;
    private void DrawDecorScene()
    {
        drawingDecor=true;
        float left=decor.MinX*.5f,back=decor.MinZ*.5f;
        float width=(decor.MaxX-decor.MinX)*.5f,depth=(decor.MaxZ-decor.MinZ)*.5f;
        var line=new Color32(231,207,162);
        var minor=new Color32(195,166,126);
        for(int i=decor.MinX;i<=decor.MaxX;i+=decor.Step){
            bool half=(i&1)!=0;
            float size=half?.012f:.024f;
            // Keep the north/south lines close to the curved garden surface.
            float length=room==0?1:depth;
            for(float j=0;j<depth;j+=length)
                Box(i*.5f-size*.5f,.024f,back+j,size,.005f,length,half?minor:line);
        }
        for(int i=decor.MinZ;i<=decor.MaxZ;i+=decor.Step){
            bool half=(i&1)!=0;
            float size=half?.012f:.024f;
            Box(left,.025f,i*.5f-size*.5f,width,.005f,size,half?minor:line);
        }
        Placement? selection=decor.Selected(state);
        float x=selection?.Left??decor.HandLeft,z=selection?.Back??decor.HandBack;
        float w=selection?.Width??decor.Step*.5f,d=selection?.Depth??decor.Step*.5f;
        float y=.065f+(selection==null?0:Furniture.SupportHeight(state.Town,selection));
        if(decor.Carrying){
            if(decor.Source!=null)DecorOutline(decor.Source.Left,decor.Source.Back,decor.Source.Width,decor.Source.Depth,.05f,TitleArt.Cream);
            Box(x,y,z,w,.012f,d,decor.Block(state)==null?new Color32(102,202,143):new Color32(215,92,76));
        }
        DecorOutline(x,z,w,d,y+.02f,decor.Carrying?TitleArt.Cream:DecorGold);
        for(int i=0;i<state.Town.PlacedCount;i++){
            var p=state.Town.Placed[i];
            if(p.Room!=room||p==decor.Source)continue;
            if(decor.Source!=null&&Furniture.On(p,decor.Source)){
                decor.MapChild(p,movedChild);
                DrawFurniture(movedChild,PreviewLift,Furniture.SupportHeight(state.Town,p));
            }else DrawFurniture(p);
        }
        if(decor.Carrying)DrawFurniture(decor.Preview,PreviewLift);
        drawingDecor=false;
    }
    private void DecorOutline(float x,float z,float w,float d,float y,Color32 color)
    {
        const float edge=.048f;
        Box(x,y,z,w,.01f,edge,color);Box(x,y,z+d-edge,w,.01f,edge,color);
        Box(x,y,z,edge,.01f,d,color);Box(x+w-edge,y,z,edge,.01f,d,color);
    }

    private Vector2 DecorPoint(float x,float z,float height)
    {
        var p=(room==0?camera:indoorView).Project(SurfacePoint(x,z,height),new Viewport(0,0,640,480));
        return new Vector2(p.X,p.Y);
    }
    private void DrawRoomLight()
    {
        ui.FillRectangle(new RectF(0,0,640,480),new Color32(10,25,57,155));
        for(int i=0;i<state.Town.PlacedCount;i++){
            var p=state.Town.Placed[i];
            if(p.Room!=room||p==decor.Source||!IsRoomLight(p))continue;
            float height=Furniture.SupportHeight(state.Town,p);
            if(decor.Source!=null&&Furniture.On(p,decor.Source)){
                decor.MapChild(p,movedChild);LightGlow(movedChild,height+PreviewLift);
            }else LightGlow(p,height);
        }
        if(decor.Carrying&&IsRoomLight(decor.Preview))
            LightGlow(decor.Preview,Furniture.SupportHeight(state.Town,decor.Preview)+PreviewLift);
    }
    private static bool IsRoomLight(Placement p)=>p.Item==Furniture.Lamp||p.Item==Catalog.CampLantern;
    private void LightGlow(Placement p,float height)
    {
        var point=DecorPoint(p.Left+.5f,p.Back+.5f,height+.5f);
        float scale=8f/BuildingWorld.Size(state,room);
        for(int i=12;i>0;i--){
            float r=i*6*scale;
            Rounded(point.X-r,point.Y-r,r*2,r*2,r,new Color32(255,202,99,(byte)(5+(12-i)*2)));
        }
    }
}
