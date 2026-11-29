using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace F1ower.Desktop;
public sealed class BiliSessionWindow:Window {
    readonly WebView2 web=new();readonly TextBlock hint=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(12)};
    public BrowserSession? Result {get;private set;}
    public BiliSessionWindow(string url){
        Title="连接B站 · 在官方页面登录或验证";Width=1000;Height=760;MinWidth=700;MinHeight=500;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var panel=new DockPanel();var header=new StackPanel{Background=new SolidColorBrush(Color.FromRgb(23,40,43))};DockPanel.SetDock(header,Dock.Top);
        hint.Text="这是B站官方网页。请自行完成登录或验证，再点击“连接并保存会话”。F1ower不读取密码；会话只在本机加密保存，用于正常访问B站内容。";header.Children.Add(hint);
        var controls=new StackPanel{Orientation=Orientation.Horizontal};var home=new Button{Content="B站首页"};var connect=new Button{Content="连接并保存会话",IsEnabled=false};var cancel=new Button{Content="取消"};var runtime=new Button{Content="微软WebView2安装页"};runtime.Click+=(_,_)=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://developer.microsoft.com/microsoft-edge/webview2/"){UseShellExecute=true});controls.Children.Add(home);controls.Children.Add(connect);controls.Children.Add(cancel);controls.Children.Add(runtime);header.Children.Add(controls);panel.Children.Add(header);panel.Children.Add(web);Content=panel;
        home.Click+=(_,_)=>{if(web.CoreWebView2!=null)web.CoreWebView2.Navigate("https://www.bilibili.com/");};cancel.Click+=(_,_)=>Close();
        connect.Click+=async(_,_)=>{
            try{connect.IsEnabled=false;var cookies=await web.CoreWebView2.CookieManager.GetCookiesAsync("https://www.bilibili.com/");var apiCookies=await web.CoreWebView2.CookieManager.GetCookiesAsync("https://api.bilibili.com/");
                var session=new BrowserSession{Agent=web.CoreWebView2.Settings.UserAgent};
                foreach(var c in cookies.Concat(apiCookies).DistinctBy(c=>(c.Name,c.Domain,c.Path)))if(BrowserSession.AllowedDomain(c.Domain))session.Cookies.Add(new(){Name=c.Name,Value=c.Value,Domain=c.Domain,Path=c.Path,Secure=c.IsSecure,HttpOnly=c.IsHttpOnly,Expires=c.IsSession?null:c.Expires});
                if(session.Cookies.Count==0){hint.Text="尚未取得B站会话，请等页面正常打开后再连接。";connect.IsEnabled=true;return;}Result=session;DialogResult=true;
            }catch(Exception error){hint.Text="读取会话失败："+error.GetType().Name;connect.IsEnabled=true;}
        };
        Loaded+=async(_,_)=>{
            try{var environment=await CoreWebView2Environment.CreateAsync(null,Path.Combine(App.DataRoot,"BiliBrowser"));await web.EnsureCoreWebView2Async(environment);
                web.CoreWebView2.Settings.AreDevToolsEnabled=false;web.CoreWebView2.Settings.IsPasswordAutosaveEnabled=false;
                web.CoreWebView2.NavigationStarting+=(_,args)=>{if(!Allowed(args.Uri)){args.Cancel=true;hint.Text="本窗口仅允许B站官方页面。请使用B站的扫码或短信登录方式。";}};
                web.CoreWebView2.NewWindowRequested+=(_,args)=>{args.Handled=true;if(Allowed(args.Uri))web.CoreWebView2.Navigate(args.Uri);};
                web.CoreWebView2.DownloadStarting+=(_,args)=>args.Cancel=true;
                web.CoreWebView2.Navigate(Allowed(url)?url:"https://www.bilibili.com/");connect.IsEnabled=true;
            }catch(Exception error){hint.Text="无法启动微软WebView2："+error.GetType().Name+"。请安装微软Edge WebView2 Runtime后重试；也可先用浏览器检查原视频。";}
        };
        Closed+=(_,_)=>web.Dispose();
    }
    static bool Allowed(string url)=>Uri.TryCreate(url,UriKind.Absolute,out var uri)&&uri.Scheme=="https"&&BrowserSession.AllowedDomain(uri.Host);
}
