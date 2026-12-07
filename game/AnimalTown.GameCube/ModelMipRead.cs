using System;
using System.Threading;
using System.Threading.Tasks;
using Scheduler = Dolphin.Threading.Tasks.Scheduler;

// Same cooperative file executor as SDK async file reads, with one exact-size
// buffer instead of a growing MemoryStream and final duplicate array.
internal sealed class ModelMipRead
{
    internal const int MaximumBytes=128*128*5+32;
    private readonly string path;
    private readonly int length;
    private readonly CancellationToken token;
    private readonly Action advance;
    private readonly TaskCompletionSource<byte[]> completion=new TaskCompletionSource<byte[]>();
    private Dolphin.IO.FileStream? stream;
    private byte[]? bytes;
    private int position;
    private ModelMipRead(string path,int length,CancellationToken token)
    {this.path=path;this.length=length;this.token=token;advance=Step;}
    internal static Task<byte[]> ReadAsync(string path,int length,CancellationToken token)
    {
        if(length<32||length>MaximumBytes)throw new ArgumentOutOfRangeException("length");
        var work=new ModelMipRead(path,length,token);Scheduler.Post(work.advance);return work.completion.Task;
    }
    private void Step()
    {
        try{
            token.ThrowIfCancellationRequested();
            if(stream==null){
                stream=Dolphin.IO.File.OpenRead(path);
                if(stream.Length!=length)throw new InvalidOperationException("Fine texture length differs from its admitted bound");
                bytes=new byte[length];
            }
            int count=stream.Read(bytes!,position,Math.Min(4096,length-position));
            if(count<=0)throw new InvalidOperationException("Truncated fine texture");
            position+=count;
            if(position<length){Scheduler.Post(advance);return;}
            stream.Dispose();stream=null;completion.SetResult(bytes!);
        }catch(Exception error){stream?.Dispose();stream=null;completion.SetException(error);}
    }
}
