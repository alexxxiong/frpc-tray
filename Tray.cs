using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Drawing;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Collections.Generic;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Win32;
[assembly:System.Reflection.AssemblyVersion("0.1.1.0")]
[assembly:System.Reflection.AssemblyFileVersion("0.1.1.0")]
[assembly:System.Reflection.AssemblyInformationalVersion("0.1.1")]
[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

class Settings {
    public int adminPort {get;set;}
    public string user {get;set;}
    public string password {get;set;}
    public int probePort {get;set;}
}
class Tray : ApplicationContext {
    const string Name="FrpcTray", Run=@"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Folder=Path.Combine(Root,"logs");
    static readonly SecurityIdentifier Sid=WindowsIdentity.GetCurrent().User;
    static readonly string Pipe=Name+"."+Sid.Value;
    static string Json(object value){return new JavaScriptSerializer{MaxJsonLength=int.MaxValue}.Serialize(value);}
    static string Error(string message){return Json(new {ok=false,error=message});}
    static int Output(string result){
        using(var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false))) output.WriteLine(result);
        return result.StartsWith("{\"ok\":true")?0:1;
    }
    [STAThread] static int Main(string[] args){
        if(args.Length>0){
            if(args[0].StartsWith("--")) args[0]=args[0].Substring(2);
            if(args.Length==1 && args[0]=="version")
                return Output(Json(new {ok=true,version=typeof(Tray).Assembly.GetName().Version.ToString(3)}));
            string result;
            try {
                using(var pipe=new NamedPipeClientStream(".",Pipe,PipeDirection.InOut,PipeOptions.None,TokenImpersonationLevel.Identification)){
                    pipe.Connect(1500);
                    var writer=new StreamWriter(pipe,new UTF8Encoding(false));
                    writer.WriteLine(string.Join(" ",args)); writer.Flush();
                    result=new StreamReader(pipe).ReadLine();
                    if(result==null) throw new IOException();
                }
            }catch(Exception){result=Error("托盘未运行或通信失败");}
            return Output(result);
        }
        bool created;
        using(var mutex=new Mutex(true,@"Global\FrpcTray",out created)){
            if(!created) return 0;
            Application.EnableVisualStyles();
            using(var app=new Tray()) Application.Run(app);
            GC.KeepAlive(mutex);
        }
        return 0;
    }

    readonly object gate=new object(), history=new object();
    readonly Queue<string> lines=new Queue<string>();
    long revision,shown=-1;
    string day="";
    volatile bool diskError,closing;
    void Log(string text){
        lock(history){
            var now=DateTime.Now;
            string line=now.ToString("HH:mm:ss")+" "+text;
            lines.Enqueue(line);
            if(lines.Count>2000) lines.Dequeue();
            revision++;
            try{
                string date=now.ToString("yyyy-MM-dd");
                if(day!=date){
                    Directory.CreateDirectory(Folder);
                    foreach(string path in Directory.GetFiles(Folder,"FrpcTray-????-??-??.log")){
                        DateTime old;
                        if(DateTime.TryParseExact(Path.GetFileNameWithoutExtension(path).Substring(9),"yyyy-MM-dd",
                            null,System.Globalization.DateTimeStyles.None,out old) && old<now.Date.AddDays(-6)) File.Delete(path);
                    }
                    day=date;
                }
                File.AppendAllText(Path.Combine(Folder,"FrpcTray-"+date+".log"),line+Environment.NewLine);
                diskError=false;
            }catch(Exception){diskError=true;}
        }
    }
    Child child;
    bool enabled=true;
    DateTime next,started;
    int delay=1;
    Settings config=new Settings();
    string configError="",health="";
    volatile string summary="启动中";
    volatile int color=1;
    void ReadConfig(){
        config=new Settings();configError="";
        try {
            string path=Path.Combine(Root,"frpc-tray.json");
            if(!File.Exists(path)) return;
            var s=new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(path));
            if(s.adminPort<0 || s.adminPort>65535 || s.probePort<0 || s.probePort>65535 ||
                (s.adminPort>0 && (string.IsNullOrEmpty(s.user)||string.IsNullOrEmpty(s.password)))) throw new FormatException();
            config=s;
        }catch(Exception){configError="托盘配置错误";Log(configError);}
    }
    string ApiStatus(){
        if(config.adminPort==0) throw new InvalidOperationException("未启用 Admin API");
        var req=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+config.adminPort+"/api/status");
        req.Proxy=null;req.AllowAutoRedirect=false;req.Timeout=req.ReadWriteTimeout=1200;
        req.Headers["Authorization"]="Basic "+Convert.ToBase64String(Encoding.UTF8.GetBytes(config.user+":"+config.password));
        using(var response=(HttpWebResponse)req.GetResponse()){
            if(response.StatusCode!=HttpStatusCode.OK) throw new IOException("HTTP "+(int)response.StatusCode);
            using(var reader=new StreamReader(response.GetResponseStream())) return reader.ReadToEnd();
        }
    }
    void Probe(){
        var info=new List<string>();
        bool good=configError=="";
        if(!good)info.Add(configError);
        if(config.adminPort>0){
            try {
                var groups=new JavaScriptSerializer().Deserialize<Dictionary<string,Dictionary<string,object>[]>>(ApiStatus());
                int total=0,running=0;
                foreach(var group in groups.Values) if(group!=null) foreach(var proxy in group){
                    total++;
                    if((string)proxy["status"]=="running")running++;
                }
                info.Add("代理 "+running+"/"+total);
                good &= total>0 && running==total;
            }catch(Exception){good=false;info.Add("API 异常");}
        }
        if(config.probePort>0){
            try{
                using(var tcp=new TcpClient()){
                    var op=tcp.BeginConnect(IPAddress.Loopback,config.probePort,null,null);
                    using(var wait=op.AsyncWaitHandle) if(!wait.WaitOne(800))throw new TimeoutException();
                    tcp.EndConnect(op);
                }
                info.Add("TCP 正常");
            }catch(Exception){good=false;info.Add("TCP 异常");}
        }
        health=info.Count==0?"仅进程":string.Join(" ",info);
        color=good?2:1;
    }
    void Halt(){
        if(child!=null){child.Dispose();child=null;}
    }
    void Retry(){
        next=DateTime.UtcNow.AddSeconds(delay);
        Log(delay+" 秒后重试");delay=Math.Min(30,delay*2);
    }
    DateTime check;
    void Tick(){
        var now=DateTime.UtcNow;
        if(child!=null && !child.Alive){
            Log("frpc 已退出");Halt();Retry();
        }
        if(enabled && child==null && now>=next){
            try{
                child=new Child(Log);started=now;check=DateTime.MinValue;
                Log("启动 frpc PID "+child.Pid);
            }catch(Exception ex){Log("启动失败 "+ex.Message);Retry();}
        }
        if(child==null){
            color=0;summary=enabled?"等待重启 "+Math.Max(0,(int)Math.Ceiling((next-now).TotalSeconds))+" 秒":"已停用";
        }else{
            if(now-started>=TimeSpan.FromSeconds(60))delay=1;
            if(now>=check){Probe();check=DateTime.UtcNow.AddSeconds(5);}
            summary="PID "+child.Pid+" "+health;
        }
        if(diskError){summary+=" 日志写入失败";if(color==2)color=1;}
    }
    string Command(string cmd){
        lock(gate){
            if(closing)return Error("正在退出");
            if(cmd=="logs" || cmd.StartsWith("logs ")){
                int n=100;
                if(cmd!="logs" && (!int.TryParse(cmd.Substring(5),out n)||n<1||n>2000))return Error("N 范围 1–2000");
                lock(history)return Json(new{ok=true,lines=lines.Skip(Math.Max(0,lines.Count-n)).ToArray()});
            }
            switch(cmd){
                case "stop":case "restart":case "start":
                    enabled=cmd!="stop";
                    if(cmd!="start")Halt();
                    ReadConfig();delay=1;next=DateTime.MinValue;Log(cmd);break;
                case "reload":
                    ReadConfig();check=DateTime.MinValue;
                    if(child==null || !child.Alive)return Error("frpc 未运行");
                    try{Child.Reload(Log);Log("reload 成功");}
                    catch(Exception ex){Log("reload 失败 "+ex.Message);return Error(ex.Message);}
                    break;
                case "status":break;
                default:return Error("--status | --reload | --restart | --start | --stop | --logs N");
            }
            Tick();
            return Json(new{ok=cmd=="status" || !enabled || child!=null,enabled=enabled,
                running=child!=null && child.Alive,pid=child==null?0:child.Pid,state=new[]{"red","yellow","green"}[color],summary=summary});
        }
    }
    void Listen(){
        var security=new PipeSecurity();
        security.SetAccessRuleProtection(true,false);
        security.AddAccessRule(new PipeAccessRule(Sid,PipeAccessRights.FullControl,AccessControlType.Allow));
        while(!closing)try{
            using(var pipe=new NamedPipeServerStream(Pipe,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.None,0,0,security)){
                pipe.WaitForConnection();
                string cmd=new StreamReader(pipe).ReadLine();
                if(cmd==null)continue;
                var writer=new StreamWriter(pipe,new UTF8Encoding(false));
                writer.WriteLine(Command(cmd));writer.Flush();
            }
        }catch(Exception ex){Log(ex.Message);Thread.Sleep(500);}
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr icon);
    static Icon Dot(Color c){
        using(var bmp=new Bitmap(32,32))
        using(var g=Graphics.FromImage(bmp))
        using(var brush=new SolidBrush(c)){
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.FillEllipse(Brushes.White,1,1,30,30);g.FillEllipse(brush,3,3,26,26);
            var h=bmp.GetHicon();
            try{return (Icon)Icon.FromHandle(h).Clone();}finally{DestroyIcon(h);}
        }
    }
    Icon[] icons={Dot(Color.Firebrick),Dot(Color.Goldenrod),Dot(Color.SeaGreen)};
    NotifyIcon tray=new NotifyIcon();
    Form window=new Form{Text="FrpcTray 实时日志",Width=900,Height=520};
    TextBox view=new TextBox{Multiline=true,ReadOnly=true,WordWrap=false,ScrollBars=ScrollBars.Both,Dock=DockStyle.Fill};
    TextBox filter=new TextBox{Width=150};
    CheckBox scroll=new CheckBox{Text="自动滚动",Checked=true};
    System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=500};
    void Guard(Action action){
        try{action();}catch(Exception ex){MessageBox.Show(ex.Message,Name);}
    }
    void ShowLogs(){window.Show();window.WindowState=FormWindowState.Normal;window.Activate();}
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern int SendMessage(IntPtr handle,int message,int w,int l);
    void Render(){
        if(!window.Visible)return;
        string[] copy;
        lock(history){if(shown==revision)return;shown=revision;copy=lines.ToArray();}
        int pos=view.SelectionStart,len=view.SelectionLength;
        int top=SendMessage(view.Handle,0xCE,0,0);
        view.Lines=copy.Where(x=>x.IndexOf(filter.Text,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
        if(scroll.Checked){view.Select(view.TextLength,0);view.ScrollToCaret();}
        else {
            view.Select(pos,len);
            SendMessage(view.Handle,0xB6,0,top-SendMessage(view.Handle,0xCE,0,0));
        }
    }
    Tray(){
        ReadConfig();
        var bar=new FlowLayoutPanel{Dock=DockStyle.Top,Height=38};
        bar.Controls.Add(new Label{Text="过滤",AutoSize=true});bar.Controls.Add(filter);bar.Controls.Add(scroll);
        filter.TextChanged+=delegate{shown=-1;Render();};
        scroll.CheckedChanged+=delegate{shown=-1;};
        Action<string,Action> button=(label,action)=>{
            var b=new Button{Text=label,AutoSize=true};b.Click+=delegate{Guard(action);};bar.Controls.Add(b);
        };
        button("清空",()=>{lock(history){lines.Clear();revision++;}Render();});
        button("复制",()=>{if(view.SelectionLength>0)view.Copy();else if(view.TextLength>0)Clipboard.SetText(view.Text);});
        button("日志目录",()=>Process.Start(Folder));
        window.Controls.Add(view);window.Controls.Add(bar);
        window.FormClosing+=(s,e)=>{if(!closing && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;window.Hide();}};
        var menu=new ContextMenuStrip();
        var status=menu.Items.Add(summary);status.Enabled=false;
        Action<string,Action> add=(label,action)=>menu.Items.Add(label,null,(s,e)=>Guard(action));
        Action<string> run=cmd=>ThreadPool.QueueUserWorkItem(delegate{
            string reply=Command(cmd);
            if(!reply.StartsWith("{\"ok\":true"))Log(reply);
        });
        add("启动",()=>run("start"));add("停止",()=>run("stop"));add("重启",()=>run("restart"));
        add("热加载 reload",()=>run("reload"));add("实时日志",ShowLogs);
        add("编辑 frpc.toml",()=>Process.Start("notepad.exe","\""+Path.Combine(Root,"frpc.toml")+"\""));
        add("编辑 frpc-tray.json",()=>Process.Start("notepad.exe","\""+Path.Combine(Root,"frpc-tray.json")+"\""));
        add("程序目录",()=>Process.Start(Root));add("日志目录",()=>Process.Start(Folder));
        var auto=new ToolStripMenuItem("登录时启动");
        string entry="\""+Application.ExecutablePath+"\"";
        menu.Opening+=delegate{auto.Checked=object.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\"+Run,Name,null),entry);};
        auto.Click+=delegate{Guard(()=>{
            using(var key=Registry.CurrentUser.CreateSubKey(Run)){
                if(auto.Checked)key.DeleteValue(Name,false);else key.SetValue(Name,entry);
            }
        });};
        menu.Items.Add(auto);add("退出",ExitThread);
        tray.ContextMenuStrip=menu;tray.DoubleClick+=delegate{ShowLogs();};
        tray.Icon=icons[1];tray.Visible=true;
        timer.Tick+=delegate{
            status.Text=summary;tray.Text=Name+" "+summary;
            if(tray.Icon!=icons[color])tray.Icon=icons[color];Render();
        };
        timer.Start();
        new Thread(Listen){IsBackground=true}.Start();
        new Thread(delegate(){
            while(!closing){
                lock(gate){if(!closing)Tick();}
                Thread.Sleep(400);
            }
        }){IsBackground=true}.Start();
    }
    protected override void ExitThreadCore(){
        closing=true;timer.Stop();tray.Visible=false;
        lock(gate)Halt();
        window.Dispose();tray.Dispose();foreach(var icon in icons)icon.Dispose();
        base.ExitThreadCore();
    }
}
