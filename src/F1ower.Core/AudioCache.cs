using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace F1ower.Core;

public sealed record DownloadProgress(long Bytes,long Total) {
    public string Label=>Total>0?$"{Math.Min(100,Bytes*100/Total)}% · {Bytes/1024:N0} / {Total/1024:N0} KB":$"{Bytes/1024:N0} KB";
}
public sealed class CacheEntry {
    public Track Track {get;set;}=new();
    public long Bytes {get;set;}
    public DateTimeOffset SavedAt {get;set;}
    public string FilePath {get;set;}="";
}
public sealed class AudioCache {
    public string DirectoryPath {get;}
    readonly DiagnosticLog log;
    public const long MaxBytes=256L*1024*1024;
    public AudioCache(string directory,DiagnosticLog log){DirectoryPath=Path.GetFullPath(directory);Directory.CreateDirectory(DirectoryPath);this.log=log;}
    static string Key(Track t)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(t.Id))).ToLowerInvariant();
    string AudioPath(Track t)=>Path.Combine(DirectoryPath,Key(t)+".m4a");
    string MetaPath(Track t)=>Path.Combine(DirectoryPath,Key(t)+".json");
    public string? Cached(Track track){
        try{string path=AudioPath(track);var entry=JsonSerializer.Deserialize<CacheEntry>(File.ReadAllText(MetaPath(track)));
            return entry!=null&&entry.Track.Id==track.Id&&new FileInfo(path).Length==entry.Bytes&&entry.Bytes>=12?path:null;
        }catch{return null;}
    }
    public List<CacheEntry> Entries(){
        List<CacheEntry> entries=new();
        foreach(string path in Directory.EnumerateFiles(DirectoryPath,"*.json"))try{
            var entry=JsonSerializer.Deserialize<CacheEntry>(File.ReadAllText(path));
            if(entry!=null&&Cached(entry.Track) is string audio){entry.FilePath=audio;entries.Add(entry);}
        }catch{}
        return entries.OrderByDescending(e=>e.SavedAt).ToList();
    }
    public bool Delete(Track t){try{File.Delete(AudioPath(t));File.Delete(MetaPath(t));return true;}catch{return false;}}
    public void CleanPartials(){foreach(string file in Directory.EnumerateFiles(DirectoryPath,"*.part"))try{File.Delete(file);}catch{}}
    public static bool MediaHeader(ReadOnlySpan<byte> bytes){
        if(bytes.Length<12)return false;
        string box=Encoding.ASCII.GetString(bytes.Slice(4,4));
        return box=="ftyp"||box=="styp"||bytes[..4].SequenceEqual(new byte[]{0x1a,0x45,0xdf,0xa3})||
            bytes[..4].SequenceEqual("OggS"u8)||bytes[..4].SequenceEqual("fLaC"u8)||
            bytes[..3].SequenceEqual("ID3"u8)||(bytes[0]==255&&(bytes[1]&0xe0)==0xe0);
    }
    public async Task<string> Obtain(Track track,Uri uri,HttpClient client,IProgress<DownloadProgress>? progress,CancellationToken cancellation){
        if(Cached(track) is string cached){log.Add("离线命中",track.Title);return cached;}
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation);deadline.CancelAfter(TimeSpan.FromMinutes(3));
        var ct=deadline.Token;string temp=Path.Combine(DirectoryPath,Key(track)+"-"+Guid.NewGuid().ToString("N")+".part");
        HttpResponseMessage? response=null;
        try{
            progress?.Report(new(0,-1));
            for(int n=0;;n++){
                if(!BiliClient.AudioHost(uri))throw new IOException("音轨地址或跳转目标不是受支持的HTTPS媒体来源。");
                using var request=BiliClient.Request(uri);
                request.Headers.TryAddWithoutValidation("Accept-Encoding","identity");
                using var connect=CancellationTokenSource.CreateLinkedTokenSource(ct);connect.CancelAfter(TimeSpan.FromSeconds(20));
                response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,connect.Token).ConfigureAwait(false);
                log.Add("音频响应","HTTP "+(int)response.StatusCode);
                if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308){
                    var location=response.Headers.Location??throw new IOException("音频跳转无目标。");uri=location.IsAbsoluteUri?location:new Uri(uri,location);response.Dispose();response=null;
                    if(n>=4)throw new IOException("音频跳转过多。");continue;
                }
                if((int)response.StatusCode!=200)throw new IOException($"音频下载 HTTP {(int)response.StatusCode}；没有保存为离线文件。");
                break;
            }
            string type=response.Content.Headers.ContentType?.MediaType??"";
            if(type.StartsWith("text/",StringComparison.OrdinalIgnoreCase)||type.Contains("json",StringComparison.OrdinalIgnoreCase))throw new IOException("下载返回了错误页，而不是音频。");
            long expected=response.Content.Headers.ContentLength??-1;
            if(expected>MaxBytes)throw new IOException("单条内容超过256MB，请选择较短内容。");
            await using var stream=await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await CopyComplete(stream,temp,expected,progress,ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            string result=Publish(track,temp);
            log.Add("下载完成",track.Title+" · "+new FileInfo(result).Length+" 字节");return result;
        }finally{response?.Dispose();if(File.Exists(temp))File.Delete(temp);}
    }
    public static async Task CopyComplete(Stream stream,string path,long expected,IProgress<DownloadProgress>? progress,CancellationToken ct){
        if(expected>MaxBytes)throw new IOException("内容超过256MB。");
        long total=0;long last=Environment.TickCount64;
        await using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,32768,true)){
            byte[] bytes=new byte[32768];int count;
            while(true){
                using var readTimeout=CancellationTokenSource.CreateLinkedTokenSource(ct);readTimeout.CancelAfter(TimeSpan.FromSeconds(15));
                count=await stream.ReadAsync(bytes,readTimeout.Token).ConfigureAwait(false);if(count==0)break;
                total+=count;if(total>MaxBytes)throw new IOException("内容超过256MB。");
                await output.WriteAsync(bytes.AsMemory(0,count),ct).ConfigureAwait(false);
                if(Environment.TickCount64-last>=350){progress?.Report(new(total,expected));last=Environment.TickCount64;}
            }
            await output.FlushAsync(ct).ConfigureAwait(false);
        }
        ct.ThrowIfCancellationRequested();
        if(total<12||(expected>=0&&total!=expected))throw new IOException($"音频不完整：{total} / {expected} 字节。");
        byte[] head=new byte[16];using(var input=File.OpenRead(path)){_ = input.Read(head,0,head.Length);}
        if(!MediaHeader(head))throw new IOException("返回内容不是可识别的音频容器。");
        progress?.Report(new(total,total));
    }
    public string Publish(Track track,string temp){
        string dest=AudioPath(track),meta=MetaPath(track),metaTemp=meta+"."+Guid.NewGuid().ToString("N")+".part";
        try{
            if(Cached(track) is string existing)return existing;
            var info=new CacheEntry{Track=track.Copy(),Bytes=new FileInfo(temp).Length,SavedAt=DateTimeOffset.Now};
            File.WriteAllText(metaTemp,JsonSerializer.Serialize(info));
            File.Move(temp,dest,true);
            try{File.Move(metaTemp,meta,true);}catch{File.Delete(dest);throw;}
            return dest;
        }finally{if(File.Exists(metaTemp))File.Delete(metaTemp);}
    }
}
