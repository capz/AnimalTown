// Both tables follow VillagerAppearance.Models. The face belongs to the host.
// All dimensions in the style are percentages, independent of host head size.
internal readonly struct Face
{
    // Thousandths of the normalized, front-facing bind pose height.
    internal readonly int X,Y,PatchWidth,PatchHeight,Size,Portrait,Outer;
    internal readonly uint Top,Bottom;

    internal Face(int x,int y,int width,int height,int size,int portrait,uint top,uint bottom,int outer=0)
    {
        X=x; Y=y; PatchWidth=width; PatchHeight=height; Size=size; Portrait=portrait;
        Top=top; Bottom=bottom; Outer=outer;
    }
}

internal readonly struct EyeStyle
{
    internal readonly byte Width,Height,Upper,IrisX,IrisY,Pupil,Shine,Glints,Lid,Lashes,Rest,Swatch;
    internal readonly sbyte Tilt,Inset,Rise,Bend;

    internal EyeStyle(byte width,byte height,byte upper,sbyte tilt,byte irisX,byte irisY,
                      byte pupil,sbyte inset,sbyte rise,byte shine,byte glints,byte lid,
                      byte lashes,byte rest,sbyte bend,byte swatch)
    {
        Width=width; Height=height; Upper=upper; Tilt=tilt; IrisX=irisX; IrisY=irisY;
        Pupil=pupil; Inset=inset; Rise=rise; Shine=shine; Glints=glints; Lid=lid;
        Lashes=lashes; Rest=rest; Bend=bend; Swatch=swatch;
    }
}

internal static class EyeCatalog
{
    internal const int PugOfficer=11;
    // Key order is checked by AnimalTown.EyeStudyChecks. Outer extends the cover over
    // old lash tips without encroaching on the muzzle or the brow.
    internal static readonly Face[] Faces={
        new(105,650, 49,58,48,590,0xF87A00,0xFA8005),      // Fox
        new(105,596, 45,54,46,510,0xF2EFCE,0xF0E7CB,9),   // Bunny
        new( 77,799, 36,40,33,405,0xF0BA2C,0xF5BE2E),      // Giraffe
        new( 98,689, 59,59,53,600,0xC18C5D,0xD3A478),      // Maine coon
        new(121,675, 50,57,47,575,0xDB8B05,0xEAA340),      // Hamster
        new( 97,782, 51,64,54,600,0xF38C2B,0xF48B27),      // Spaniel
        new(127,721, 84,82,75,710,0xFEF6EC,0xFFF3E8,25),  // Penguin
        new(125,729, 84,79,74,710,0xFDF4EB,0xFDF4ED,29),  // White tiger
        new(118,720, 77,75,69,685,0xF8BD6D,0xFABA70,27),  // Lion
        new(133,750, 77,77,70,690,0xF86726,0xFA6926,14),  // Robin
        new(117,713, 79,76,68,660,0x494240,0x4E4242,30),  // Raccoon
        new(142,675, 96,68,58,715,0xFFE4A4,0xF5CA88),      // Pug officer
        new(115,864, 70,61,55,726,0x96A94E,0xB6C962),      // Crocodile
        new(154,836, 43,33,44,792,0xFDD380,0xFFCF7D),      // Capybara
        new(122,729, 53,55,50,630,0x352F2B,0x342F2C),      // Panda
        new(149,739, 64,76,62,685,0xFBBEBB,0xFEB3AF),      // Pig
        new(140,729, 67,71,63,680,0xFBBDC2,0xFDC1C3,17),  // Axolotl
        new(109,678, 57,67,55,640,0xD85921,0xDB662C),      // Jacket fox
        new(118,738, 68,70,61,635,0xF99732,0xF99532),      // Tiger
        new(136,638, 70,76,66,665,0xF9CC8C,0xFBC48A,12),  // Chihuahua
        new(114,756, 71,61,58,625,0x7A767D,0x9B9194),      // Wolf
        new(105,762, 45,52,43,550,0xA84926,0xCD632E)       // Horse
    };

    internal static readonly EyeStyle[] Styles={
        // W   H   top tilt  iris   pupil dx dy shine # lid lashes rest bend color
        new( 72,103,100,  3, 73, 99, 77, 21, 0,  0,0,10,2,100, 27,7), // Fox
        new( 80, 95, 98,  7, 96, 98, 78,  2, 1, 21,2,12,2,100, 26,6), // Bunny
        new( 83,102, 91,  2, 94, 94, 72,  7, 3, 23,1, 8,0,100, 19,7), // Giraffe
        new(100, 91, 81, 16, 68, 96, 65, 16, 6, 16,1,12,0,100, 24,2), // Maine coon
        new( 75, 91, 95, -4,100,100, 84,  0, 0, 21,1, 6,0,100, 25,7), // Hamster
        new( 76,104,100,  5, 76, 94, 62,  9, 2, 23,1,12,2,100, 25,6), // Spaniel
        new( 98, 99,100,  4, 83, 95, 56,  7, 1, 22,2,11,2,100, 24,0), // Penguin
        new(103, 91, 94, 15, 85, 97, 52,  7, 4, 24,2,14,3,100, 23,1), // White tiger
        new( 96, 94, 92,  7, 78, 98, 59, 12, 0, 20,2,10,3,100, 20,2), // Lion
        new( 92, 96,100, -6, 85, 96, 57, 10, 4, 23,2,12,1,100, 19,3), // Robin
        new( 99, 94, 92, 11, 80, 93, 64, 13, 4, 19,2, 9,2,100, 22,4), // Raccoon
        new(112, 84, 12,  3, 66, 87, 72, 11, 6, 15,1,19,0, 85, 12,7), // Pug officer
        new(110, 82, 71, -3, 70, 93, 71, 16, 2, 17,1,11,0,100, 20,6), // Crocodile
        new( 82, 70, 95,  0, 91, 94, 75,  2, 0, 16,1,15,0,  0,-29,7), // Capybara
        new( 86, 91,100,  8, 71, 85, 74, 16, 2, 22,1, 8,0,100, 20,6), // Panda
        new( 82,102,100,-13, 65, 91, 76, 23, 3, 25,1, 6,0,100, 18,7), // Pig
        new( 98, 98, 96,  7, 75, 98, 67, 16, 3, 24,2,13,3,100, 31,5), // Axolotl
        new( 84,101, 96,  8, 65, 94, 58, 18, 3, 26,1, 9,0,100, 23,6), // Jacket fox
        new( 98, 92, 96,  2, 73, 94, 64, 17, 1, 20,1,10,0,100, 19,6), // Tiger
        new( 94, 97, 99,  7, 72, 96, 72, 13, 4, 21,2, 9,2,100, 24,6), // Chihuahua
        new(105, 88, 66, 22, 68, 96, 67, 20, 6, 22,1,13,0,100, 16,6), // Wolf
        new( 73, 96, 94,  5, 74, 91, 70, 19, 3, 19,1,10,0,100, 25,6)  // Horse
    };
}
