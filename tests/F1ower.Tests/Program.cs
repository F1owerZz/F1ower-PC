using F1ower.Core;
using System.Net;
using System.Text.Json;
using System.Text;

int checks=0;
void Check(bool value,string name){checks++;if(!value)throw new Exception(name);}
async Task Reject(Func<Task> action,string name){bool failed=false;try{await action();}catch(IOException){failed=true;}Check(failed,name);}
Check(QueuePolicy.Move(0,-1,0,true,1)==-1,"empty queue");
Check(QueuePolicy.Move(3,2,0,true,1)==0,"loop wrap");
Check(QueuePolicy.Move(3,2,1,true,1)==-1,"sequence end");
Check(QueuePolicy.Move(3,1,2,true,1)==1,"repeat one");
Check(QueuePolicy.Move(3,1,2,false,1)==2,"manual next in repeat one");
Check(QueuePolicy.Move(3,1,2,false,-1)==0,"manual previous in repeat one");
for(int n=1;n<20;n++)for(int i=0;i<n;i++)Check(QueuePolicy.Move(n,QueuePolicy.Move(n,i,0,false,1),0,false,-1)==i,"navigation inverse");
var meter=new ListenMeter();meter.Begin(0);
for(int n=1;n<=59;n++)meter.Sample(n*500,true);
Check(!meter.Count(180000,false),"under30 no count");meter.Sample(30000,true);
Check(meter.Count(180000,false),"30 counts");Check(!meter.Count(180000,true),"count once");
var paused=new ListenMeter();paused.Begin(0);paused.Sample(1000,true);paused.Sample(2000,false);paused.Sample(3000,false);paused.Sample(4000,true);
Check(paused.Listened==2000,"pause excluded");paused.Begin(5000);paused.Sample(5500,true);Check(paused.Listened==2500,"seek excluded");
paused.Sample(20000,true);Check(paused.Listened==2500,"suspended interval excluded");
var shortSong=new ListenMeter();shortSong.Begin(0);for(int n=1;n<=20;n++)shortSong.Sample(n*500,true);
Check(shortSong.Count(10000,true),"short completed");Check(!shortSong.Count(10000,true),"short once");
var skipped=new ListenMeter();skipped.Begin(0);skipped.Sample(1000,true);Check(!skipped.Count(10000,true),"skip to end not counted");
Check(BiliClient.VideoId("https://www.bilibili.com/video/BV1HT4y16772/?p=2")=="BV1HT4y16772","video id");
await Reject(()=>{BiliClient.VideoId("BV1HT4y16772extra");return Task.CompletedTask;},"invalid id");
Check(BiliClient.AudioHost(new("https://a.bilivideo.com/a")),"valid audio");
Check(!BiliClient.AudioHost(new("https://bilivideo.com.evil.test/a")),"deceptive domain");
Check(!BiliClient.AudioHost(new("http://a.bilivideo.com/a")),"cleartext denied");
using(var json=JsonDocument.Parse("""{"dash":{"audio":[{"baseUrl":"https://a.bilivideo.com/opus","codecs":"opus"},{"base_url":"https://a.bilivideo.com/aac","codecs":"mp4a.40.2"}]}}"""))
    Check(BiliClient.PickAudio(json.RootElement).AbsolutePath=="/aac","AAC preference");
using(var json=JsonDocument.Parse("""{"durl":[{"url":"https://a.bilivideo.com/video.mp4"}]}"""))
    await Reject(()=>{BiliClient.PickAudio(json.RootElement);return Task.CompletedTask;},"no full-video fallback");
string root=Path.Combine(Path.GetTempPath(),"F1ower-Core-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
var log=new DiagnosticLog(root);log.Add("error","HTTP403 https://media.example/a?token=secret SESSDATA=hidden");
Check(!log.Read().Contains("secret")&&!log.Read().Contains("hidden")&&log.Read().Contains("HTTP403"),"redacted log");
Check(new DiagnosticLog(root).Read().Contains("HTTP403"),"persistent log");
var track=new Track{Bvid="BV1HT4y16772",Cid=7,Title="合成测试",Author="Test"};
var library=new LibraryStore(Path.Combine(root,"library"));library.Get(track).Favorite=true;library.Account(track,32000,true);library.Save();
var reopened=new LibraryStore(library.Root);Check(reopened.Get(track).Favorite&&reopened.Get(track).Plays==1&&reopened.Get(track).Milliseconds==32000,"persistent favorite and stats");
reopened.Started(track);Check(reopened.State.History.Count==1,"history written");reopened.State.History.Clear();reopened.Save();
Check(reopened.Get(track).Plays==1&&reopened.Get(track).Favorite,"clear history preserves stats");
File.WriteAllText(Path.Combine(library.Root,"library.json"),"corrupted");
var recovered=new LibraryStore(library.Root);Check(recovered.Get(track).Favorite&&recovered.Get(track).Plays==1,"backup recovery");
byte[] media=new byte[128];Encoding.ASCII.GetBytes("ftyp").CopyTo(media,4);
var cache=new AudioCache(Path.Combine(root,"downloads"),log);
var handler=new FakeHandler(_=>new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(media)});
using var http=new HttpClient(handler){Timeout=Timeout.InfiniteTimeSpan};
string file=await cache.Obtain(track,new Uri("https://a.bilivideo.com/a"),http,null,CancellationToken.None);
Check(File.ReadAllBytes(file).SequenceEqual(media),"download bytes preserved");
Check(new AudioCache(cache.DirectoryPath,log).Cached(track)!=null,"cache survives reopen");
Check(cache.Entries().Single().Track.Id==track.Id,"cache identity stable");
var other=track.Copy();other.Cid++;
using var badHttp=new HttpClient(new FakeHandler(_=>{var content=new ByteArrayContent(media);content.Headers.ContentLength=256;return new(HttpStatusCode.OK){Content=content};}));
await Reject(()=>cache.Obtain(other,new("https://a.bilivideo.com/b"),badHttp,null,CancellationToken.None),"truncated body rejected");
Check(cache.Cached(other)==null,"truncation not indexed");
using var htmlHttp=new HttpClient(new FakeHandler(_=>new(HttpStatusCode.OK){Content=new StringContent("<html>blocked</html>")}));
await Reject(()=>cache.Obtain(other,new("https://a.bilivideo.com/b"),htmlHttp,null,CancellationToken.None),"HTML refused");
using var forbiddenHttp=new HttpClient(new FakeHandler(_=>new(HttpStatusCode.Forbidden){Content=new StringContent("blocked")}));
await Reject(()=>cache.Obtain(other,new("https://a.bilivideo.com/b"),forbiddenHttp,null,CancellationToken.None),"403 reported");
using var redirectHttp=new HttpClient(new FakeHandler(_=>{var r=new HttpResponseMessage(HttpStatusCode.Found);r.Headers.Location=new Uri("https://evil.test/audio");return r;}));
await Reject(()=>cache.Obtain(other,new("https://a.bilivideo.com/b"),redirectHttp,null,CancellationToken.None),"untrusted redirect refused");
var cancelled=new CancellationTokenSource();cancelled.Cancel();bool wasCancelled=false;
try{await cache.Obtain(other,new("https://a.bilivideo.com/b"),http,null,cancelled.Token);}catch(OperationCanceledException){wasCancelled=true;}Check(wasCancelled,"cancelled download");
Check(cache.Cached(track)!=null&&cache.Entries().Count==1,"failed requests preserve old cache");
Check(Directory.GetFiles(cache.DirectoryPath,"*.part").Length==0,"partial files removed");
using(var truncated=new FileStream(file,FileMode.Truncate)){truncated.Write(new byte[10]);}
Check(cache.Cached(track)==null,"corrupt saved file refused");Check(cache.Delete(track)&&cache.Entries().Count==0,"delete download");
using var jsonHttp=new HttpClient(new FakeHandler(req=>{
    string response=req.RequestUri!.AbsolutePath.Contains("search")?"""{"code":0,"data":{"result":[{"bvid":"BV1HT4y16772","title":"<em>晴天</em> &amp; 现场","author":"示例","duration":"4:29"}]}}""":
        """{"code":0,"data":{"title":"视频","owner":{"name":"示例"},"pages":[{"cid":7,"part":"第一首","duration":10},{"cid":8,"part":"第二首","duration":20}]}}""";
    return new(HttpStatusCode.OK){Content=new StringContent(response)};
}));
var bili=new BiliClient(jsonHttp,log);var search=await bili.Search("测试",CancellationToken.None);
Check(search.Single().Title=="晴天 & 现场"&&search[0].Seconds==269,"search parsing");
Check((await bili.Parts("BV1HT4y16772",CancellationToken.None)).Count==2,"multi-part parsing");
using(var alternatives=JsonDocument.Parse("""{"dash":{"audio":[{"baseUrl":"https://a.bilivideo.com/high","backup_url":["https://b.bilivideo.cn/high","https://a.bilivideo.com/high","https://evil.test/a"],"codecs":"mp4a"},{"base_url":"https://c.bilivideo.com/low","codecs":"mp4a"}]}}""")){
 var candidates=BiliClient.PickAudioCandidates(alternatives.RootElement);Check(candidates.Count==3&&candidates[1].Host=="b.bilivideo.cn","returned backup ordering and dedup");
}
Check(AudioCache.ExpectedLength(206,"bytes 0-127/128",128)==128,"full ranged response");
await Reject(()=>{AudioCache.ExpectedLength(206,"bytes 0-15/128",16);return Task.CompletedTask;},"partial ranged response rejected");
var fresh=track.Copy();fresh.Cid=99;int attempts=0;
using var fallbackHttp=new HttpClient(new FakeHandler(req=>{
 attempts++;Check(req.Headers.Referrer?.AbsoluteUri=="https://www.bilibili.com/video/BV1HT4y16772/","video referrer used");
 Check(req.Headers.Range?.ToString()=="bytes=0-","full audio range requested");
 if(attempts==1)return new(HttpStatusCode.Forbidden){Content=new ByteArrayContent(Array.Empty<byte>())};
 return new(HttpStatusCode.OK){Content=new ByteArrayContent(media)};
}));
var fallbackFile=await cache.ObtainFromCandidates(fresh,new[]{new Uri("https://a.bilivideo.com/a"),new Uri("https://b.bilivideo.cn/a")},fallbackHttp,null,CancellationToken.None);
Check(attempts==2&&File.Exists(fallbackFile),"403 on primary can use supplied backup");
var limited=track.Copy();limited.Cid=100;int rateCalls=0;
using var rateHttp=new HttpClient(new FakeHandler(_=>{rateCalls++;return new(HttpStatusCode.TooManyRequests){Content=new ByteArrayContent(Array.Empty<byte>())};}));
await Reject(()=>cache.ObtainFromCandidates(limited,new[]{new Uri("https://a.bilivideo.com/a"),new Uri("https://b.bilivideo.cn/a")},rateHttp,null,CancellationToken.None),"rate limit not retried");Check(rateCalls==1,"respect 429 stop");
Console.WriteLine($"PASS: {checks} queue, listening, storage, API and download checks");
Directory.Delete(root,true);
sealed class FakeHandler(Func<HttpRequestMessage,HttpResponseMessage> response):HttpMessageHandler{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken){cancellationToken.ThrowIfCancellationRequested();return Task.FromResult(response(request));}
}

