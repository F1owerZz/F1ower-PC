using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using F1ower.Core;

namespace F1ower.Desktop;
public sealed class SongRow {
    public Track Track {get;set;}=new();
    public int Position {get;set;}
    public string Number=>(Position+1).ToString("00");
    public string Title=>Track.Title;
    public string Subtitle {get;set;}="";
    public string Badge {get;set;}="";
    public string FavoriteLabel {get;set;}="♡";
    public Visibility DeleteVisibility {get;set;}=Visibility.Collapsed;
}
public partial class MainWindow:Window {
    LibraryStore store=null!;
    HttpClient client=null!;
    System.Net.CookieContainer cookies=new();
    BiliClient bili=null!;
    AudioCache cache=null!;
    DispatcherTimer timer=null!;
    System.Windows.Forms.NotifyIcon? tray;
    CancellationTokenSource? lookup;
    List<SongRow> displayed=new();
    List<Track> searchResults=new();
    string page="search";
    bool exiting,dragging;
    readonly bool smoke;
    int ticks;
    public MainWindow(bool smoke=false){
        this.smoke=smoke;InitializeComponent();
        store=new(App.DataRoot);cache=new(store.State.DownloadDirectory,App.Log);cache.CleanPartials();
        try{SessionVault.Load(App.DataRoot)?.Apply(cookies);}catch(Exception error){App.Log.Add("会话恢复失败",error.GetType().Name);}
        client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,CookieContainer=cookies,UseCookies=true}){Timeout=Timeout.InfiniteTimeSpan};
        bili=new(client,App.Log);VolumeSlider.Value=store.State.Volume;
        timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};timer.Tick+=Tick;timer.Start();
        Closing+=WindowClosing;Closed+=WindowClosed;
        StateChanged+=(_,_)=>{if(WindowState==WindowState.Minimized&&!smoke)Hide();};
        if(!smoke)CreateTray();
        RefreshLibrary();UpdatePlayerLabels();
    }
    void CreateTray(){
        tray=new System.Windows.Forms.NotifyIcon{Text="F1ower",Visible=true};
        try{tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);}catch{tray.Icon=System.Drawing.SystemIcons.Application;}
        var menu=new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("显示 F1ower",null,(_,_)=>Dispatcher.Invoke(ShowFromTray));
        menu.Items.Add("播放 / 暂停",null,(_,_)=>Dispatcher.Invoke(TogglePlayback));
        menu.Items.Add("下一首",null,(_,_)=>Dispatcher.Invoke(()=>_ = Navigate(1,false)));
        menu.Items.Add("停止",null,(_,_)=>Dispatcher.Invoke(StopPlayback));
        menu.Items.Add("退出",null,(_,_)=>Dispatcher.Invoke(CloseForExit));
        tray.ContextMenuStrip=menu;tray.DoubleClick+=(_,_)=>Dispatcher.Invoke(ShowFromTray);
    }
    void ShowFromTray(){Show();WindowState=WindowState.Normal;Activate();}
    void WindowClosing(object? sender,CancelEventArgs e){if(!exiting&&!smoke){e.Cancel=true;Hide();tray?.ShowBalloonTip(1500,"F1ower","已保留在系统托盘，右键图标可退出。",System.Windows.Forms.ToolTipIcon.Info);}}
    void WindowClosed(object? sender,EventArgs e){timer.Stop();lookup?.Cancel();StopPlayback();SafeSave();tray?.Dispose();client.Dispose();}
    public void CloseForExit(){exiting=true;Close();}
    void ExitClick(object sender,RoutedEventArgs e)=>CloseForExit();
    void SafeSave(){try{store.Save();}catch(Exception error){App.Log.Add("数据保存失败",error.ToString());PlayerStatus.Text="无法保存记录："+error.Message;}}
    static string Duration(double ms)=>TimeSpan.FromMilliseconds(Math.Max(0,ms)).ToString(ms>=3600000?@"h\:mm\:ss":@"mm\:ss");
    static string Span(long ms){var t=TimeSpan.FromMilliseconds(ms);return $"{(int)t.TotalHours}小时 {t.Minutes}分 {t.Seconds}秒";}
    static string MB(long bytes)=>$"{bytes/1048576.0:0.0} MB";
    void Status(string text,bool error=false){PlayerStatus.Text=text;PlayerStatus.Foreground=error?new SolidColorBrush(Color.FromRgb(255,181,159)):(Brush)FindResource("Muted");}
    void Notify(string text)=>MessageBox.Show(this,text,"F1ower",MessageBoxButton.OK,MessageBoxImage.Information);
    void NavigateClick(object sender,RoutedEventArgs e){if(sender is Button button&&button.Tag is string tag){page=tag;RefreshLibrary();}}
    void RefreshLibrary(){
        if(store==null)return;
        SearchPanel.Visibility=page=="search"?Visibility.Visible:Visibility.Collapsed;
        StatsPanel.Visibility=page=="stats"?Visibility.Visible:Visibility.Collapsed;
        SettingsPanel.Visibility=page=="settings"?Visibility.Visible:Visibility.Collapsed;
        Rows.Visibility=page=="settings"?Visibility.Collapsed:Visibility.Visible;
        SectionTitle.Text=page switch{"favorites"=>"我的收藏","history"=>"最近播放","downloads"=>"已下载 / 本地","stats"=>"听歌统计","queue"=>"播放队列","settings"=>"设置与诊断",_=>"发现与搜索"};
        SectionSubtitle.Text=page switch{"downloads"=>"已完成的音频可断网播放；本地导入文件保持原位置。","queue"=>"默认列表循环；搜索结果中的合集默认使用首个分P。","stats"=>"按实际收听计时，次数与时长保存在这台电脑。","settings"=>"保存位置、使用说明和持续诊断。",_=>"完整下载音频后播放，保留喜欢的每一次聆听。"};
        DownloadPathLabel.Text=store.State.DownloadDirectory;
        List<(Track Track,string Badge,string Sub,bool Delete)> values=new();
        if(page=="search")values.AddRange(searchResults.Select(t=>(t,"B站 · "+t.LengthText,t.Author,false)));
        else if(page=="favorites")values.AddRange(store.State.Songs.Values.Where(d=>d.Favorite).OrderByDescending(d=>d.LastPlayed).Select(d=>(d.Track,$"{d.Plays}次 · {Span(d.Milliseconds)}",d.Track.Author,false)));
        else if(page=="history")foreach(var h in store.State.History.Take(200)){if(store.State.Songs.TryGetValue(h.Id,out var d))values.Add((d.Track,$"{h.At:MM-dd HH:mm} · {d.Plays}次",d.Track.Author,false));}
        else if(page=="downloads"){
            var cached=cache.Entries();SectionSubtitle.Text=$"已下载 {cached.Count} 首 · {MB(cached.Sum(d=>d.Bytes))}。更改目录可在设置中操作。";
            values.AddRange(cached.Select(d=>(d.Track,"已下载 · "+MB(d.Bytes),d.Track.Author,true)));
            values.AddRange(store.State.Songs.Values.Where(d=>d.Track.IsLocal).Select(d=>(d.Track,"本地文件 · "+d.Track.LengthText,d.Track.LocalPath,false)));
        }else if(page=="queue")values.AddRange(store.State.Queue.Select((t,n)=>(t,(n==store.State.Index?"当前条目 · ":"")+t.LengthText,t.Author,false)));
        else if(page=="stats"){
            long total=store.State.Songs.Values.Sum(d=>d.Milliseconds);string today=DateTime.Today.ToString("yyyy-MM-dd"),start=DateTime.Today.AddDays(-(((int)DateTime.Today.DayOfWeek+6)%7)).ToString("yyyy-MM-dd");
            TotalTime.Text=Span(total);TodayTime.Text="今日  "+Span(store.State.Daily.GetValueOrDefault(today));WeekTime.Text="本周  "+Span(store.State.Daily.Where(d=>string.CompareOrdinal(d.Key,start)>=0&&string.CompareOrdinal(d.Key,today)<=0).Sum(d=>d.Value));
            values.AddRange(store.State.Songs.Values.Where(d=>d.Milliseconds>0||d.Plays>0).OrderByDescending(d=>d.Plays).ThenByDescending(d=>d.Milliseconds).Take(100).Select(d=>(d.Track,$"{d.Plays}次 · {Span(d.Milliseconds)}",d.Track.Author,false)));
        }
        displayed=values.Select((v,n)=>new SongRow{Track=v.Track.Copy(),Position=n,Subtitle=v.Sub,Badge=v.Badge,DeleteVisibility=v.Delete?Visibility.Visible:Visibility.Collapsed,FavoriteLabel=store.State.Songs.TryGetValue(v.Track.Id,out var data)&&data.Favorite?"♥":"♡"}).ToList();
        Rows.ItemsSource=displayed;
        EmptyMessage.Visibility=displayed.Count==0&&page!="settings"?Visibility.Visible:Visibility.Collapsed;
        EmptyMessage.Text=page switch{"favorites"=>"播放时点击爱心，收藏会出现在这里。","history"=>"还没有听歌记录。","downloads"=>"选择一首在线歌曲完整下载，或从左侧导入本地音乐。","queue"=>"播放列表为空。","stats"=>"开始听歌后，这里会显示时长和播放次数。",_=>"搜索歌名、歌手，或导入一个 B站视频链接开始。"};
    }
    async Task Lookup(Func<CancellationToken,Task> work){
        lookup?.Cancel();var current=new CancellationTokenSource();lookup=current;
        SearchButton.IsEnabled=ImportButton.IsEnabled=false;
        try{await work(current.Token);}
        catch(OperationCanceledException){if(!current.IsCancellationRequested){App.Log.Add("请求超时","查询超过时限");Status("查询超时，请检查网络后重试。",true);}}
        catch(Exception error){App.Log.Add("查询失败",error.ToString());Status(DiagnosticLog.Clean(error.Message),true);}
        finally{if(lookup==current){SearchButton.IsEnabled=ImportButton.IsEnabled=true;lookup=null;}current.Dispose();}
    }
    async void SearchClick(object sender,RoutedEventArgs e){
        string key=QueryBox.Text.Trim();if(key.Length==0){Notify("请输入歌名或歌手。");return;}
        await Lookup(async ct=>{Status("正在搜索…");var result=await bili.Search(key,ct);ct.ThrowIfCancellationRequested();searchResults=result;page="search";RefreshLibrary();Status($"找到 {result.Count} 条结果。点击播放可按列表连播。");});
    }
    void QueryKeyDown(object sender,KeyEventArgs e){if(e.Key==Key.Enter){SearchClick(sender,e);e.Handled=true;}}
    async void ImportLink(object sender,RoutedEventArgs e){
        string text=QueryBox.Text.Trim();if(text.Length==0){Notify("请粘贴 B站链接或 BV号。");return;}
        await Lookup(async ct=>{
            Status("正在解析视频…");string id=await bili.Resolve(text,ct);var parts=await bili.Parts(id,ct);ct.ThrowIfCancellationRequested();
            int index=parts.Count==1?0:ChoosePart(parts);if(index>=0)StartQueue(parts,index);
        });
    }
    int ChoosePart(List<Track> parts){
        var dialog=new Window{Owner=this,Title="选择开始播放的分P",Width=540,Height=460,Background=(Brush)FindResource("Bg"),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var dock=new DockPanel{Margin=new Thickness(18)};
        var play=new Button{Content="从此分P开始连播",Margin=new Thickness(0,10,0,0)};DockPanel.SetDock(play,Dock.Bottom);dock.Children.Add(play);
        var list=new ListBox{ItemsSource=parts.Select((t,n)=>$"P{n+1} · {t.Title}").ToList(),SelectedIndex=0};dock.Children.Add(list);
        int selected=-1;play.Click+=(_,_)=>{selected=list.SelectedIndex;dialog.DialogResult=true;};list.MouseDoubleClick+=(_,_)=>{selected=list.SelectedIndex;dialog.DialogResult=true;};dialog.Content=dock;dialog.ShowDialog();return selected;
    }
    async void PlayRow(object sender,RoutedEventArgs e){if(sender is Button{DataContext:SongRow row})await PlayDisplayed(row);}
    async void RowsDoubleClick(object sender,MouseButtonEventArgs e){for(DependencyObject? element=e.OriginalSource as DependencyObject;element!=null;element=VisualTreeHelper.GetParent(element)){if(element is Button)return;}if(Rows.SelectedItem is SongRow row)await PlayDisplayed(row);}
    Task PlayDisplayed(SongRow row){if(page=="queue")return LoadIndex(row.Position);StartQueue(displayed.Select(r=>r.Track.Copy()).ToList(),row.Position);return Task.CompletedTask;}
    void StartQueue(List<Track> tracks,int selected){
        if(tracks.Count==0||selected<0)return;if(selected>=200){Notify("单个播放列表最多200条，请从前200条选择。");return;}
        lookup?.Cancel();Sample(false);Flush();
        store.State.Queue=tracks.Take(200).Select(t=>t.Copy()).ToList();SafeSave();_ = LoadIndex(selected);
    }
    void AppendRow(object sender,RoutedEventArgs e){
        if(sender is not Button{DataContext:SongRow row})return;
        if(store.State.Queue.Count>=200){Notify("播放列表已满（200条）。");return;}
        store.State.Queue.Add(row.Track.Copy());if(store.State.Index<0)store.State.Index=0;SafeSave();Status("已加入播放队列："+row.Title);if(page=="queue")RefreshLibrary();UpdatePlayerLabels();
    }
    async void FavoriteRow(object sender,RoutedEventArgs e){
        if(sender is not Button{DataContext:SongRow row})return;Track track=row.Track;
        if(!track.IsLocal&&track.Cid<=0){
            await Lookup(async ct=>{var parts=await bili.Parts(track.Bvid,ct);ct.ThrowIfCancellationRequested();track=parts[0];if(page=="search"&&row.Position<searchResults.Count)searchResults[row.Position]=track;ToggleFavorite(track);});
        }else ToggleFavorite(track);
    }
    void ToggleFavorite(Track track){var data=store.Get(track);data.Favorite=!data.Favorite;SafeSave();RefreshLibrary();UpdatePlayerLabels();}
    void FavoriteCurrent(object sender,RoutedEventArgs e){if(active!=null&&(active.IsLocal||active.Cid>0))ToggleFavorite(active);}
    void ImportLocal(object sender,RoutedEventArgs e){
        var dialog=new Microsoft.Win32.OpenFileDialog{Multiselect=true,Title="导入本地音乐或视频",Filter="音频与视频|*.mp3;*.m4a;*.aac;*.wav;*.flac;*.ogg;*.mp4;*.webm|所有文件|*.*"};
        if(dialog.ShowDialog(this)!=true)return;
        var tracks=dialog.FileNames.Take(200).Select(path=>new Track{LocalPath=path,Title=Path.GetFileNameWithoutExtension(path),Author="本地音乐"}).ToList();
        foreach(var track in tracks)store.Get(track);StartQueue(tracks,0);
    }
    void DeleteDownload(object sender,RoutedEventArgs e){
        if(sender is not Button{DataContext:SongRow row})return;
        if(active?.Id==row.Track.Id&&(playing||ready||fetching)){Notify("请先停止当前歌曲，再删除离线文件。");return;}
        if(MessageBox.Show(this,"删除这条离线音频？收藏、记录和统计会保留。","F1ower",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        if(!cache.Delete(row.Track))Notify("文件正在使用或无法删除。");RefreshLibrary();
    }
    void ChangeDownloadDirectory(object sender,RoutedEventArgs e){
        if(fetching){Notify("请先等待下载完成，或停止当前任务。");return;}
        var dialog=new Microsoft.Win32.OpenFolderDialog{Title="选择音频下载目录",InitialDirectory=cache.DirectoryPath};
        if(dialog.ShowDialog(this)!=true)return;
        try{var next=new AudioCache(dialog.FolderName,App.Log);store.State.DownloadDirectory=next.DirectoryPath;cache=next;SafeSave();RefreshLibrary();}catch(Exception error){Notify("目录不可用："+error.Message);}
    }
    void ConnectBili(object sender,RoutedEventArgs e){
        if(fetching){Notify("请先停止下载，再连接会话。");return;}
        lookup?.Cancel();var dialog=new BiliSessionWindow(active!=null&&!active.IsLocal?"https://www.bilibili.com/video/"+BiliClient.VideoId(active.Bvid)+"/":"https://www.bilibili.com/"){Owner=this};
        if(dialog.ShowDialog()==true&&dialog.Result!=null){dialog.Result.Apply(cookies);SessionVault.Save(App.DataRoot,dialog.Result);App.Log.Add("B站会话","已由用户连接并本机加密保存");Status("已连接B站会话，请重新搜索或播放。平台权限仍以B站返回为准。");}
    }
    void DisconnectBili(object sender,RoutedEventArgs e){
        if(fetching){Notify("请先停止下载。");return;}
        foreach(System.Net.Cookie cookie in cookies.GetAllCookies()){cookie.Expired=true;cookies.Add(cookie);}
        SessionVault.Delete(App.DataRoot);BiliClient.SessionConnected=false;BiliClient.Agent="F1ower/1.1 (Windows)";
        App.Log.Add("B站会话","已断开客户端会话");Status("会话已断开。浏览器窗口的登录状态可在B站页面自行退出。");
    }
    void OpenBiliPage(object sender,RoutedEventArgs e){string url=active!=null&&!active.IsLocal?"https://www.bilibili.com/video/"+BiliClient.VideoId(active.Bvid)+"/":"https://search.bilibili.com/all?keyword="+Uri.EscapeDataString(QueryBox.Text.Trim());try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch(Exception error){Notify(error.Message);}}
    void OpenDownloadDirectory(object sender,RoutedEventArgs e){try{Process.Start(new ProcessStartInfo(cache.DirectoryPath){UseShellExecute=true});}catch(Exception error){Notify(error.Message);}}
    void ShowDiagnostics(object sender,RoutedEventArgs e){
        string text=$"F1ower {typeof(App).Assembly.GetName().Version}\n{Environment.OSVersion}\n当前：{PlayerStatus.Text}\n\n"+App.Log.Read();
        var dialog=new Window{Owner=this,Title="F1ower 完整诊断",Width=780,Height=520,Background=(Brush)FindResource("Bg"),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var dock=new DockPanel{Margin=new Thickness(15)};var copy=new Button{Content="复制完整诊断"};DockPanel.SetDock(copy,Dock.Bottom);dock.Children.Add(copy);
        var box=new TextBox{Text=text,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};dock.Children.Add(box);
        copy.Click+=(_,_)=>{try{Clipboard.SetText(text);copy.Content="已复制";}catch(Exception error){Notify("复制失败："+error.Message);}};dialog.Content=dock;dialog.ShowDialog();
    }
    void WindowKeyDown(object sender,KeyEventArgs e){
        if(Keyboard.FocusedElement is TextBox)return;
        if(e.Key==Key.Space||e.Key==Key.MediaPlayPause){TogglePlayback();e.Handled=true;}
        else if(e.Key==Key.MediaNextTrack||(e.Key==Key.Right&&Keyboard.Modifiers.HasFlag(ModifierKeys.Control))){_ = Navigate(1,false);e.Handled=true;}
        else if(e.Key==Key.MediaPreviousTrack||(e.Key==Key.Left&&Keyboard.Modifiers.HasFlag(ModifierKeys.Control))){_ = Navigate(-1,false);e.Handled=true;}
    }
}

