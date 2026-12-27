using System.ComponentModel;
using System.Text;
using System.Text.Json;
using static GameAgent.Session.ZeroInventoryBridge;

namespace GameAgent.Session;

public sealed record PickupFrame(int Session,int Seq,string Kind,string Item,int Added,int Bag,int Storage,
    ZeroItemNeed[] Needs,bool Protected,bool Sellable)
{
    public static PickupFrame? Parse(string line)
    {
        if(line.Length is <20 or >4096)return null;
        const string tag="XJPICK/1|";
        int pos=line.IndexOf(tag,StringComparison.Ordinal);
        if(pos is <0 or >300 || line.Contains('\n'))return null;
        try
        {
            using var d=JsonDocument.Parse(line.AsMemory(pos+tag.Length),new(){MaxDepth=5});
            var a=d.RootElement;
            if(a.GetArrayLength()!=10 || a[7].GetArrayLength()>80)return null;
            int sid=Count(a[0],1),seq=Count(a[1],1);string? kind=a[2].GetString();
            if(kind is not ("take" or "need" or "hello" or "beat" or "stop" or "scan" or "done"))return null;
            bool row=kind is "take" or "need";
            string id=row?Id(a[3]):"";
            int add=Count(a[4]),bag=Count(a[5]),stash=Count(a[6]),mark=Count(a[8],0,1),sell=Count(a[9],0,1);
            if(!row && (a[3].GetString()!="" || a[7].GetArrayLength()!=0) ||
                kind=="need" && a[7].GetArrayLength()==0 ||
                (kind=="take"?add==0:add+bag+stash+mark+sell!=0))return null;
            var needs=new List<ZeroItemNeed>();
            foreach(var n in a[7].EnumerateArray())
            {
                if(n.GetArrayLength()!=3 || n[0].GetString() is not ("quest" or "craft"))return null;
                needs.Add(new(n[0].GetString()!,Id(n[1]),Count(n[2],1,100000)));
            }
            return new(sid,seq,kind,id,add,bag,stash,needs.ToArray(),mark==1,sell==1);
        }
        catch(Exception e)when(e is FormatException or JsonException or InvalidOperationException or OverflowException){return null;}
    }
}

public sealed record PickupUpdate(string Status,PickupFrame? Take=null,PickupFrame[]? Scan=null,bool Reset=false);
public sealed class PickupSequence
{
    int session,seq;
    long last;
    Dictionary<string,PickupFrame>? batch;
    bool raid;
    public bool Listening=>raid;
    public bool Scanning=>batch!=null;
    public PickupUpdate Clear(string why)
    {
        session=seq=0;last=0;batch=null;raid=false;
        return new(why,Reset:true);
    }
    public PickupUpdate? Expire(long ms) => session!=0 && ms-last>3500?Clear("信号超时，等待新的游戏事件。"):null;
    public PickupUpdate? Read(string line,long ms)
    {
        if(!line.Contains("XJPICK/1|"))return Expire(ms);
        var f=PickupFrame.Parse(line);
        if(f==null)return Clear("无效的事件，已清空旧提示。");
        bool stale=Expire(ms)!=null;
        if(f.Kind is "hello" or "scan" && f.Seq==1 || f.Kind=="beat" && session==0)
        {
            session=f.Session;seq=f.Seq;last=ms;raid=f.Kind!="scan";
            batch=raid?null:new();
            return new(raid?"收到心跳，等待局内获得物品。":"正在分批核对任务与配方…",Reset:true);
        }
        if(stale || session==0 || f.Session!=session || f.Seq!=seq+1)
            return Clear("事件序号不连续，等待新会话或重新扫描。");
        last=ms;seq=f.Seq;
        if(f.Kind=="beat")return null;
        if(f.Kind=="stop")return Clear("游戏端已停止，等待下一局或基地扫描。");
        if(raid && f.Kind=="take")return new("收到局内物品。",Take:f);
        if(batch!=null && f.Kind=="need" && batch.Count<1500 && batch.TryAdd(f.Item,f))return null;
        if(batch!=null && f.Kind=="done")
        {
            var rows=batch.Values.ToArray();
            Clear("");
            return new($"基地扫描完成，{rows.Length} 种跟踪材料。",Scan:rows,Reset:true);
        }
        return Clear("无效的批次，请重新扫描。");
    }
}

// Tail only records appended during this explicit subscription. A held read handle also
// lets us notice rotation even on filesystems that preserve creation times after a rename.
public sealed class ZeroPickupStream : IDisposable
{
    private readonly uint pid;
    private readonly DateTime start;
    private readonly string dir,logs,path;
    private readonly PickupSequence sequence=new();
    private readonly UTF8Encoding utf8=new(false,true);
    private FileStream? file;
    private string partial="";
    private long lastPoll;
    private DateTime birth;
    internal ZeroPickupStream(string root,uint process,DateTime began)
    {
        pid=process;start=began;
        dir=root;logs=Path.Combine(root,"mod_logs");path=Path.Combine(logs,"xunji.pickup.log");
        Open(false);lastPoll=Environment.TickCount64;
    }
    public static ZeroPickupStream? Connect(uint pid)
    {
        string dir=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if(pid==0 || Path.GetPathRoot(dir)?.Length!=3 || StartOfOnlyGame(pid) is not {} stamp)return null;
        return new(Path.Combine(dir,"ZERO_Sievert"),pid,stamp);
    }
    void Open(bool newFile)
    {
        if(!File.Exists(path))return;
        if(new[]{dir,logs,path}.Any(f=>File.GetAttributes(f).HasFlag(FileAttributes.ReparsePoint)))throw new InvalidDataException("拒绝链接日志。");
        file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,1);
        birth=File.GetCreationTimeUtc(file.SafeFileHandle);
        if(!newFile || file.Length>65536 || birth<DateTime.UtcNow.AddSeconds(-4))file.Seek(0,SeekOrigin.End);
    }
    public PickupUpdate[] Poll()
    {
        if(StartOfOnlyGame(pid)!=start)throw new InvalidOperationException("游戏进程已切换。");
        var messages=ReadTail(Environment.TickCount64);
        if(messages.Length>0 && StartOfOnlyGame(pid)!=start)throw new InvalidOperationException("游戏进程已切换。");
        return messages;
    }
    internal PickupUpdate[] ReadTail(long now)
    {
        bool delayed=now-lastPoll>3500;lastPoll=now;
        if(file==null)Open(true);
        if(file==null)return [];
        var fi=new FileInfo(path);
        if(delayed || !fi.Exists || fi.CreationTimeUtc!=birth || fi.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            file.Length<file.Position || file.Length-file.Position>65536 ||
            fi.Length>file.Length || (file.Length>file.Position && fi.LastWriteTimeUtc<DateTime.UtcNow.AddSeconds(-4)))
        {
            Dispose();Open(false);
            return [sequence.Clear("游戏日志已暂停或切换，等待新事件。")];
        }
        var messages=new List<PickupUpdate>();
        if(sequence.Expire(now) is {} gone) messages.Add(gone);
        if(file.Position==file.Length)return messages.ToArray();
        byte[] data=new byte[Math.Min(65536,file.Length-file.Position)];
        file.ReadExactly(data);
        string[] rows=(partial+utf8.GetString(data)).Split('\n');
        partial=rows[^1];
        if(partial.Length>4096){partial="";return [sequence.Clear("消息超长，等待新事件。")];}
        foreach(var line in rows.SkipLast(1))
            if(sequence.Read(line.TrimEnd('\r'),now) is {} m)messages.Add(m);
        return messages.ToArray();
    }
    public void Dispose(){file?.Dispose();file=null;partial="";sequence.Clear("");}
}
