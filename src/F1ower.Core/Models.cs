using System.Text.Json;
using System.Text.RegularExpressions;

namespace F1ower.Core;

public sealed class Track {
    public string Bvid {get;set;}="";
    public long Cid {get;set;}
    public string Title {get;set;}="";
    public string Author {get;set;}="";
    public string LocalPath {get;set;}="";
    public int Seconds {get;set;}
    public bool IsLocal => LocalPath.Length>0;
    public string Id => IsLocal ? "local:"+Path.GetFullPath(LocalPath).ToUpperInvariant() : $"bili:{Bvid}:{Cid}";
    public Track Copy()=>new(){Bvid=Bvid,Cid=Cid,Title=Title,Author=Author,LocalPath=LocalPath,Seconds=Seconds};
    public string LengthText => Seconds>0?TimeSpan.FromSeconds(Seconds).ToString(Seconds>=3600?@"h\:mm\:ss":@"m\:ss"):"—";
}
public sealed class SongData {
    public Track Track {get;set;}=new();
    public bool Favorite {get;set;}
    public long Milliseconds {get;set;}
    public int Plays {get;set;}
    public DateTimeOffset LastPlayed {get;set;}
}
public sealed class HistoryEntry {
    public string Id {get;set;}="";
    public DateTimeOffset At {get;set;}
}
public sealed class AppState {
    public int Schema {get;set;}=1;
    public Dictionary<string,SongData> Songs {get;set;}=new();
    public Dictionary<string,long> Daily {get;set;}=new();
    public List<HistoryEntry> History {get;set;}=new();
    public List<Track> Queue {get;set;}=new();
    public int Index {get;set;}=-1;
    public int Mode {get;set;}
    public string DownloadDirectory {get;set;}="";
    public double Volume {get;set;}=.7;
}
public static class QueuePolicy {
    public static int Move(int count,int index,int mode,bool automatic,int direction) {
        if(count==0||index<0||index>=count)return -1;
        if(automatic&&mode==2)return index;
        int n=index+(direction<0?-1:1);
        if(n>=0&&n<count)return n;
        return mode==1?-1:direction<0?count-1:0;
    }
}
public sealed class ListenMeter {
    long last=-1;
    public long Listened {get;private set;}
    public bool Counted {get;private set;}
    public void Begin(long now)=>last=now;
    public long Sample(long now,bool audible) {
        long elapsed=last<0?0:Math.Max(0,now-last);last=now;
        if(!audible||elapsed>5000)return 0;
        Listened+=elapsed;return elapsed;
    }
    public bool Count(long duration,bool ended) {
        if(Counted)return false;
        if(Listened>=30000||(ended&&duration>0&&duration<30000&&Listened>=Math.Max(1,duration-1500))){Counted=true;return true;}
        return false;
    }
}
public sealed class LibraryStore {
    public AppState State {get;private set;}
    readonly string file;
    public string Root {get;}
    public LibraryStore(string root) {
        Root=root;Directory.CreateDirectory(root);file=Path.Combine(root,"library.json");
        State=Read(file)??Read(file+".bak")??new();
        State.Songs??=new();State.History??=new();State.Queue??=new();State.Daily??=new();
        if(State.DownloadDirectory.Length==0)State.DownloadDirectory=Path.Combine(root,"Downloads");
        State.Volume=Math.Clamp(State.Volume,0,1);
        State.Queue=State.Queue.Take(200).ToList();
        State.Index=State.Queue.Count==0?-1:Math.Clamp(State.Index,0,State.Queue.Count-1);
    }
    static AppState? Read(string path){try{return JsonSerializer.Deserialize<AppState>(File.ReadAllText(path));}catch{return null;}}
    public SongData Get(Track track) {
        if(!State.Songs.TryGetValue(track.Id,out var data))State.Songs[track.Id]=data=new(){Track=track.Copy()};
        else data.Track=track.Copy();
        return data;
    }
    public void Started(Track track) {
        var d=Get(track);d.LastPlayed=DateTimeOffset.Now;
        State.History.Insert(0,new(){Id=track.Id,At=d.LastPlayed});
        if(State.History.Count>1000)State.History.RemoveRange(1000,State.History.Count-1000);
        Save();
    }
    public void Account(Track track,long milliseconds,bool play,DateTime? at=null) {
        var d=Get(track);d.Milliseconds+=milliseconds;if(play)d.Plays++;
        string key=(at??DateTime.Now).ToString("yyyy-MM-dd");
        State.Daily[key]=State.Daily.GetValueOrDefault(key)+milliseconds;
    }
    public void Save() {
        string temp=file+".tmp";
        File.WriteAllText(temp,JsonSerializer.Serialize(State,new JsonSerializerOptions{WriteIndented=true}));
        if(File.Exists(file))File.Replace(temp,file,file+".bak");else File.Move(temp,file);
    }
}
public sealed class DiagnosticLog {
    readonly string path;readonly object gate=new();
    public DiagnosticLog(string root){Directory.CreateDirectory(root);path=Path.Combine(root,"diagnostics.log");}
    public static string Clean(string text)=>Regex.Replace(Regex.Replace(text??"",@"https?://\S+","[链接省略]"),@"(?i)(cookie|authorization|token|sessdata)\s*[:=]\s*\S+","$1=[省略]");
    public void Add(string stage,string text) {
        lock(gate)try{
            if(File.Exists(path)&&new FileInfo(path).Length>96*1024){string old=File.ReadAllText(path);File.WriteAllText(path,old[Math.Max(0,old.Length-20000)..]);}
            File.AppendAllText(path,$"{DateTime.Now:MM-dd HH:mm:ss.fff} [{Clean(stage)}] {Clean(text)}{Environment.NewLine}");
        }catch{}
    }
    public string Read(){lock(gate)try{return File.Exists(path)?File.ReadAllText(path):"暂无诊断";}catch{return "无法读取诊断";}}
}
