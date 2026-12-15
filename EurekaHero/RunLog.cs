using System.Diagnostics;
using System.Text;
using System.Threading.Channels;

namespace EurekaHero;

// Only value snapshots cross the queue. No pointers, Dalamud services or game reads on the writer.
internal sealed class RunLog(string directory):IDisposable
{
    private readonly Channel<(string? Path,string? Text)> lines=Channel.CreateUnbounded<(string?,string?)>(
        new UnboundedChannelOptions{SingleReader=true,AllowSynchronousContinuations=false});
    private Task? worker;
    private long start;
    private string? file;
    internal bool Active=>file!=null;
    internal string DirectoryPath=>directory;
    internal string LastName {get;private set;}="";
    internal volatile string Error="";
    internal void Begin(string kind)
    {
        End();
        start=Stopwatch.GetTimestamp();
        LastName=$"{DateTime.Now:yyyyMMdd-HHmmss-fff}_{kind}_{Guid.NewGuid().ToString("N")[..5]}.log";
        file=Path.Combine(directory,LastName);
        worker??=Task.Run(Drain);
        Write($"开始 {kind} · EurekaHero 0.5.14");
    }
    internal void Write(string message)
    {
        if(file==null)return;
        lines.Writer.TryWrite((file,$"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}\t+{Stopwatch.GetElapsedTime(start).TotalSeconds:F3}s\t{message.ReplaceLineEndings(" ")}"));
    }
    internal void End()
    {
        if(file==null)return;
        Write("记录结束");
        file=null;
        lines.Writer.TryWrite((null,null));
    }
    private async Task Drain()
    {
        StreamWriter? writer=null;
        string? path=null;
        await foreach(var item in lines.Reader.ReadAllAsync())
        {
            try
            {
                if(path!=item.Path)
                {
                    writer?.Dispose();writer=null;path=item.Path;
                    if(path!=null)
                    {
                        Directory.CreateDirectory(directory);
                        writer=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.ReadWrite),new UTF8Encoding(false)){AutoFlush=true};
                        Error="";
                    }
                }
                if(item.Text!=null)writer?.WriteLine(item.Text);
            }
            catch(Exception ex){Error=ex.Message;}
        }
        try{writer?.Dispose();}catch(Exception ex){Error=ex.Message;}
    }
    public void Dispose()
    {
        End();lines.Writer.TryComplete();
        worker?.Wait(TimeSpan.FromSeconds(2));
    }
}
