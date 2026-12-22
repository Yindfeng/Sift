#if DEBUG
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
namespace Sift;
public partial class Desk {
 internal static int TestWindow(){
  using var log=new StreamWriter("window-tests.txt"){AutoFlush=true};
  void Check(bool ok,string label){
   if(!ok)throw new InvalidOperationException(label);
   log.WriteLine("PASS "+label);
  }
  var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
  var d=new Desk(false){ShowActivated=false,ShowInTaskbar=false,Left=-20000,Top=-20000,WindowStartupLocation=WindowStartupLocation.Manual};
  d.opts=new Options{Tray=true,DefaultRoots=false};
  app.MainWindow=d;
  d.AttachTray();
  void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
  bool success=false;
  app.Startup+=(_,_)=>{
   try{
    new WindowInteropHelper(d).EnsureHandle();
    Check(d.Park()&&d.tray!.Visible&&!d.IsVisible,"silent start in tray");
    d.Restore();
    Check(d.IsVisible&&!d.tray!.Visible,"restore removes tray icon");
    Click(d.MinimizeButton);
    Check(!d.IsVisible&&d.tray!.Visible,"minimize button parks in tray");
    d.Restore();
    d.WindowState=WindowState.Minimized;
    Check(!d.IsVisible&&d.tray!.Visible,"Windows minimize parks in tray");
    d.Restore();
    Check(d.IsVisible&&d.WindowState==WindowState.Normal&&!d.tray!.Visible,"restore after Windows minimize");
    d.opts=d.opts with{Tray=false};
    d.AttachTray();
    Click(d.MinimizeButton);
    Check(d.WindowState==WindowState.Minimized&&!d.tray!.Visible,"tray disabled uses taskbar");
    d.Restore();
    d.opts=d.opts with{Tray=true};
    d.AttachTray();
    d.Busy(true);
    Click(d.CloseButton);
    Check(!d.IsVisible&&d.exit.IsCancellationRequested&&!d.tray!.Visible,"close exits even while scanning");
    success=true;
   }catch(Exception ex){log.WriteLine(ex);app.Shutdown(1);}
  };
  int result=app.Run();
  return success?result:1;
 }
}
#endif
