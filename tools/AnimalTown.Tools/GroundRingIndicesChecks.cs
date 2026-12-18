using AnimalTown;

internal static class GroundRingIndicesChecks
{
    internal static void Run()
    {
        var indices=new GroundRingIndices();
        Check(indices.Rebuild()&&indices.FullCount==0&&indices.BaseCount==0,"initial empty compact ring");
        Check(!indices.Rebuild(),"stationary empty ring");
        int a=GroundRingPlan.Vertex(-1,-1),b=GroundRingPlan.Vertex(0,0),c=GroundRingPlan.Vertex(1,1);
        Check(a==GroundRingPlan.VertexCount-4&&GroundRingPlan.Vertex(GroundRingPlan.Columns-1,GroundRingPlan.Rows-1)==a,"negative wrap");
        indices.SetActive(a,true);indices.SetActive(b,true);indices.SetActive(c,true);
        Check(indices.Rebuild()&&indices.FullCount==18&&indices.BaseCount==18,"active only");
        Check(indices.Indices[0]==b&&indices.Indices[6]==c&&indices.Indices[12]==a,"ordered slots");
        indices.SetCovered(b,true);indices.SetCovered(a,true);
        Check(indices.Rebuild()&&indices.BaseCount==6&&indices.FullCount==18,"base prefix");
        Check(indices.Indices[0]==c&&indices.Indices[6]==b&&indices.Indices[12]==a,"covered partition");
        Check(indices.Indices[1]==c+1&&indices.Indices[2]==c+2&&indices.Indices[3]==c&&indices.Indices[4]==c+2&&indices.Indices[5]==c+3,"canonical winding");
        indices.SetActive(a,true);indices.SetCovered(a,true);
        Check(!indices.Rebuild(),"unchanged membership and proof avoid index upload");
        indices.SetActive(b,false);indices.SetCovered(c,true);
        Check(indices.Rebuild()&&indices.BaseCount==0&&indices.FullCount==12,"all remaining cells covered");
        indices.SetCovered(a,false);indices.SetActive(b,true);
        Check(indices.Rebuild()&&indices.BaseCount==12&&indices.FullCount==18,"coverage loss restores base");
        for(int v=0;v<GroundRingPlan.VertexCount;v+=4){indices.SetActive(v,true);indices.SetCovered(v,false);}
        Check(indices.Rebuild()&&indices.BaseCount==GroundRingPlan.IndexCount&&indices.FullCount==GroundRingPlan.IndexCount,"full capacity");
        Check(indices.Indices[GroundRingPlan.IndexCount-1]==GroundRingPlan.VertexCount-1,"last vertex");
        for(int v=0;v<GroundRingPlan.VertexCount;v+=4)indices.SetActive(v,false);
        Check(indices.Rebuild()&&indices.FullCount==0&&indices.BaseCount==0&&!indices.Rebuild(),"all removed");
        static void Check(bool value,string label){if(!value)throw new InvalidOperationException("Ground ring indices: "+label);}
    }
}
