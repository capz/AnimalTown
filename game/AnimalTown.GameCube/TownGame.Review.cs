#if ANIMALTOWN_ONLINE_PLAY
using System;
using AnimalTown;
using AnimalTown.Online;
using Dolphin.Graphics;
using Dolphin.Input;
using Dolphin.Timing;

internal readonly struct ReviewOutline
{
    internal readonly int Room, X, Z, Width, Depth, Item, Rotation, GroundKind;
    internal readonly bool PreviousMove;

    internal ReviewOutline(int room, int x, int z, int width, int depth, int item, int rotation, bool previousMove, int groundKind=-1)
    {
        Room = room; X = x; Z = z; Width = width; Depth = depth;
        Item = item; Rotation = rotation; PreviousMove = previousMove; GroundKind=groundKind;
    }
}

internal sealed partial class TownGame
{
    internal const int MaximumReviewOutlines = 9;
    private const int PineChairItem = 10;
    private static readonly Color32 OutlineLight = new Color32(255, 247, 222);
    private static readonly Color32 OutlineShade = new Color32(22, 60, 50);
    private static readonly Vector3[] BoxOutline = {
        new(.08f,0,.08f), new(.92f,0,.08f), new(.92f,0,.92f), new(.08f,0,.92f),
        new(.08f,.7f,.08f), new(.92f,.7f,.08f), new(.92f,.7f,.92f), new(.08f,.7f,.92f)
    };
    private static readonly byte[] BoxEdges = { 0,1,1,2,2,3,3,0, 4,5,5,6,6,7,7,4, 0,4,1,5,2,6,3,7 };
    private static readonly Vector3[] ChairOutline = {
        new(.16f,0,.14f), new(.82f,0,.14f), new(.82f,0,.82f), new(.16f,0,.82f),
        new(.16f,.43f,.14f), new(.82f,.43f,.14f), new(.82f,.43f,.82f), new(.16f,.43f,.82f),
        new(.16f,1.02f,.14f), new(.82f,1.02f,.14f), new(.16f,.82f,.14f), new(.82f,.82f,.14f),
        new(.16f,.64f,.14f), new(.82f,.64f,.14f)
    };
    private static readonly byte[] ChairEdges = { 0,4,1,5,2,6,3,7, 4,5,5,6,6,7,7,4, 4,8,5,9,8,9,10,11,12,13 };
    private static readonly Vector3[] CottageOutline = {
        new(0,0,0), new(1,0,0), new(1,0,1), new(0,0,1),
        new(0,2.1f,0), new(1,2.1f,0), new(1,2.1f,1), new(0,2.1f,1),
        new(.5f,3.2f,0), new(.5f,3.2f,1),
        new(.34f,0,1), new(.34f,1.58f,1), new(.66f,1.58f,1), new(.66f,0,1),
        new(.09f,.89f,1), new(.25f,.89f,1), new(.25f,1.46f,1), new(.09f,1.46f,1),
        new(.75f,.89f,1), new(.91f,.89f,1), new(.91f,1.46f,1), new(.75f,1.46f,1)
    };
    private static readonly byte[] CottageEdges = {
        0,1,1,2,2,3,3,0, 4,5,5,6,6,7,7,4, 0,4,1,5,2,6,3,7,
        4,8,5,8,8,9,6,9,7,9, 10,11,11,12,12,13,
        14,15,15,16,16,17,17,14, 18,19,19,20,20,21,21,18
    };
    private static readonly Vector3[] TreeOutline = {
        new(-.22f,0,0),new(.22f,0,0),new(.22f,1.3f,0),new(.8f,1.38f,0),new(1.02f,2.1f,0),
        new(.72f,2.55f,0),new(.27f,2.63f,0),new(0,3.2f,0),new(-.51f,2.73f,0),new(-1.06f,2.32f,0),
        new(-.99f,1.73f,0),new(-.3f,1.38f,0),new(-.22f,1.3f,0)
    };
    private static readonly Vector3[] PalmOutline = {
        new(-.17f,0,0),new(.17f,0,0),new(.2f,2.42f,0),new(1.65f,1.95f,0),new(.74f,2.82f,0),
        new(.17f,2.6f,0),new(-.41f,2.91f,0),new(-1.69f,2.02f,0),new(-.19f,2.43f,0)
    };
    private static readonly Vector3[] PineOutline = {
        new(-.18f,0,0),new(.18f,0,0),new(.18f,.67f,0),new(1.01f,.67f,0),new(.56f,1.38f,0),
        new(.79f,1.38f,0),new(.42f,1.99f,0),new(.55f,1.99f,0),new(0,3,0),new(-.55f,1.99f,0),
        new(-.42f,1.99f,0),new(-.79f,1.38f,0),new(-.56f,1.38f,0),new(-1.01f,.67f,0),new(-.18f,.67f,0)
    };
    OnlineMenuUi? reviewUi;
    Camera? reviewCamera;
    float reviewX,reviewZ;
    long reviewInputAt;
    ReviewOutline[]? reviewOutlines;
    Vector3[]? reviewOutlinePoints;
    VertexPositionColor[]? reviewOutlineVertices;
    int reviewOutlineCount,reviewOutlineVertexCount;
    internal void BeginReview(OnlineMenuUi ui)
    {
        if(!state.IsOnlineProjection||session.Online!=null)throw new InvalidOperationException("Review requires a read-only public scene.");
        reviewUi=ui;reviewCamera=new Camera(CylinderWorld.CameraFieldOfView,device.Display.AspectRatio*.5f,CylinderWorld.Near,CylinderWorld.Far);
        screen="review";clockFade=default;
    }
    internal bool ReviewSceneFailed=>loadingFailed;
    internal void UpdateReview(GameState scene)
    {ResetReviewPlacement();OnlineTownProjection.Update(state,scene);}

    internal void SetReviewOutlines(ReviewOutline[] outlines)
    {
        reviewOutlineCount = reviewOutlineVertexCount = 0;
        for (int i = 0; i < Math.Min(outlines.Length, MaximumReviewOutlines); i++)
        {
            var outline = outlines[i];
            if (!ValidReviewOutline(outline)) continue;
            reviewOutlines ??= new ReviewOutline[MaximumReviewOutlines];
            reviewOutlines[reviewOutlineCount++] = outline;
        }
        if (reviewOutlineCount == 0) return;
        reviewOutlinePoints ??= new Vector3[CottageOutline.Length];
        reviewOutlineVertices ??= new VertexPositionColor[512];
    }

    private bool ValidReviewOutline(ReviewOutline outline)
    {
        if (!BuildingWorld.ValidSpace(outline.Room) || outline.X < 0 || outline.Z < 0 ||
            outline.Width <= 0 || outline.Depth <= 0 || (uint)outline.Rotation > 3) return false;
        int width = outline.Room == 0 ? Town.Width : BuildingWorld.Size(state, outline.Room);
        int depth = outline.Room == 0 ? Town.Height : width;
        if (outline.X > width - outline.Width || outline.Z > depth - outline.Depth) return false;
        if ((uint)outline.GroundKind<=3) return outline.Room==0&&outline.Width==1&&outline.Depth==1&&Catalog.Valid(outline.Item);
        if (outline.Item == 0) return outline.Room == 0 && outline.Width == 3 && outline.Depth == 3;
        if (!Catalog.Has(outline.Item, ItemFlags.Place)) return false;
        var item = Catalog.Items[outline.Item];
        bool turned = (outline.Rotation & 1) != 0;
        return outline.Width == (turned ? item.Height : item.Width) && outline.Depth == (turned ? item.Width : item.Height);
    }

    private void DrawReviewOutlines()
    {
        for (int i = 0; i < reviewOutlineCount; i++)
        {
            var outline = reviewOutlines![i];
            if (outline.Room != room || !Visible(outline.X + outline.Width * .5f,
                outline.Z + outline.Depth * .5f, Math.Max(outline.Width, outline.Depth))) continue;
            if ((uint)outline.GroundKind<=3) DrawGroundOutline(outline);
            else if (outline.Item == 0) DrawReviewOutline(outline, CottageOutline, CottageEdges, .31f);
            else if (outline.Item == PineChairItem) DrawReviewOutline(outline, ChairOutline, ChairEdges, .16f);
            else DrawReviewOutline(outline, BoxOutline, BoxEdges, .16f);
        }
        DrawAuditOfficer();
        FlushReviewOutlines();
    }

    private void DrawGroundOutline(ReviewOutline outline)
    {
        if(outline.GroundKind<=1||outline.GroundKind==2&&outline.Item==2)
        {
            float height=outline.GroundKind==1?.035f:.26f;
            float x=outline.X+.25f,z=outline.Z+.25f;
            var a=SurfacePoint(x,z,height);var b=SurfacePoint(x+.5f,z,height);
            var c=SurfacePoint(x+.5f,z+.5f,height);var d=SurfacePoint(x,z+.5f,height);
            ReviewLine(a,b,.12f);ReviewLine(b,c,.12f);ReviewLine(c,d,.12f);ReviewLine(d,a,.12f);return;
        }
        var shape=outline.Item==2?PalmOutline:outline.Item==Catalog.PineSapling?PineOutline:TreeOutline;
        float scale=outline.GroundKind==2?.25f:1;
        for(int i=0;i<shape.Length;i++)
        {
            var a=shape[i]*scale;var b=shape[(i+1)%shape.Length]*scale;
            ReviewLine(SurfacePoint(outline.X+a.X,outline.Z,a.Y+.06f),SurfacePoint(outline.X+b.X,outline.Z,b.Y+.06f),.2f);
        }
    }

    private void DrawReviewOutline(ReviewOutline outline, Vector3[] shape, byte[] edges, float dashPitch)
    {
        var points = reviewOutlinePoints!;
        for (int i = 0; i < shape.Length; i++)
        {
            var p = shape[i];
            float x = p.X, z = p.Z;
            switch (outline.Rotation)
            {
                case 1: x = 1 - p.Z; z = p.X; break;
                case 2: x = 1 - p.X; z = 1 - p.Z; break;
                case 3: x = p.Z; z = 1 - p.X; break;
            }
            points[i] = SurfacePoint(outline.X + x * outline.Width, outline.Z + z * outline.Depth, p.Y + .06f);
        }
        for (int edge = 0; edge < edges.Length; edge += 2)
        {
            ReviewLine(points[edges[edge]],points[edges[edge+1]],dashPitch);
        }
    }

    private void ReviewLine(Vector3 from,Vector3 to,float dashPitch)
    {
        var delta=to-from;
        float distance=(float)Math.Sqrt(delta.X*delta.X+delta.Y*delta.Y+delta.Z*delta.Z);
        int steps=Math.Clamp((int)Math.Ceiling(distance/dashPitch),1,32);
        for(int step=0;step<steps;step++)
            AddReviewDash(from+delta*(step/(float)steps),from+delta*((step+.64f)/steps));
    }

    private void AddReviewDash(Vector3 from, Vector3 to)
    {
        var vertices = reviewOutlineVertices!;
        if (reviewOutlineVertexCount == vertices.Length) FlushReviewOutlines();
        var shade = new Vector3(.024f, -.024f, 0);
        vertices[reviewOutlineVertexCount++] = new VertexPositionColor(from + shade, OutlineShade);
        vertices[reviewOutlineVertexCount++] = new VertexPositionColor(to + shade, OutlineShade);
        vertices[reviewOutlineVertexCount++] = new VertexPositionColor(from, OutlineLight);
        vertices[reviewOutlineVertexCount++] = new VertexPositionColor(to, OutlineLight);
    }

    private void FlushReviewOutlines()
    {
        if (reviewOutlineVertexCount == 0) return;
        renderer.DrawPrimitives(reviewOutlineVertices!, 0, reviewOutlineVertexCount, PrimitiveType.Lines, worldRoot);
        reviewOutlineVertexCount = 0;
    }

    internal void FocusReview(int space,float x,float z)
    {
        if(!BuildingWorld.ValidSpace(space))throw new ArgumentOutOfRangeException(nameof(space));
        room=space;reviewX=x;reviewZ=z;state.X=x;state.Z=z;reviewInputAt=Clock.Timestamp;
        hasAuditReviewSpot=false;
        PlaceAuditOfficer();
        state.Town.NotifyObjectsChanged();
    }
    internal void InspectReview(ControllerState pad)
    {
        long now=Clock.Timestamp;float seconds=Math.Min(.1f,(now-reviewInputAt)/1000000f);reviewInputAt=now;
        float x=Math.Abs(pad.Stick.X)>.18f?pad.Stick.X:0,z=Math.Abs(pad.Stick.Y)>.18f?-pad.Stick.Y:0;
        if(room==0)
        {
            float range=reviewUi?.AuditOnLocation==true?1.35f:4;
            state.X=Math.Clamp(state.X+x*seconds*3,Math.Max(.5f,reviewX-range),Math.Min(Town.Width-.5f,reviewX+range));
            state.Z=Math.Clamp(state.Z+z*seconds*3,Math.Max(.5f,reviewZ-range),Math.Min(Town.Height-.5f,reviewZ+range));
        }
        else indoorCamera.Tick(pad.Stick.X,false);
    }
    void BeginReviewViewport()
    {
        int width=reviewUi!.AuditOnLocation?device.Width:device.Width/2;
        device.SetViewport(0,0,width,device.Height);
        device.SetScissor(0,0,width,device.Height);
    }
    void SubmitReviewUi()
    {
        if (reviewUi!.PhotographingPostcard)
        {
            reviewUi.CopyPostcardPicture(device);
            return;
        }
        device.SetViewport(0,0,device.Width,device.Height);
        device.SetScissor(0,0,device.Width,device.Height);
        reviewUi!.SubmitFramePart();
    }
}
#endif
