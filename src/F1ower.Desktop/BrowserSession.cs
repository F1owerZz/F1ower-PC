using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using F1ower.Core;

namespace F1ower.Desktop;
public sealed class BrowserCookie {
    public string Name {get;set;}="";
    public string Value {get;set;}="";
    public string Domain {get;set;}="";
    public string Path {get;set;}="/";
    public bool Secure {get;set;}
    public bool HttpOnly {get;set;}
    public DateTime? Expires {get;set;}
}
public sealed class BrowserSession {
    public string Agent {get;set;}="";
    public List<BrowserCookie> Cookies {get;set;}=new();
    public static bool AllowedDomain(string domain){string d=domain.TrimStart('.');return d.Equals("bilibili.com",StringComparison.OrdinalIgnoreCase)||d.EndsWith(".bilibili.com",StringComparison.OrdinalIgnoreCase);}
    public void Apply(CookieContainer jar){
        foreach(Cookie old in jar.GetAllCookies()){old.Expired=true;jar.Add(old);}
        foreach(var c in Cookies){if(!AllowedDomain(c.Domain)||c.Name.Length==0)continue;try{var cookie=new Cookie(c.Name,c.Value,c.Path,c.Domain){Secure=c.Secure,HttpOnly=c.HttpOnly};if(c.Expires.HasValue)cookie.Expires=c.Expires.Value;jar.Add(cookie);}catch(CookieException){}}
        if(Agent.Length>0&&!Agent.Contains('\r')&&!Agent.Contains('\n'))BiliClient.Agent=Agent;
        BiliClient.SessionConnected=Cookies.Count>0;
    }
}
public static class SessionVault {
    [StructLayout(LayoutKind.Sequential)]struct Blob {public int Length;public IntPtr Data;}
    [DllImport("crypt32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CryptProtectData(ref Blob input,string? description,IntPtr entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob output);
    [DllImport("crypt32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CryptUnprotectData(ref Blob input,IntPtr description,IntPtr entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob output);
    [DllImport("kernel32.dll")]static extern IntPtr LocalFree(IntPtr memory);
    static byte[] Transform(byte[] bytes,bool encrypt){
        var input=new Blob{Length=bytes.Length,Data=Marshal.AllocHGlobal(bytes.Length)};Blob output=default;
        try{Marshal.Copy(bytes,0,input.Data,bytes.Length);bool ok=encrypt?CryptProtectData(ref input,"F1ower Bilibili session",IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out output):CryptUnprotectData(ref input,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out output);
            if(!ok)throw new Win32Exception(Marshal.GetLastWin32Error());byte[] result=new byte[output.Length];Marshal.Copy(output.Data,result,0,result.Length);return result;
        }finally{for(int n=0;n<bytes.Length;n++)Marshal.WriteByte(input.Data,n,0);Marshal.FreeHGlobal(input.Data);if(output.Data!=IntPtr.Zero)LocalFree(output.Data);}
    }
    public static void Save(string root,BrowserSession session){byte[] plain=JsonSerializer.SerializeToUtf8Bytes(session);try{byte[] protectedData=Transform(plain,true);string temp=System.IO.Path.Combine(root,"session.bin.tmp");File.WriteAllBytes(temp,protectedData);File.Move(temp,System.IO.Path.Combine(root,"session.bin"),true);}finally{Array.Clear(plain);}}
    public static BrowserSession? Load(string root){string path=System.IO.Path.Combine(root,"session.bin");if(!File.Exists(path))return null;byte[] plain=Transform(File.ReadAllBytes(path),false);try{return JsonSerializer.Deserialize<BrowserSession>(plain);}finally{Array.Clear(plain);}}
    public static void Delete(string root){File.Delete(System.IO.Path.Combine(root,"session.bin"));}
}
