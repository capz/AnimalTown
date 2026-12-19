namespace Dolphin.Graphics;

// The native loader owns GPU resources on console. This fixture exposes only
// its ownership boundary so delayed, failed and cancelled publications can be
// tested without an emulator or a second copy of the residency algorithm.
internal sealed class Model : IDisposable
{
    internal static string LastPath="";
    internal int PackageBytes=65536;
    internal bool FailInstance,Disposed;
    internal ModelInstance? LastInstance;
    internal static Task<Model> LoadAsync(string path,CancellationToken token=default,int budget=0)
    {LastPath=path;return Task.FromResult(new Model());}
    internal ModelInstance CreateInstance(int budget)
    {
        if(Disposed)throw new ObjectDisposedException(nameof(Model));
        if(FailInstance)throw new OutOfMemoryException("Fixture skin failure");
        return LastInstance=new ModelInstance(this);
    }
    public void Dispose()=>Disposed=true;
}
internal sealed class ModelInstance : IDisposable
{
    internal readonly Model Model;
    internal bool Disposed;
    internal ModelInstance(Model model)=>Model=model;
    public void Dispose()=>Disposed=true;
}
