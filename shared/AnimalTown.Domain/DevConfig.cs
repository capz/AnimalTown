namespace AnimalTown;

// Independent of town saves. Location actions 14/15 are never startup settings.
public sealed class DevConfig
{
    public const int Count=38,SnowEnabledIndex=37,SnowDarknessIndex=34,SnowRimStrengthIndex=35,SnowRimSpreadIndex=36,RetiredFullResolutionAaIndex=30,GroundMipBandsIndex=31,RetiredWarmTerrainPrefetchIndex=32,ProfilingModeIndex=33,SdkPerformanceIndex=21,TreeNoiseStrength=27,TreeNoiseScale=28,RetiredTerrainCacheIndex=29;
    public const int RetiredGroundRingIndex=26,RetiredProductiveWaitsIndex=12,RetiredFrameClearIndex=13,RequiredRuntimeFlags=6;
    public const int SettingCount=Count-19;
    public readonly int[] Values=new int[Count];
    // Migration input only. New debug records never store the player's video
    // preference; UserOptions owns it after the old record has been imported.
    public bool? LegacyEdgeSmoothing {get;private set;}
    public bool SdkPerformanceOverlay {get;private set;}
    public bool TextureFreeTrees {get;set;}
    public bool TextureFreeBuildings {get;set;}
    // Explicit, persisted opt-in while the additional cliff visibility path is experimental.
    public bool EnableCliffVisibility {get;set;}
    // Both debug menus use these IDs outside the 38 historical value slots.
    public const int TexturePreloadOption=56,Mem1Option=57;
    public bool Mem1Enabled {get;set;}=true;
    public string Mem1Label=>Mem1Enabled?"MEM1 optimizations: On":"MEM1 optimizations: Off";
    public int TexturePreloadLevel {get;set;}
    public int TexturePreloadKiB=>TexturePreloadLevel==1?128:TexturePreloadLevel==2?256:TexturePreloadLevel==3?512:0;
    public string TexturePreloadLabel=>TexturePreloadLevel switch {
        1=>"Texture preload: Low (128 KiB)",
        2=>"Texture preload: Medium (256 KiB)",
        3=>"Texture preload: High (512 KiB)",
        _=>"Texture preload: Off"
    };
    private int profilingMode=-1;
    public int ProfilingMode=>profilingMode<0?(Values[0]==0?0:2):profilingMode;
    public void SelectProfilingMode(int mode){if(mode<0||mode>3)throw new ArgumentOutOfRangeException(nameof(mode));profilingMode=mode;}
    public static string ProfilingLabel(int mode)=>mode==0?"Off":mode==1?"Counters":mode==2?"Overlay":"Capture";
    public static bool SessionOnly(int row)=>row==SdkPerformanceIndex||row==ProfilingModeIndex;
    public DevConfig(int runtimeMode=RequiredRuntimeFlags)
    {
        Values[1]=Values[4]=Values[5]=Values[6]=Values[7]=Values[22]=1;
        Values[8]=2;Values[18]=0;Values[20]=100;
        Values[TreeNoiseStrength]=10;Values[TreeNoiseScale]=3;
        Values[SnowDarknessIndex]=RenderDebugOptions.DefaultSnowDarkness;Values[SnowRimStrengthIndex]=RenderDebugOptions.DefaultSnowRimStrength;
        Values[SnowRimSpreadIndex]=RenderDebugOptions.DefaultSnowRimSpread;
        Values[SnowEnabledIndex]=1;
        Values[11]=runtimeMode&1;Values[RetiredProductiveWaitsIndex]=Values[RetiredFrameClearIndex]=1;
    }
    // Retired fields keep their historic value ranges for old cards.
    public static bool IsSetting(int row)=>row>=0&&row<Count&&row!=1&&row!=4&&row!=5&&row!=6&&
        row!=7&&row!=8&&row!=9&&row!=10&&row!=RetiredProductiveWaitsIndex&&row!=RetiredFrameClearIndex&&row!=14&&row!=15&&row!=20&&row!=RetiredGroundRingIndex&&row!=TreeNoiseStrength&&row!=TreeNoiseScale&&row!=RetiredTerrainCacheIndex&&row!=RetiredFullResolutionAaIndex&&row!=RetiredWarmTerrainPrefetchIndex;
    public static bool IsSnowSlider(int row)=>row==SnowDarknessIndex||row==SnowRimStrengthIndex||row==SnowRimSpreadIndex;
    public static bool IsSlider(int row)=>row==23||IsSnowSlider(row);
    public static int Maximum(int row)=>row==SnowDarknessIndex?50:row==SnowRimStrengthIndex||row==SnowRimSpreadIndex?20:row==ProfilingModeIndex?3:row==TreeNoiseStrength?30:row==TreeNoiseScale?15:row==8?2:row==10?5:row==18?4:row==20?200:row==23?RenderDebugOptions.MaximumGroundMipDistance:row==14||row==15?0:1;
    public void Reset(int row){if(IsSlider(row))Values[row]=row==SnowDarknessIndex?RenderDebugOptions.DefaultSnowDarkness:row==SnowRimStrengthIndex?RenderDebugOptions.DefaultSnowRimStrength:row==SnowRimSpreadIndex?RenderDebugOptions.DefaultSnowRimSpread:0;}
    public void Adjust(int row,int direction)
    {
        if(row==TexturePreloadOption){TexturePreloadLevel=(TexturePreloadLevel+(direction<0?3:1))%4;return;}
        if(row==Mem1Option){Mem1Enabled=!Mem1Enabled;return;}
        if(!IsSetting(row))return;
        if(row==SdkPerformanceIndex){SdkPerformanceOverlay=!SdkPerformanceOverlay;return;}
        if(row==ProfilingModeIndex){profilingMode=(ProfilingMode+(direction<0?3:1))%4;return;}
        if(row==0)profilingMode=-1;
        int max=Maximum(row),next=Values[row]+(direction<0?-1:1);
        Values[row]=IsSlider(row)?Math.Max(0,Math.Min(max,next)):(next+max+1)%(max+1);
    }
    public bool SnowEnabled=>Values[SnowEnabledIndex]!=0;
    public int RuntimeMode=>Values[11]|RequiredRuntimeFlags;
    public byte[] Encode()
    {
        // Use the oldest format that can represent the selected modes.
        if(TexturePreloadLevel<0||TexturePreloadLevel>3)throw new InvalidOperationException("Invalid texture preload level");
        int version=!Mem1Enabled?15:TexturePreloadLevel!=0?14:EnableCliffVisibility?13:TextureFreeBuildings?12:TextureFreeTrees?11:10;
        int checksum=version>=13?48:44;
        var data=new byte[checksum+4];data[0]=65;data[1]=84;data[2]=68;data[3]=(byte)version;
        for(int i=0;i<Count;i++){if(SessionOnly(i)||i==RetiredGroundRingIndex||i==RetiredFullResolutionAaIndex)continue;if(Values[i]<0||Values[i]>Maximum(i)||i==20&&Values[i]%5!=0)throw new InvalidOperationException("Invalid dev config");data[4+i]=(byte)Values[i];}
        if(TextureFreeTrees)data[4+Count]=1;
        if(TextureFreeBuildings)data[5+Count]=1;
        if(EnableCliffVisibility)data[6+Count]=1;
        if(TexturePreloadLevel!=0)data[7+Count]=(byte)TexturePreloadLevel;
        if(!Mem1Enabled)data[8+Count]=1; // v15 stores the opt-out. Older cards default to enabled.
        uint hash=Hash(data,checksum);for(int i=0;i<4;i++)data[checksum+i]=(byte)(hash>>(i*8));return data;
    }
    public static DevConfig Decode(byte[] data)
    {
        if(data.Length<4||data[0]!=65||data[1]!=84||data[2]!=68||data[3]<1||data[3]>15)throw new IOException("Invalid dev config");
        int checksum=data[3]==1?32:data[3]<6?36:data[3]<9?40:data[3]<13?44:48,count=data[3]==1?27:data[3]==2?29:data[3]==3?30:data[3]==4?31:data[3]==5?32:data[3]<8?34:data[3]==8?36:data[3]==9?37:Count;
        if(data.Length!=checksum+4)throw new IOException("Invalid dev config length");
        bool hasTreeMode=data[3]>=11,hasBuildingMode=data[3]>=12,hasCliffMode=data[3]>=13;
        if(hasTreeMode&&data[4+Count]>1)throw new IOException("Invalid tree texture mode");
        if(hasBuildingMode&&data[5+Count]>1)throw new IOException("Invalid building texture mode");
        if(hasCliffMode&&data[6+Count]>1)throw new IOException("Invalid cliff visibility mode");
        bool hasPreload=data[3]>=14,hasMem1=data[3]>=15;
        if(hasPreload&&data[7+Count]>3)throw new IOException("Invalid texture preload level");
        if(hasMem1&&data[8+Count]>1)throw new IOException("Invalid MEM1 mode");
        // Versions 11 through 15 each add one byte after the existing values.
        int extensions=data[3]>10?data[3]-10:0;
        for(int i=4+count+extensions;i<checksum;i++)if(data[i]!=0)throw new IOException("Invalid dev config padding");
        uint hash=0;for(int i=0;i<4;i++)hash|=(uint)data[checksum+i]<<(i*8);if(hash!=Hash(data,checksum))throw new IOException("Damaged dev config");
        var config=new DevConfig{TextureFreeTrees=hasTreeMode&&data[4+Count]!=0,TextureFreeBuildings=hasBuildingMode&&data[5+Count]!=0,EnableCliffVisibility=hasCliffMode&&data[6+Count]!=0};for(int i=0;i<count;i++){
            if(data[4+i]>Maximum(i)||i==20&&data[4+i]%5!=0||data[3]>=7&&i==RetiredFullResolutionAaIndex&&data[4+i]!=0)throw new IOException("Invalid dev option");
            if(i==RetiredFullResolutionAaIndex){if(data[3]<7)config.LegacyEdgeSmoothing=data[4+i]!=0;}
            else if(!SessionOnly(i)&&i!=RetiredGroundRingIndex)config.Values[i]=data[4+i];
        }
        if(hasPreload)config.TexturePreloadLevel=data[7+Count];
        if(hasMem1)config.Mem1Enabled=data[8+Count]==0;
        return config;
    }
    private static uint Hash(byte[] data,int count){uint hash=2166136261;for(int i=0;i<count;i++)hash=unchecked((hash^data[i])*16777619);return hash;}
}
