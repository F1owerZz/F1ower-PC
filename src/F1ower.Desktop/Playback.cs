using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using F1ower.Core;

namespace F1ower.Desktop;
public partial class MainWindow {
    MediaPlayer? player;
    Track? active;
    CancellationTokenSource? load;
    long generation,lastFlush,lastMovement,prepareStarted,bufferStarted;
    double lastPosition;
    bool playing,ready,fetching,buffering,pauseAfterLoad,ended,preparing;
    ListenMeter meter=new();
    long pendingMs;
    bool pendingCount,historyWritten;
    async Task LoadIndex(int index){
        if(index<0||index>=store.State.Queue.Count)return;
        Sample(false);Flush();CancelLoad();ReleasePlayer();
        long serial=++generation;var cancellation=new CancellationTokenSource();load=cancellation;var ct=cancellation.Token;
        store.State.Index=index;active=store.State.Queue[index].Copy();var track=active;
        meter=new();meter.Begin(Environment.TickCount64);pendingMs=0;pendingCount=false;historyWritten=false;
        fetching=true;pauseAfterLoad=false;ended=false;preparing=false;SafeSave();
        TrackTitle.Text=track.Title;Status(track.IsLocal?"准备本地文件…":"正在获取音频…");DownloadBar.Visibility=track.IsLocal?Visibility.Collapsed:Visibility.Visible;DownloadBar.IsIndeterminate=true;
        App.Log.Add("切歌",$"{index+1}/{store.State.Queue.Count} · {track.Title} · {track.Bvid}/{track.Cid}");
        UpdatePlayerLabels();
        try{
            string path;
            if(track.IsLocal){
                path=Path.GetFullPath(track.LocalPath);if(!File.Exists(path))throw new IOException("本地文件不存在，请重新导入。");
            }else{
                if(track.Cid<=0){var parts=await bili.Parts(track.Bvid,ct);ct.ThrowIfCancellationRequested();track=parts[0];}
                if(serial!=generation)return;
                active=track;store.State.Queue[index]=track.Copy();TrackTitle.Text=track.Title;
                if(cache.Cached(track) is string cached){path=cached;App.Log.Add("离线命中",track.Title);}
                else{
                    Status("获取音轨地址…");
                    var urls=await bili.AudioCandidates(track,ct);ct.ThrowIfCancellationRequested();
                    long lastLog=0;
                    var progress=new Progress<DownloadProgress>(p=>{
                        if(serial!=generation)return;DownloadBar.IsIndeterminate=p.Total<=0;if(p.Total>0){DownloadBar.Maximum=100;DownloadBar.Value=Math.Min(100,p.Bytes*100.0/p.Total);}
                        Status((pauseAfterLoad?"下载中，完成后保持暂停 · ":"下载后播放 · ")+p.Label);
                        if(Environment.TickCount64-lastLog>=5000){App.Log.Add("下载进度",p.Label);lastLog=Environment.TickCount64;}
                    });
                    path=await cache.ObtainFromCandidates(track,urls,client,progress,ct);
                }
            }
            ct.ThrowIfCancellationRequested();if(serial!=generation)return;
            active=track;store.State.Queue[index]=track.Copy();store.Get(track);SafeSave();
            OpenLocal(path,serial);if(page=="downloads"||page=="queue")RefreshLibrary();
        }catch(OperationCanceledException){
            if(serial==generation&&!cancellation.IsCancellationRequested)Fail("请求或下载超时，请检查网络后重试。");
        }catch(Exception error){if(serial==generation)Fail(error.Message);else App.Log.Add("旧请求已忽略",error.GetType().Name);}
    }
    void OpenLocal(string path,long serial){
        App.Log.Add("本地解码",active?.Title??"");Status("音频已完整保存，准备播放…");
        DownloadBar.Visibility=Visibility.Collapsed;player=new MediaPlayer();MediaPlayer expected=player;player.Volume=store.State.Volume;
        preparing=true;prepareStarted=Environment.TickCount64;
        player.MediaOpened+=(_,_)=>{
            if(serial!=generation||player!=expected)return;
            ready=true;fetching=false;preparing=false;
            double ms=player.NaturalDuration.HasTimeSpan?player.NaturalDuration.TimeSpan.TotalMilliseconds:0;
            if(active!=null){active.Seconds=(int)(ms/1000);store.State.Queue[store.State.Index]=active.Copy();store.Get(active);}
            App.Log.Add("解码就绪","duration="+ms+" ms");PositionSlider.Maximum=Math.Max(1,ms);SafeSave();
            if(pauseAfterLoad)Status("已暂停");else ResumePlayback();UpdatePlayerLabels();
        };
        player.MediaFailed+=(_,e)=>{if(serial==generation&&player==expected)Fail("本地音频解码失败："+e.ErrorException.Message);};
        player.MediaEnded+=(_,_)=>{if(serial!=generation||player!=expected)return;Sample(true);Flush();playing=false;ended=true;App.Log.Add("播放完成",active?.Title??"");_ = Navigate(1,true);};
        player.BufferingStarted+=(_,_)=>{if(player!=expected)return;Sample(false);buffering=true;bufferStarted=Environment.TickCount64;App.Log.Add("缓冲","本地解码缓冲开始");};
        player.BufferingEnded+=(_,_)=>{if(player!=expected)return;buffering=false;meter.Begin(Environment.TickCount64);App.Log.Add("缓冲","结束");};
        player.Open(new Uri(Path.GetFullPath(path)));
    }
    void CancelLoad(){generation++;if(load!=null){load.Cancel();load.Dispose();load=null;}}
    void ReleasePlayer(){if(player!=null){player.Close();player=null;}playing=ready=buffering=preparing=false;}
    void ResumePlayback(){
        if(player==null||!ready)return;
        if(ended){_ = LoadIndex(store.State.Index);return;}
        try{
            pauseAfterLoad=false;player.Play();playing=true;buffering=false;lastMovement=Environment.TickCount64;lastPosition=player.Position.TotalMilliseconds;
            meter.Begin(Environment.TickCount64);Status(store.State.Volume==0?"正在播放 · 应用音量为0":"正在播放");
            if(!historyWritten&&active!=null){store.Started(active);historyWritten=true;}
            App.Log.Add("播放启动",$"{active?.Title} · volume={store.State.Volume:0.00}");
            if(page=="history")RefreshLibrary();UpdatePlayerLabels();
        }catch(Exception error){Fail(error.Message);}
    }
    void PausePlayback(){
        Sample(false);Flush();pauseAfterLoad=true;
        if(ready)player?.Pause();playing=false;
        Status(fetching?"下载继续，完成后保持暂停":"已暂停");App.Log.Add("暂停",active?.Title??"");UpdatePlayerLabels();
    }
    void TogglePlayback(){
        if(fetching){pauseAfterLoad=!pauseAfterLoad;Status(pauseAfterLoad?"下载继续，完成后保持暂停":"下载完成后自动播放");UpdatePlayerLabels();}
        else if(playing)PausePlayback();
        else if(ready)ResumePlayback();
        else if(store.State.Queue.Count>0)_ = LoadIndex(Math.Max(0,store.State.Index));
    }
    async Task Navigate(int direction,bool automatic){
        if(!automatic)lookup?.Cancel();int next=QueuePolicy.Move(store.State.Queue.Count,store.State.Index,store.State.Mode,automatic,direction);
        if(next<0){if(automatic){Status("列表播放完毕");UpdatePlayerLabels();}return;}
        await LoadIndex(next);
    }
    void StopPlayback(){
        Sample(false);Flush();CancelLoad();ReleasePlayer();fetching=false;ended=false;DownloadBar.Visibility=Visibility.Collapsed;Status("已停止");
        App.Log.Add("停止","播放与下载已停止");UpdatePlayerLabels();
    }
    void Fail(string message){
        App.Log.Add("播放失败",message);Sample(false);Flush();CancelLoad();ReleasePlayer();fetching=false;
        DownloadBar.Visibility=Visibility.Collapsed;Status(DiagnosticLog.Clean(message),true);UpdatePlayerLabels();
    }
    void Sample(bool completed){
        if(active==null)return;
        pendingMs+=meter.Sample(Environment.TickCount64,playing&&!buffering&&!dragging);
        double duration=player?.NaturalDuration.HasTimeSpan==true?player.NaturalDuration.TimeSpan.TotalMilliseconds:0;
        if(meter.Count((long)duration,completed))pendingCount=true;
    }
    void Flush(){
        if(active!=null&&(pendingMs>0||pendingCount)){store.Account(active,pendingMs,pendingCount);pendingMs=0;pendingCount=false;SafeSave();}
        lastFlush=Environment.TickCount64;
    }
    void Tick(object? sender,EventArgs e){
        Sample(false);
        if(Environment.TickCount64-lastFlush>=5000)Flush();
        if(preparing&&Environment.TickCount64-prepareStarted>20000)Fail("本地音频准备超过20秒，请复制诊断。");
        if(ready&&player!=null){
            double position=player.Position.TotalMilliseconds;
            if(!dragging)PositionSlider.Value=position;
            TimeLabel.Text=Duration(position)+" / "+Duration(PositionSlider.Maximum);
            if(position!=lastPosition||!playing||buffering){lastPosition=position;lastMovement=Environment.TickCount64;}
            else if(!ended&&Environment.TickCount64-lastMovement>20000)Fail("播放器启动后进度20秒未推进，请复制诊断。");
            if(buffering&&playing&&Environment.TickCount64-bufferStarted>20000)Fail("本地解码缓冲超过20秒，请复制诊断。");
        }
        if(++ticks%10==0&&page=="stats")RefreshLibrary();
    }
    void UpdatePlayerLabels(){
        if(store==null)return;PlayButton.Content=playing||(fetching&&!pauseAfterLoad)?"暂停":"播放";
        ModeButton.Content=store.State.Mode==1?"顺序播放":store.State.Mode==2?"单曲循环":"列表循环";
        QueueLabel.Text=store.State.Queue.Count==0?"播放列表为空":$"{store.State.Index+1} / {store.State.Queue.Count} 首";
        PreviousButton.IsEnabled=NextButton.IsEnabled=PlayButton.IsEnabled=store.State.Queue.Count>0;
        FavoriteButton.IsEnabled=active!=null&&(active.IsLocal||active.Cid>0);
        FavoriteButton.Content=active!=null&&store.State.Songs.TryGetValue(active.Id,out var data)&&data.Favorite?"♥ 已收藏":"♡ 收藏";
        PositionSlider.IsEnabled=ready;
        if(tray!=null)tray.Text=active==null?"F1ower":("F1ower · "+active.Title)[..Math.Min(63,("F1ower · "+active.Title).Length)];
    }
    void ToggleClick(object sender,RoutedEventArgs e)=>TogglePlayback();
    async void PreviousClick(object sender,RoutedEventArgs e)=>await Navigate(-1,false);
    async void NextClick(object sender,RoutedEventArgs e)=>await Navigate(1,false);
    void StopClick(object sender,RoutedEventArgs e)=>StopPlayback();
    void ModeClick(object sender,RoutedEventArgs e){store.State.Mode=(store.State.Mode+1)%3;SafeSave();UpdatePlayerLabels();}
    void SeekStart(object sender,MouseButtonEventArgs e){if(ready){Sample(false);dragging=true;}}
    void SeekEnd(object sender,MouseButtonEventArgs e){if(ready&&player!=null){player.Position=TimeSpan.FromMilliseconds(PositionSlider.Value);lastMovement=Environment.TickCount64;meter.Begin(Environment.TickCount64);}dragging=false;}
    void VolumeChanged(object sender,RoutedPropertyChangedEventArgs<double> e){if(store==null)return;store.State.Volume=e.NewValue;if(player!=null)player.Volume=e.NewValue;SafeSave();}
}

