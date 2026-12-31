using System;
using AnimalTown;
using Dolphin.Graphics;

// Own the package and its single reusable draw instance as one residency unit.
internal sealed class RoomModel : IDisposable
{
    internal const int Budget=512*1024;
    private readonly Model model;
    internal readonly ModelInstance Instance;

    internal RoomModel(string name)
    {
        model=Model.FromPackage(Dolphin.IO.File.ReadAllBytes(ContentPaths.Asset(name+".dndmodel")),Budget);
        try{Instance=model.CreateInstance(16*1024);}
        catch{model.Dispose();throw;}
    }

    public void Dispose()
    {
        Instance.Dispose();
        model.Dispose();
    }
}
