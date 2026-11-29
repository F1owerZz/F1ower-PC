using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Linq;

namespace F1ower.Core;

public sealed class BiliClient {
    readonly HttpClient client;readonly DiagnosticLog log;
    public static string Agent {get;set;}="F1ower/1.1 (Windows)";
    public static bool SessionConnected {get;set;}
    public BiliClient(HttpClient client,DiagnosticLog log){this.client=client;this.log=log;}
    public static string VideoId(string text) {
        var m=Regex.Match(text,@"(?<![A-Za-z0-9])BV[1-9A-HJ-NP-Za-km-z]{10}(?![A-Za-z0-9])");
        return m.Success?m.Value:throw new IOException("没有找到有效 BV 号，请粘贴完整 B站链接或 BV号。");
    }
    static bool BiliHost(Uri u)=>u.Scheme=="https"&&(u.Host=="b23.tv"||u.Host=="bilibili.com"||u.Host.EndsWith(".bilibili.com",StringComparison.OrdinalIgnoreCase));
    public static bool AudioHost(Uri u)=>u.Scheme=="https"&&(u.Host.EndsWith(".bilivideo.com",StringComparison.OrdinalIgnoreCase)||u.Host.EndsWith(".bilivideo.cn",StringComparison.OrdinalIgnoreCase)||u.Host.EndsWith(".hdslb.com",StringComparison.OrdinalIgnoreCase));
    public static HttpRequestMessage Request(Uri uri,Uri? referer=null) {
        var request=new HttpRequestMessage(HttpMethod.Get,uri);
        request.Headers.TryAddWithoutValidation("User-Agent",Agent);request.Headers.Referrer=referer??new Uri("https://www.bilibili.com/");
        return request;
    }
    public async Task<string> Resolve(string text,CancellationToken ct) {
        var m=Regex.Match(text,@"https://b23\.tv/[A-Za-z0-9]+(?:[/?][^\s]*)?");
        if(!m.Success)return VideoId(text);
        Uri uri=new(m.Value);
        for(int n=0;n<5;n++){
            if(!BiliHost(uri))throw new IOException("短链接跳转到了不支持的站点。");
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(20));
            using var request=Request(uri);using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false);
            if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308){
                var location=response.Headers.Location??throw new IOException("短链接没有目标地址。");
                uri=location.IsAbsoluteUri?location:new Uri(uri,location);
                if(!BiliHost(uri))throw new IOException("不支持的短链接目标。");
                try{return VideoId(uri.AbsoluteUri);}catch(IOException){}
            }else throw new IOException($"短链接解析 HTTP {(int)response.StatusCode}");
        }
        throw new IOException("短链接跳转过多，请使用完整视频链接。");
    }
    async Task<JsonDocument> Get(string path,CancellationToken ct) {
        string endpoint=path.Split('?')[0];log.Add("接口请求",endpoint);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var request=Request(new Uri("https://api.bilibili.com"+path));
        using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false);
        log.Add("接口响应",endpoint+" HTTP "+(int)response.StatusCode+" · session="+SessionConnected);
        if(!response.IsSuccessStatusCode)throw new IOException($"{endpoint} · B站接口 HTTP {(int)response.StatusCode}"+((int)response.StatusCode is 403 or 412?"：当前网页会话未获访问，请点“连接B站”在官方页面登录或完成验证后重试。":"；请稍后手动重试。"));
        await using var stream=await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var body=new MemoryStream();byte[] buffer=new byte[8192];int length;
        while((length=await stream.ReadAsync(buffer,timeout.Token).ConfigureAwait(false))>0){body.Write(buffer,0,length);if(body.Length>3*1024*1024)throw new IOException("接口响应过大。");}
        JsonDocument doc;
        try{doc=JsonDocument.Parse(body.ToArray());}catch(JsonException){throw new IOException("返回了错误页或验证页，而不是音乐数据。");}
        if(!doc.RootElement.TryGetProperty("code",out var code)||code.GetInt32()!=0){
            string message=doc.RootElement.TryGetProperty("message",out var msg)?msg.ToString():"未知错误";doc.Dispose();throw new IOException("B站返回："+message);
        }
        return doc;
    }
    static string Text(JsonElement e,string key)=>e.TryGetProperty(key,out var value)?value.ToString():"";
    public async Task<List<Track>> Search(string keyword,CancellationToken ct) {
        using var doc=await Get("/x/web-interface/search/type?search_type=video&page=1&keyword="+Uri.EscapeDataString(keyword),ct).ConfigureAwait(false);
        List<Track> list=new();var data=doc.RootElement.GetProperty("data");
        if(data.TryGetProperty("result",out var rows)&&rows.ValueKind==JsonValueKind.Array)foreach(var row in rows.EnumerateArray()){
            string id=Text(row,"bvid");if(id.Length==0)continue;
            string title=WebUtility.HtmlDecode(Regex.Replace(Text(row,"title"),"<[^>]+>",""));
            int seconds=0;foreach(string part in Text(row,"duration").Split(':'))if(int.TryParse(part,out int value))seconds=seconds*60+value;
            list.Add(new(){Bvid=id,Title=title,Author=Text(row,"author"),Seconds=seconds});
        }
        return list;
    }
    public async Task<List<Track>> Parts(string bvid,CancellationToken ct) {
        using var doc=await Get("/x/web-interface/view?bvid="+Uri.EscapeDataString(VideoId(bvid)),ct).ConfigureAwait(false);
        var data=doc.RootElement.GetProperty("data");var pages=data.GetProperty("pages");
        string title=Text(data,"title"),author=data.TryGetProperty("owner",out var owner)?Text(owner,"name"):"";
        List<Track> list=new();foreach(var page in pages.EnumerateArray())list.Add(new(){Bvid=bvid,Cid=page.GetProperty("cid").GetInt64(),Title=pages.GetArrayLength()>1?Text(page,"part"):title,Author=author,Seconds=page.TryGetProperty("duration",out var duration)?duration.GetInt32():0});
        if(list.Count==0)throw new IOException("没有可播放分P。");return list;
    }
    public static List<Uri> PickAudioCandidates(JsonElement data) {
        if(!data.TryGetProperty("dash",out var dash)||!dash.TryGetProperty("audio",out var audio)||audio.ValueKind!=JsonValueKind.Array)throw new IOException("该内容没有返回独立音轨，或需要平台登录/授权。");
        List<Uri> result=new();HashSet<string> seen=new(StringComparer.Ordinal);
        foreach(var item in audio.EnumerateArray().OrderByDescending(item=>Text(item,"codecs").StartsWith("mp4a",StringComparison.Ordinal))){
            List<string> texts=new();string primary=Text(item,"baseUrl");if(primary.Length==0)primary=Text(item,"base_url");texts.Add(primary);
            foreach(string name in new[]{"backupUrl","backup_url"})if(item.TryGetProperty(name,out var backups)&&backups.ValueKind==JsonValueKind.Array)texts.AddRange(backups.EnumerateArray().Where(v=>v.ValueKind==JsonValueKind.String).Select(v=>v.GetString()??""));
            foreach(string text in texts)if(Uri.TryCreate(text,UriKind.Absolute,out var uri)&&AudioHost(uri)&&seen.Add(uri.AbsoluteUri)){result.Add(uri);if(result.Count>=8)return result;}
        }
        if(result.Count==0)throw new IOException("平台未返回可用的HTTPS音轨地址。");return result;
    }
    public static Uri PickAudio(JsonElement data)=>PickAudioCandidates(data)[0];
    public async Task<List<Uri>> AudioCandidates(Track track,CancellationToken ct) {
        using var doc=await Get($"/x/player/playurl?bvid={Uri.EscapeDataString(track.Bvid)}&cid={track.Cid}&fnval=16&fourk=0",ct).ConfigureAwait(false);
        var urls=PickAudioCandidates(doc.RootElement.GetProperty("data"));log.Add("音轨列表",$"平台返回 {urls.Count} 个可用地址");return urls;
    }
    public async Task<Uri> Audio(Track track,CancellationToken ct)=>(await AudioCandidates(track,ct).ConfigureAwait(false))[0];
}
