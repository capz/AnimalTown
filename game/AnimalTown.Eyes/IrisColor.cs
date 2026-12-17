using Dolphin.Graphics;

// Keep the iris independent of the outline and lashes. Presets are starting
// colors. Adjusting one never edits the other presets or allocates a texture.
internal sealed class IrisColor
{
    internal static readonly Color32[] Palette = {
        new(52,217,212),  // Lagoon
        new(83,157,255),  // Sky
        new(244,172,36),  // Honey
        new(168,202,56),  // Leaf
        new(199,138,250), // Violet
        new(219,101,141), // Berry
        new(168,97,49),   // Chestnut
        new(89,59,44)     // Espresso
    };

    private int preset;
    private bool latched;
    private float hue,saturation,brightness;
    internal Color32 Color { get; private set; }

    internal IrisColor() => Select(0);

    internal void Select(int index)
    {
        preset=(index+Palette.Length)%Palette.Length;
        Color=Palette[preset];
        float r=Color.R,g=Color.G,b=Color.B;
        float high=Math.Max(r,Math.Max(g,b)),range=high-Math.Min(r,Math.Min(g,b));
        brightness=high/255;
        saturation=high==0?0:range/high;
        // Hue uses six RGB sectors, wrapping from magenta back to red.
        hue=range==0?0:high==r?(g-b)/range:high==g?2+(b-r)/range:4+(r-g)/range;
        if(hue<0)hue+=6;
    }

    internal void Update(float x,float y,bool fine,float seconds)
    {
        // Require a return to center between swatches. Releasing Y while
        // still deflected must not overwrite a custom color.
        if(Math.Abs(x)<.25f)latched=false;
        if(Math.Abs(x)<.25f&&Math.Abs(y)<.25f)return;
        float dt=Math.Min(.1f,seconds);
        if(fine){
            latched=true;
            if(Math.Abs(x)>=.25f)hue+=x*dt*1.5f;
            if(hue>=6)hue-=6;
            if(hue<0)hue+=6;
            if(Math.Abs(y)>=.25f)saturation=Math.Clamp(saturation+y*dt,0f,1f);
        }else if(Math.Abs(x)>Math.Abs(y)){
            if(!latched&&Math.Abs(x)>.55f){
                Select(preset+(x>0?1:-1));
                latched=true;
            }
            return;
        }else{
            brightness=Math.Clamp(brightness+y*dt*.8f,.25f,1f);
        }
        Color=new Color32(Channel(5),Channel(3),Channel(1));
    }

    private byte Channel(float offset)
    {
        float k=hue+offset;
        if(k>=6)k-=6;
        float weight=Math.Clamp(Math.Min(k,4-k),0f,1f);
        return (byte)(255*brightness*(1-saturation*weight)+.5f);
    }
}
