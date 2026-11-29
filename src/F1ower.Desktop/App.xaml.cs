using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using F1ower.Core;

namespace F1ower.Desktop;
public partial class App:Application {
    Mutex? mutex;
    public static string DataRoot {get;private set;}="";
    public static DiagnosticLog Log {get;private set;}=null!;
    protected override void OnStartup(StartupEventArgs e){
        base.OnStartup(e);
        bool smoke=e.Args.Contains("--smoke-test");
        DataRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"F1ower");
        int data=Array.IndexOf(e.Args,"--data-dir");if(data>=0&&data+1<e.Args.Length)DataRoot=Path.GetFullPath(e.Args[data+1]);
        Directory.CreateDirectory(DataRoot);Log=new(DataRoot);Log.Add("启动","F1ower Windows "+typeof(App).Assembly.GetName().Version);
        if(!smoke){
            mutex=new Mutex(true,"Local\\F1ower-PC",out bool first);
            if(!first){MessageBox.Show("F1ower 已经在运行，请查看任务栏或系统托盘。","F1ower");Shutdown();return;}
        }
        DispatcherUnhandledException+=(s,args)=>{Log.Add("未处理异常",args.Exception.ToString());MessageBox.Show(DiagnosticLog.Clean(args.Exception.Message),"F1ower");args.Handled=true;};
        try{
            var window=new MainWindow(smoke);MainWindow=window;
            if(smoke){
                window.Loaded+=async(_,_)=>{
                    try{
                        await System.Threading.Tasks.Task.Delay(1000);
                        window.UpdateLayout();
                        var testSession=new BrowserSession{Agent="synthetic-test",Cookies=new(){new BrowserCookie{Name="probe",Value="synthetic-secret",Domain=".bilibili.com"}}};
                        SessionVault.Save(DataRoot,testSession);
                        if(SessionVault.Load(DataRoot)?.Cookies[0].Value!="synthetic-secret"||System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(DataRoot,"session.bin"))).Contains("synthetic-secret"))throw new Exception("Session protection failed");
                        var jar=new System.Net.CookieContainer();testSession.Apply(jar);
                        if(jar.GetCookieHeader(new Uri("https://example.com/")).Length!=0)throw new Exception("Cookie domain scope failed");
                        SessionVault.Delete(DataRoot);
                        if(window.ActualWidth<800||window.ActualHeight<500)throw new Exception("Window dimensions invalid");
                        if(window.FindName("Rows")==null||window.FindName("NextButton")==null||window.FindName("QueryBox")==null)throw new Exception("Required controls missing");
                        var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window);
                        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        using(var file=File.Create(Path.Combine(DataRoot,"ui-smoke.png")))encoder.Save(file);
                        File.WriteAllText(Path.Combine(DataRoot,"smoke-pass.txt"),"PASS: WPF startup, layout, controls and screenshot");
                        window.CloseForExit();Shutdown(0);
                    }catch(Exception error){Log.Add("UI测试失败",error.ToString());File.WriteAllText(Path.Combine(DataRoot,"smoke-failure.txt"),error.ToString());window.CloseForExit();Shutdown(1);}
                };
            }
            window.Show();
        }catch(Exception error){Log.Add("启动失败",error.ToString());if(smoke){File.WriteAllText(Path.Combine(DataRoot,"smoke-failure.txt"),error.ToString());Shutdown(1);}else{MessageBox.Show("启动失败："+DiagnosticLog.Clean(error.Message),"F1ower");Shutdown(1);}}
    }
    protected override void OnExit(ExitEventArgs e){mutex?.Dispose();base.OnExit(e);}
}

