using System;
using System.IO;
using AnimalTown;
using Dolphin.Graphics;

// Tiny manifest from the very same records appended to both model LODs.
// Onboarding can browse it before any 3D characters are resident.
internal static class VillagerTints
{
    private static byte[] records=new byte[0];
    private static readonly int[] masks=new int[VillagerAppearance.Count];
    internal static bool Enabled {get;private set;}
    internal static void Load()
    {
        records=File.ReadAllBytes(ContentPaths.Asset(TintPalette.FileName));
        Enabled=false;
        for(int i=0;i<masks.Length;i++){
            masks[i]=TintPalette.Mask(records,i*TintPalette.Length);
            if(masks[i]!=1)Enabled=true;
        }
    }
    internal static int AppearanceMask(int appearance)=>masks[appearance]|1;
    internal static int Mask(int species)=>masks[VillagerSpecies.Appearance(species)]|1;
    private static int Offset(int appearance,int slot)=>appearance*TintPalette.Length+4+16*(slot-1);
    internal static uint Color(int appearance,int slot)
    {
        if(TintPalette.Resolve(masks[appearance],slot)==0)return 0;
        return TintPalette.Word(records,Offset(appearance,slot));
    }
    internal static string Label(int species,int slot)
    {
        if(slot==0)return "Original";
        int pos=Offset(VillagerSpecies.Appearance(species),slot)+4;
        int length=0;
        while(length<12&&records[pos+length]!=0)length++;
        var chars=new char[length];
        for(int i=0;i<length;i++)chars[i]=(char)records[pos+i];
        return new string(chars);
    }
    internal static Color32 Swatch(int species,int slot)
    {
        if(slot==0)return new Color32(154,154,148);
        uint c=Color(VillagerSpecies.Appearance(species),slot);
        return new Color32((byte)(c>>24),(byte)(c>>16),(byte)(c>>8));
    }
    internal static Color32 Photo(int species,int slot)
    {
        // Draw2D modulates an existing, flattened residence-card portrait.
        uint c=Color(VillagerSpecies.Appearance(species),slot);
        int a=(byte)c;
        return new Color32((byte)(255-(255-(byte)(c>>24))*a/255),
            (byte)(255-(255-(byte)(c>>16))*a/255),(byte)(255-(255-(byte)(c>>8))*a/255));
    }
}

internal sealed partial class TownGame
{
    private readonly uint[] bodyColors=new uint[OfficerEyeSlot+1];
    private readonly int[] usedTints=new int[VillagerAppearance.Count];
    private void PrepareTints()
    {
        if(!VillagerTints.Enabled)return;
        Array.Clear(usedTints,0,usedTints.Length);
        int player=VillagerSpecies.Appearance(state.Species);
        int own=TintPalette.Resolve(VillagerTints.Mask(state.Species),state.Palette);
        for(int i=0;i<actors.Length;i++){
            if(i>0&&!state.NpcPresent(i-1))continue;
            int appearance=state.ActorAppearance(i);
            int mask=VillagerTints.AppearanceMask(appearance);
            int slot=0;
            if(i==0)slot=appearance==player?own:0;
            else if(mask!=1){
                var id=state.NpcVisitor(i-1)?.Identity??state.Town.Jobs.Npc(i-1);
                slot=TintPalette.Neighbor(mask,id.GetHashCode(),usedTints[appearance],appearance==player?own:0);
            }
            usedTints[appearance]|=1<<slot;
            if(actors[i]!=null)BindTint(i,actors[i]!,appearance,slot);
        }
    }
    private void BindTint(int actor,ModelInstance instance,int appearance,int slot)
    {
        uint rgba=VillagerTints.Color(appearance,slot);
        bodyColors[actor]=NativeModelTextures.SetTint(instance,slot,unchecked((int)rgba))==1?rgba:0;
    }
}
