using System;
using System.IO;
using System.ComponentModel;
using System.Threading;
using System.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

sealed class Child : IDisposable {
    [StructLayout(LayoutKind.Sequential)]
    struct Startup {
        public int size;
        public IntPtr reserved,desktop,title;
        public int x,y,w,h,cx,cy,fill,flags;
        public short show,count;
        public IntPtr data,input,output,error;
    }
    struct Handles { public IntPtr process,thread; public int pid,tid; }
    struct Security { public int size; public IntPtr descriptor; public int inherit; }
    struct Limits {
        public long procTime,jobTime;
        public int flags;
        public UIntPtr min,max;
        public int active;
        public UIntPtr affinity;
        public int priority,schedule;
        public ulong a,b,c,d,e,f;
        public UIntPtr mem,total,peak,peakTotal;
    }
    const string K="kernel32.dll";
    [DllImport(K,SetLastError=true)] static extern IntPtr CreateJobObject(IntPtr attr,string name);
    [DllImport(K,SetLastError=true)] static extern bool SetInformationJobObject(IntPtr job,int kind,ref Limits limits,int size);
    [DllImport(K,SetLastError=true)] static extern bool AssignProcessToJobObject(IntPtr job,IntPtr proc);
    [DllImport(K,SetLastError=true)] static extern bool CreatePipe(out IntPtr read,out IntPtr write,ref Security attr,int size);
    [DllImport(K,SetLastError=true)] static extern bool SetHandleInformation(IntPtr obj,int mask,int flags);
    [DllImport(K,CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcess(string exe,StringBuilder cmd,IntPtr pa,IntPtr ta,bool inherit,int flags,
        IntPtr env,string cwd,ref Startup startup,out Handles handles);
    [DllImport(K,SetLastError=true)] static extern uint ResumeThread(IntPtr thread);
    [DllImport(K)] static extern bool TerminateProcess(IntPtr proc,int code);
    [DllImport(K)] static extern int WaitForSingleObject(IntPtr proc,int ms);
    [DllImport(K)] static extern bool CloseHandle(IntPtr obj);
    IntPtr job,process;
    public int Pid {get;private set;}
    public bool Alive {get{return process!=IntPtr.Zero && WaitForSingleObject(process,0)==258;}}
    static void Check(bool ok){if(!ok) throw new Win32Exception();}
    static void Close(ref IntPtr h){if(h!=IntPtr.Zero) CloseHandle(h); h=IntPtr.Zero;}

    [DllImport(K,SetLastError=true)] static extern bool GetExitCodeProcess(IntPtr process,out uint code);
    public static void Reload(Action<string> log){
        using(var command=new Child(log,"reload -c frpc.toml")){
            if(WaitForSingleObject(command.process,15000)!=0)throw new TimeoutException("reload 超时");
            uint code;
            Check(GetExitCodeProcess(command.process,out code));
            if(code!=0)throw new InvalidOperationException("reload 退出码 "+code);
        }
    }
    public Child(Action<string> log):this(log,"-c frpc.toml"){}
    Child(Action<string> log,string args){
        IntPtr read=IntPtr.Zero,write=IntPtr.Zero;
        Handles pi=new Handles();
        try {
            job=CreateJobObject(IntPtr.Zero,null);
            Check(job!=IntPtr.Zero);
            Limits limits=new Limits{flags=0x2000}; // KILL_ON_JOB_CLOSE
            Check(SetInformationJobObject(job,9,ref limits,Marshal.SizeOf(limits)));
            Security attr=new Security{size=Marshal.SizeOf(typeof(Security)),inherit=1};
            Check(CreatePipe(out read,out write,ref attr,0));
            Check(SetHandleInformation(read,1,0));
            Startup si=new Startup{size=Marshal.SizeOf(typeof(Startup)),flags=0x100,output=write,error=write};
            string cwd=AppDomain.CurrentDomain.BaseDirectory;
            string exe=Path.Combine(cwd,"frpc.exe");
            // Keep the primary thread suspended until the job owns the process.
            Check(CreateProcess(exe,new StringBuilder("\""+exe+"\" "+args),IntPtr.Zero,IntPtr.Zero,
                true,0x08000004,IntPtr.Zero,cwd,ref si,out pi));
            process=pi.process;
            Pid=pi.pid;
            Check(AssignProcessToJobObject(job,process));
            Check(ResumeThread(pi.thread)!=uint.MaxValue);
            var handle=new SafeFileHandle(read,true);
            read=IntPtr.Zero;
            new Thread(delegate(){
                try {
                    using(var stream=new FileStream(handle,FileAccess.Read))
                    using(var reader=new StreamReader(stream,Encoding.UTF8)){
                        string line;
                        while((line=reader.ReadLine())!=null) log(line);
                    }
                } catch(IOException ex){log(ex.Message);}
            }){IsBackground=true}.Start();
        } catch {
            if(process!=IntPtr.Zero) TerminateProcess(process,1);
            Dispose();
            throw;
        } finally {Close(ref pi.thread);Close(ref read);Close(ref write);}
    }
    public void Dispose(){
        Close(ref job);
        if(process!=IntPtr.Zero) WaitForSingleObject(process,5000);
        Close(ref process);
    }
}
