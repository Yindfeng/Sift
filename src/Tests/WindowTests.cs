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
  var d=new Desk(false,testing:true){ShowActivated=false,Left=-20000,Top=-20000,WindowStartupLocation=WindowStartupLocation.Manual};
  d.opts=new Options{Tray=true,DefaultRoots=false};
  app.MainWindow=d;
  d.AttachTray();
  void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
  bool success=false;
  app.Startup+=async (_,_)=>{
   try{
    new WindowInteropHelper(d).EnsureHandle();
    Check(d.Park()&&d.tray!.Visible&&!d.IsVisible,"silent start in tray");
    d.Restore();
    Check(d.IsVisible&&!d.tray!.Visible,"restore removes tray icon");
    Click(d.MinimizeButton);
    Check(d.IsVisible&&d.ShowInTaskbar&&d.WindowState==WindowState.Minimized&&d.tray!.Visible,"minimize keeps taskbar and tray");
    d.Restore();
    d.WindowState=WindowState.Minimized;
    Check(d.IsVisible&&d.ShowInTaskbar&&d.tray!.Visible,"Windows minimize keeps taskbar and tray");
    d.Restore();
    Check(d.IsVisible&&d.WindowState==WindowState.Normal&&!d.tray!.Visible,"restore after Windows minimize");
    d.opts=d.opts with{Tray=false};
    d.AttachTray();
    Click(d.MinimizeButton);
    Check(d.WindowState==WindowState.Minimized&&!d.tray!.Visible,"tray disabled uses taskbar");
    d.Restore();
    d.opts=d.opts with{Tray=true};
    d.AttachTray();
    Check(d.scanning==null,"restoring a window does not trigger another scan");
    d.Width=392;d.Height=340;d.UpdateLayout();
    Check(d.ResizeMode==ResizeMode.CanResize&&d.ChartPanel.Visibility==Visibility.Collapsed&&d.Grip.IsVisible,"resizable compact layout");
    d.Width=810;d.Height=520;d.UpdateLayout();
    Check(d.ChartPanel.IsVisible,"wide layout restores chart");
    Click(d.MaxButton);
    Check(d.WindowState==WindowState.Maximized&&!d.Grip.IsVisible,"maximize");
    Click(d.MaxButton);
    Check(d.WindowState==WindowState.Normal&&d.Grip.IsVisible,"restore normal size");
    var a=new Item(@"D:\Sample\2025-01-05\test\work\cache","npm",1024,"a");
    var b=new Item(@"D:\Sample\2025-01-05\test\work\tmp.png","png",2048,"b");
    var c=b with {Full=b.Full+"2"};
    d.ShowReport(new Result{Items=[a,b]});
    await d.scanGate.WaitAsync();
    var running=d.Scan();
    Check(d.scanning!=null&&d.Rows.IsEnabled&&d.SaveBtn.IsEnabled&&d.Queue.IsEnabled&&d.Ranking.IsEnabled&&d.TypeFilter.IsEnabled&&d.CleanBtn.IsEnabled,"controls enabled while updating");
    d.Rows.SelectedItems.Remove(a);d.Rows.SelectedItems.Add(b);
    d.ShowReport(new Result{Items=[a,b,c]});
    Check(d.Rows.SelectedItems.Count==1&&d.Rows.SelectedItems.Contains(b),"latest choices survive refresh");
    Click(d.Ranking);
    Check(!d.queue&&d.RankScroll.IsVisible,"browse folders during scan");
    Click(d.Queue);
    Click(d.ScanBtn);await running;
    Check(d.scanning==null&&d.report!.Items.Count==3&&d.Status.Text=="已取消","cancel keeps current list");
    var old=d.Scan();var newer=d.Scan();await old;
    Check(d.scanning!=null,"superseded scan cannot reset newer controls");
    d.CancelScan();await newer;
    d.scanGate.Release();
    using(var clean=new CancellationTokenSource()){
     d.cleaning=clean;d.Busy(true);
     d.ShowCleanupProgress(new CleanupStep(2,100,"核验",a,1000,4000));
     Check(d.Status.Text.Contains("2/100")&&d.Status.Text.Contains("npm")&&d.ScanBtn.IsEnabled,"live cleanup progress");
     Click(d.ScanBtn);
     Check(clean.IsCancellationRequested&&!d.exit.IsCancellationRequested&&!d.ScanBtn.IsEnabled,"stop cleanup without exit");
     d.cleaning=null;d.Busy(false);
    }
    _=d.Scan();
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
