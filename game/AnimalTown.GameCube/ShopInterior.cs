using System;
using AnimalTown;
using Dolphin.Graphics;
using Geometry=HelipadRenderer.Geometry;

// Five batches per active room. Rotating the camera hides the near walls independently.
internal sealed class ShopInterior : IDisposable
{
    private readonly Mesh?[] parts=new Mesh?[5];
    private readonly Material material=new Material{Cull=CullMode.None,Lighting=LightingMode.Unlit};
    private int size;
    private bool upper;
    private static readonly Color32 White=new Color32(255,253,243),Glass=new Color32(166,220,236),
        Ink=new Color32(48,63,79),Honey=new Color32(210,144,76),Oak=new Color32(233,202,155),
        Cherry=new Color32(216,67,53),Blue=new Color32(29,117,209),Mint=new Color32(99,185,161),
        Lemon=new Color32(255,216,103),Walnut=new Color32(127,76,45);
    private static readonly Color32[] Sweets={Cherry,Lemon,Mint,Blue,new Color32(239,145,176),Honey};

    internal void Prepare(GameState state,int room)
    {
        if(!TownShop.IsShop(room)){if(size!=0)Dispose();return;}
        int n=ShopLayout.Size(state);
        if(n==size&&upper==(room==TownShop.Upstairs))return;
        Dispose();size=n;upper=room==TownShop.Upstairs;
        var trim=n==5?Cherry:n==7?Blue:Mint;
        var wood=n==5?Honey:Oak;
        var g=new Geometry();
        // Leave the stair opening clear on the upper floor.
        for(int row=0;row<n*2;row++){
            float z=row*.5f;
            float end=upper&&row>=4&&row<13?7.1f:n;
            var tile=n==5?(row%2==0?Honey:new Color32(228,165,94)):n==7?new Color32(244,239,216):new Color32(242,240,235);
            g.Box(0,-.08f,z,end,.08f,.5f,tile);
            g.Box(0,0,z,end,.002f,.012f,n==5?Walnut:Oak);
            if(end<n)g.Box(8.7f,-.08f,z,.3f,.08f,.5f,tile);
        }
        if(n>5)for(int col=1;col<n;col++)g.Box(col,.002f,0,.012f,.002f,upper&&col==8?2:n,Oak);
        if(!upper){
            g.Box(n/2f-.85f,.005f,n-.91f,1.7f,.01f,.9f,trim);
            g.Box(n/2f-.74f,.016f,n-.82f,1.48f,.006f,.035f,White);
        }
        for(int j=0;j<ShopLayout.Count(state,room);j++){
            int i=ShopLayout.FixtureId(state,room,j);
            ShopLayout.Bounds(state,i,out float x,out float z,out float w,out float d,out float h);
            if(i==ShopLayout.Stair){
                for(int k=0;k<13;k++){
                    float y=(13-k)*.18f-(upper?2.34f:0);
                    g.Box(x,y-.19f,z+k*.35f,w,.19f,.35f,wood);
                    g.Box(x,y-.04f,z+k*.35f+.34f,w,.04f,.02f,White);
                    if(k%2==0)g.Box(x,upper?0:y,.01f+z+k*.35f,.07f,.65f,.07f,Walnut);
                }
                if(upper){
                    g.Box(x,.65f,z,.08f,.08f,d,wood);
                    g.Box(x,0,z+d-.08f,w,.71f,.08f,wood);
                }
                else g.Quad(new Vector3(x,3,z),new Vector3(x,3.09f,z),new Vector3(x,.75f,z+d),new Vector3(x,.66f,z+d),Walnut);
            }
            else if(i==ShopLayout.Counter){
                g.Box(x,0,z,w,h-.07f,d,wood);
                g.Box(x-.03f,h-.07f,z-.03f,w+.06f,.07f,d+.06f,n==5?Walnut:White);
                g.Box(x,.36f,z+d,w,.08f,.015f,trim);
                // Keep the register on the end so the attendant's face is visible.
                g.Box(x+.1f,h,z+.04f,.46f,.19f,.35f,n==5?Cherry:Ink);
                g.Box(x+.15f,h+.19f,z+.14f,.36f,.25f,.09f,Ink);
                g.Box(x+.18f,h+.22f,z+.235f,.3f,.17f,.01f,Glass);
                if(n==7)for(int k=0;k<3;k++){
                    g.Box(x+1.49f,h+.14f*k,z,.48f,.03f,d,White);
                    g.Box(x+1.54f,h+.14f*k+.03f,z+.04f,.38f,.1f,.32f,Honey);
                }
            }
            else if(i==ShopLayout.Cabinet){
                g.Box(x,0,z,w,h,.08f,wood);
                int columns=(int)(w/.29f);
                for(int row=0;row<4;row++){
                    float y=.15f+.4f*row;
                    g.Box(x,y,z,w,.06f,d,wood);
                    for(int col=0;col<columns;col++){
                        float a=x+(col+.5f)*w/columns;
                        var paint=Sweets[(col+2*row)%6];
                        if(n==5&&row>=2){
                            g.Oval(a,y+.2f,z+.31f,.135f,.14f,.13f,paint,8,4);
                            g.Box(a-.09f,y+.32f,z+.22f,.18f,.04f,.18f,White);
                        }else{
                            g.Box(a-.115f,y+.06f,z+.2f,.23f,.23f,.21f,paint);
                            g.Box(a-.08f,y+.13f,z+.415f,.16f,.08f,.01f,White);
                        }
                        if(col%2==0){
                            g.Box(a-.08f,y-.04f,z+d,.16f,.11f,.02f,White);
                            g.Box(a-.05f,y,z+d+.021f,.1f,.015f,.01f,Ink);
                        }
                    }
                }
            }
            else{
                bool resale=i>=12;
                g.Box(x+.04f,0,z+.04f,w-.08f,h-.07f,d-.08f,wood);
                g.Box(x,h-.12f,z,w,.05f,d,trim);
                g.Box(x,h-.07f,z,w,.07f,d,resale||n==9?White:Lemon);
                if(resale)g.Box(x,0,z,.06f,.82f,d,n==5?Walnut:wood);
                else g.Box(x+w*.5f-.11f,h-.18f,z+d,.22f,.14f,.02f,White);
            }
        }
        parts[0]=g.Mesh();
        for(int side=0;side<4;side++){
            g=new Geometry();
            void Strip(float a,float y,float b,float w,float h,float depth,Color32 paint)
            {
                if(side==0)g.Box(a,y,b,w,h,depth,paint);
                else if(side==1)g.Box(n-b-depth,y,a,depth,h,w,paint);
                else if(side==2)g.Box(a,y,n-b-depth,w,h,depth,paint);
                else g.Box(b,y,a,depth,h,w,paint);
            }
            Strip(0,0,-.12f,n,2.7f,.12f,n==5?Oak:White);
            Strip(0,0,0,n,.19f,.05f,wood);
            Strip(0,2.19f,0,n,.38f,.05f,trim);
            Strip(0,2.3f,.05f,n,.08f,.025f,White);
            Strip(0,2.58f,0,n,.13f,.13f,n==5?Walnut:wood);
            if(n==5){
                for(int k=0;k<10;k++){
                    var color=k%2==0?Cherry:White;
                    Strip(k*.5f,2.09f,.08f,.5f,.47f,.09f,color);
                    Strip(k*.5f+.05f,2,.08f,.4f,.1f,.09f,color);
                }
                for(int k=0;k<3;k++)Strip(k*2.42f,0,0,.14f,2.7f,.075f,Walnut);
            }else{
                if(n==9)for(int k=0;k<36;k++)Strip(k*.25f,.2f,0,.09f,1.98f,.025f,Oak);
                for(int k=0;k<n-1;k+=2)Strip(k+.2f,2.55f,.13f,1.55f,.1f,.18f,White);
            }
            if(side==0&&upper||side==1&&n==5){
                Strip(1,.82f,.08f,n-2,1.19f,.04f,Glass);
                Strip(1,1.4f,.12f,n-2,.05f,.04f,White);
                for(int k=1;k<n;k++)Strip(k,.82f,.12f,.05f,1.19f,.04f,White);
            }
            if(side==1&&n==7)for(int k=1;k<6;k++){
                Strip(k,.15f,0,.96f,1.94f,.065f,Blue);
                Strip(k+.06f,.25f,.065f,.84f,1.69f,.04f,Glass);
                for(int r=0;r<4;r++)for(int b=0;b<4;b++)
                    Strip(k+.1f+b*.2f,.36f+r*.4f,.11f,.14f,.23f,.05f,Sweets[(r+k)%6]);
            }
            if(side==2&&!upper){
                Strip(n*.5f-.65f,0,0,1.3f,2.16f,.09f,Walnut);
                Strip(n*.5f-.55f,0,.09f,1.1f,2.04f,.04f,n==5?Honey:Glass);
                Strip(n*.5f+.35f,.85f,.13f,.1f,.24f,.06f,Lemon);
            }
            parts[side+1]=g.Mesh();
        }
    }

    internal void Draw(Renderer renderer,Transform world,InteriorCamera camera)
    {
        for(int i=0;i<parts.Length;i++)
            if(parts[i]!=null&&(i==0||camera.WallVisible(i-1)))renderer.DrawMesh(parts[i]!,material,world);
    }
    public void Dispose()
    {
        for(int i=0;i<parts.Length;i++){parts[i]?.Dispose();parts[i]=null;}
        size=0;
    }
}
