using System.Windows;
using Forms=System.Windows.Forms;
using Microsoft.Win32;
namespace Sift;
static class Startup {
 const string Run=@"Software\Microsoft\Windows\CurrentVersion\Run";
 public static string Command=>"\""+Store.Exe+"\" --tray";
 public static void Set(bool on){
  using var key=Registry.CurrentUser.CreateSubKey(Run);
  var existing=key.GetValue("Sift") as string;
  if(existing!=null&&!string.Equals(existing,Command,StringComparison.OrdinalIgnoreCase))throw new IOException("发现其他同名启动项，未覆盖。");
  if(on)key.SetValue("Sift",Command);else key.DeleteValue("Sift",false);
 }
 public static bool Active(){using var key=Registry.CurrentUser.OpenSubKey(Run);return key?.GetValue("Sift") as string==Command;}
}
static class Host {
 public static int Run(bool quiet){
  using var first=new Mutex(true,@"Local\Sift.Window.2bd8d",out bool own);
  using var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Sift.Open.2bd8d");
  if(!own){if(!quiet)signal.Set();return 0;}
  var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
  var desk=new Desk(false);
  app.MainWindow=desk;
  var listener=ThreadPool.RegisterWaitForSingleObject(signal,(_,_)=>app.Dispatcher.BeginInvoke(()=>desk.Restore()),null,Timeout.Infinite,false);
  desk.AttachTray();
  if(!quiet||!desk.TrayReady)desk.Show();
  else new System.Windows.Interop.WindowInteropHelper(desk).EnsureHandle();
  int rc=app.Run();
  listener.Unregister(null);
  return rc;
 }
}
public partial class Desk {
 Forms.NotifyIcon? tray;
 bool leaving;
 public bool TrayReady=>tray?.Visible==true;
 public void Restore(){
  bool wasVisible=IsVisible;
  ShowInTaskbar=true;Show();if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
  Activate();Focus();
  if(!wasVisible&&!busy&&report!=null&&HomePanel.IsVisible)_=Scan();
 }
 public void AttachTray(){
  if(tray==null){
   var menu=new Forms.ContextMenuStrip{ShowImageMargin=false};
   menu.Items.Add("打开 Sift",null,(_,_)=>Restore());
   menu.Items.Add("扫描",null,(_,_)=>{bool was=IsVisible;Restore();Page(Back);if(!busy&&(was||report!=null))_=Scan();});
   menu.Items.Add("设置",null,(_,_)=>{Restore();Page(Setup);});
   menu.Items.Add("回收站",null,(_,_)=>Open("explorer.exe","shell:RecycleBinFolder"));
   menu.Items.Add(new Forms.ToolStripSeparator());
   menu.Items.Add("退出 Sift",null,(_,_)=>{if(busy){Restore();Status.Text="请等待当前操作完成";return;}leaving=true;Close();});
   tray=new Forms.NotifyIcon{Text="Sift · 工作区清理",Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)??System.Drawing.SystemIcons.Application,ContextMenuStrip=menu};
   tray.MouseClick+=(_,e)=>{if(e.Button==Forms.MouseButtons.Left)Restore();};
   Closing+=(_,e)=>{
    if(!leaving&&TrayReady){e.Cancel=true;Hide();}
   };
   Application.Current.SessionEnding+=(_,_)=>{leaving=true;busy=false;};
   Closed+=(_,_)=>{tray.Visible=false;tray.Dispose();menu.Dispose();Application.Current.Shutdown();};
  }
  tray.Visible=opts.Tray;
  CloseButton.ToolTip=opts.Tray?"隐藏到托盘":"关闭";
 }
}
