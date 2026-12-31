using System;
using AnimalTown;
using Dolphin.Graphics;

// Own the package and its single reusable draw instance as one residency unit.
internal sealed class RoomModel : IDisposable
{
    internal const int Budget=128*1024;
    private readonly Model model;
    internal readonly ModelInstance Instance;

    internal RoomModel(string name)
    {
        // The file loader fills the native package in bounded reads. Wait at
        // the existing room transition so no partially loaded part is drawn.
        model=Model.LoadAsync(ContentPaths.Asset(name+".dndmodel"),default,Budget).GetAwaiter().GetResult();
        try{Instance=model.CreateInstance(16*1024);}
        catch{model.Dispose();throw;}
    }

    public void Dispose()
    {
        Instance.Dispose();
        model.Dispose();
    }
}
