using System.Windows;
using System.Windows.Automation;
namespace Sift;
public partial class Desk {
 CancellationTokenSource? scanning;
 readonly SemaphoreSlim scanGate=new(1,1);
 ScanSnapshot? latest;
 bool usePreview;
 void RefreshControls(){
  bool running=scanning!=null||busy;
  ScanBtn.IsEnabled=cleaning?.IsCancellationRequested!=true;
  ScanBtn.Content=running?"\uE71A":"\uE72C";
  ScanBtn.ToolTip=busy?"停止清理  Esc":running?"取消扫描  Esc":"重新扫描  F5";
  AutomationProperties.SetName(ScanBtn,busy?"停止清理":running?"取消扫描":"重新扫描");
  ScanBtn.Visibility=HomePanel.Visibility==Visibility.Visible||running?Visibility.Visible:Visibility.Collapsed;
  ShowActivity(busy||running);
  All.IsEnabled=!busy&&Rows.Items.Count>0;
  CleanBtn.IsEnabled=!busy&&Rows.SelectedItems.Count>0;
  Fragments.IsEnabled=!busy&&opts.Mode("parts")>0;
 }
 void ShowReport(Result r){
  // Capture the user's latest choices, including changes made during the scan.
  Remember();
  bool redraw=report==null||report.Count!=r.Count||!report.Folders.SequenceEqual(r.Folders);
  report=r;
  var live=r.Items.ToHashSet();
  included.IntersectWith(live);excluded.IntersectWith(live);
  GhostRows.Visibility=Visibility.Collapsed;
  if(filter!=null&&!r.Folders.Any(f=>f.Stamp==filter&&f.Bytes>0))filter=null;
  if(redraw)Plot(r);
  BindItems();
  RefreshControls();
  if(RulesPanel.IsVisible&&activeTab==PathTab)DrawPaths();
 }
 void EndStatus(string message,string detail){
  longStatus=shortStatus=message;
  Status.Text=message;Status.ToolTip=detail;
  GhostRows.Visibility=Visibility.Collapsed;
  if(report==null){Empty.Text=message+" · 按 F5 重试";Empty.Visibility=Visibility.Visible;}
 }
 void CancelScan(){
  var active=scanning;
  if(active==null)return;
  scanning=null;
  active.Cancel();
  EndStatus("已取消",report==null?"重新扫描  F5":"仍显示上次结果");
  RefreshControls();
 }
 async Task Scan(string? msg=null){
  if(busy||exit.IsCancellationRequested)return;
  scanning?.Cancel();
  using var active=CancellationTokenSource.CreateLinkedTokenSource(exit.Token);
  scanning=active;
  var stop=active.Token;
  var cfg=opts;var mode=review;
  bool Current()=>scanning==active&&!stop.IsCancellationRequested;
  void Stage(string phase){
   if(!Current())return;
   Status.Text=report==null||ActualWidth<520?phase:phase+" · 上次结果";
   Status.ToolTip=latest==null?"Esc 取消扫描":$"上次扫描  {latest.Saved:MM-dd HH:mm}  ·  Esc 取消";
  }
  RefreshControls();
  Stage("扫描中");
  if(report==null){Empty.Visibility=Visibility.Collapsed;GhostRows.Visibility=Visibility.Visible;}
  try{
   await scanGate.WaitAsync(stop);
   try{
    var prior=latest;
    bool load=usePreview&&report==null;
    var (key,cache)=await Task.Run(()=>{
     string k=ScanSnapshot.Identity(cfg,mode);
     return (k,prior?.Key==k?prior:load?ScanSnapshot.Load(k):null);
    },stop);
    if(!Current())return;
    if(report==null&&cache!=null){
     latest=cache;
     ShowReport(cache.Report);
     Stage("更新中");
    }
    var timer=Stopwatch.StartNew();
    var index=new ScanIndex();
    var r=await Task.Run(()=>engine.Scan(cfg,mode,stop,cache?.Index??prior?.Index,index,
      phase=>Dispatcher.BeginInvoke(()=>Stage(phase))),stop);
    if(!Current())return;
#if DEBUG
    if(mockList){
     r.Items.Clear();
     foreach(var sample in new[]{("0.pcm",203126105L),("1.pcm",65231104L),("2.pcm",17860134L)})
      r.Items.Add(new(@"C:\Samples\2026-12-20\demo\work\"+sample.Item1,"dpcm",sample.Item2,"mock",@"D:\Samples\demo"));
    }
#endif
    var snapshot=new ScanSnapshot(key,DateTime.Now,r,index);
    ShowReport(r);
    latest=snapshot;
    shortStatus=msg==null?snapshot.Saved.ToString("HH:mm"):"已完成";
    longStatus=msg??shortStatus;
    Status.Text=ActualWidth<680?shortStatus:longStatus;
    Status.ToolTip=$"{msg??"最近扫描"}  ·  {timer.Elapsed.TotalSeconds:0.0} 秒  ·  {Engine.Size(r.Total)}  ·  跳过 {r.Skipped} 项"+"\n"+string.Join("\n",r.Notes);
    scanning=null;RefreshControls();
    if(usePreview)await Task.Run(()=>snapshot.Save(stop));
   }finally{scanGate.Release();}
  }catch(OperationCanceledException)when(stop.IsCancellationRequested){}
  catch(Exception ex){if(Current())EndStatus("扫描未完成",ex.Message);}
  finally{if(scanning==active){scanning=null;RefreshControls();}}
 }
 async void Refresh(object s,RoutedEventArgs e){
  if(busy)StopCleaning();else if(scanning!=null)CancelScan();else await Scan();
 }
}
