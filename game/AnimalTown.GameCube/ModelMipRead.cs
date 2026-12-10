using System;
using System.Threading;
using System.Threading.Tasks;
using ServiceTask = Dolphin.Threading.Tasks.Task;

// The SDK's shared background executor performs I/O. Use one exact-size
// buffer instead of a growing MemoryStream and final duplicate array.
internal sealed class ModelMipRead
{
    internal const int MaximumBytes=128*128*4+32;
    private readonly string path;
    private readonly int length;
    private readonly CancellationToken token;
    private readonly TaskCompletionSource<byte[]> completion=new TaskCompletionSource<byte[]>();
    private Dolphin.IO.FileStream? stream;
    private byte[]? bytes;
    private int position;
    private ModelMipRead(string path,int length,CancellationToken token)
    {this.path=path;this.length=length;this.token=token;}
    internal static Task<byte[]> ReadAsync(string path,int length,CancellationToken token)
    {
        if(length<32||length>MaximumBytes)throw new ArgumentOutOfRangeException("length");
        var work=new ModelMipRead(path,length,token);ServiceTask.Run(work.Read);return work.completion.Task;
    }
    private void Read()
    {
        try{
            token.ThrowIfCancellationRequested();
            if(stream==null){
                stream=Dolphin.IO.File.OpenRead(path);
                if(stream.Length!=length)throw new InvalidOperationException("Fine texture length differs from its admitted bound");
                bytes=new byte[length];
            }
            while(position<length){
                token.ThrowIfCancellationRequested();
                int count=stream.Read(bytes!,position,Math.Min(4096,length-position));
                if(count<=0)throw new InvalidOperationException("Truncated fine texture");
                position+=count;
            }
            var finished=stream;stream=null;finished.Dispose();completion.SetResult(bytes!);
        }catch(Exception error){
            var unfinished=stream;stream=null;try{unfinished?.Dispose();}catch(Exception closeError){error=closeError;}
            completion.SetException(error);
        }
    }
}
