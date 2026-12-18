using System;

// One snapshot per frame. Positions and yaw are in the flat, logical XZ
// plane. A camera change or cylinder projection must never change the target.
internal sealed class VillagerGaze
{
    internal const int DefaultDegrees=80,MinimumDegrees=30,MaximumDegrees=90;
    private struct Actor
    {
        internal float X,Z,Yaw;
        internal bool Present;
    }
    private readonly Actor[] actors;
    private float minimumDot;
    internal int Degrees {get;private set;}

    internal VillagerGaze(int capacity)
    {
        actors=new Actor[capacity];
        SetDegrees(DefaultDegrees);
    }

    internal void SetDegrees(int value)
    {
        Degrees=Math.Clamp(value,MinimumDegrees,MaximumDegrees);
        minimumDot=Degrees==90?0:(float)Math.Cos(Degrees*Math.PI/180);
    }

    internal void BeginFrame()=>Array.Clear(actors,0,actors.Length);

    internal void Place(int slot,float x,float z,float yaw)
        =>actors[slot]=new Actor{Present=true,X=x,Z=z,Yaw=yaw};

    // Test the nearest neighbor first. Don't look through a nearby villager
    // at a farther one when the nearest is behind us. Lower slot wins ties.
    internal int Target(int slot,out float horizontal)
    {
        horizontal=0;
        var self=actors[slot];
        if(!self.Present)return -1;
        float nearest=float.MaxValue,dx=0,dz=0;
        int target=-1;
        for(int i=0;i<actors.Length;i++){
            if(i==slot||!actors[i].Present)continue;
            float x=actors[i].X-self.X,z=actors[i].Z-self.Z,distance=x*x+z*z;
            if(distance<=0||distance>=nearest)continue;
            nearest=distance;dx=x;dz=z;target=i;
        }
        if(target<0)return -1;
        float sine=(float)Math.Sin(self.Yaw),cosine=(float)Math.Cos(self.Yaw);
        float distanceToTarget=(float)Math.Sqrt(nearest);
        // Include both boundary rays despite rounding at quarter turns.
        if(dx*sine+dz*cosine < (minimumDot-.000001f)*distanceToTarget)return -1;
        horizontal=Math.Clamp((dx*cosine-dz*sine)/distanceToTarget,-1f,1f);
        return target;
    }

    internal static float Opening(int slot,long timeMs,byte rest,bool attending)
    {
        // The capybara normally rests with its eyes closed. Peek at a target.
        float open=rest==0&&attending?.55f:rest*.01f;
        int blink=(int)((timeMs+slot*1379L)%(4100+slot*73));
        if(blink<3850)return open;
        if(blink<3930)return open*(3930-blink)/80;
        if(blink<3980)return 0;
        return open*Math.Min(1f,(blink-3980)/120f);
    }
}
