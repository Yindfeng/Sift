using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
namespace Sift;
static class Program {
 const string LockName=@"Local\Sift.Cleanup.72f8ec04";
 public static T Locked<T>(Func<T> fn){
  using var mutex=new Mutex(false,LockName);
  try{ if(!mutex.WaitOne(TimeSpan.FromSeconds(8)))throw new IOException("另一个清理任务正在运行，请稍后重试。"); }
  catch(AbandonedMutexException){}
  try{return fn();}finally{mutex.ReleaseMutex();}
 }
 [STAThread] public static int Main(string[] args){
  try{
   if(args.Length==1&&args[0]=="--weekly")return Locked(Store.Weekly);
   if(args.Length==1&&args[0]=="--install"){
    if(!String.Equals(Environment.ProcessPath,Store.Exe,StringComparison.OrdinalIgnoreCase))return 4;
    return Locked(()=>{Store.Save(File.Exists(Path.Combine(Store.Home,"settings.json"))?Store.Load():new Options());return 0;});
   }
   if(args.Length==1&&args[0]=="--pause")return Locked(()=>{Store.Save(Store.Load() with {Enabled=false});return 0;});
#if DEBUG
   if(args.Length==1&&args[0]=="--test")return Tests.Run();
   if(args.Length==1&&args[0]=="--test-window")return Desk.TestWindow();
   if(args.Length==1&&args[0]=="--scanpreview")return new Application().Run(new Desk(true,true));
   if(args.Length==1&&args[0]=="--render")return new Application().Run(new Desk(true));
#endif
   if(args.Length>0&&!(args.Length==1&&args[0]=="--tray"))return 4;
   Directory.CreateDirectory(Store.Home);
   return Host.Run(args.Length==1);
  }catch(Exception ex){
   if(args.Length==0)MessageBox.Show(ex.Message,"Sift");
   else try{Store.Log("执行出错 "+ex);}catch{}
   return 1;
  }
 }
}
public partial class Desk:Window {
 readonly Engine engine=new();
 Options opts;
 Review review=new(true,false);
 static readonly string ManualPath=Path.Combine(Store.Home,"manual.json");
 void ReadManual(){
  try{if(File.Exists(ManualPath))review=System.Text.Json.JsonSerializer.Deserialize<Review>(File.ReadAllText(ManualPath));}
  catch{review=new(false,false);}
  review=review with {Manual=true};
  Immediate.IsChecked=review.IgnoreAge;Fragments.IsChecked=review.Downloads;
 }
 async void ReviewChanged(object sender,RoutedEventArgs e){
  review=new(Immediate.IsChecked==true,Fragments.IsChecked==true);
  string? message=null;
  try{
   var tmp=ManualPath+"."+Guid.NewGuid().ToString("N");
   File.WriteAllText(tmp,System.Text.Json.JsonSerializer.Serialize(review));
   File.Move(tmp,ManualPath,true);
  }catch{message="仅本次生效";}
  await Scan(message);
 }
 void ToggleAll(object sender,RoutedEventArgs e){
  if(Rows.SelectedItems.Count==Rows.Items.Count)Rows.UnselectAll();else Rows.SelectAll();
 }
 bool busy,queue=true;
 readonly CancellationTokenSource exit=new();
 readonly HashSet<Item> excluded=new();
 string longStatus="",shortStatus="";
 Result? report;
 string? filter;
 Button? choice;
 static readonly int[] cc={7,14,21,30,60,90},mm={14,21,30,60,90};
 static Brush ColorOf(string code)=>new BrushConverter().ConvertFromString(code) as Brush??Brushes.White;
 [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
 static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int length);
 #if DEBUG
 bool mockList;
 void Capture(string name){
  UpdateLayout();
  var elem=(FrameworkElement)Content;
  var target=new RenderTargetBitmap((int)elem.ActualWidth,(int)elem.ActualHeight,96,96,PixelFormats.Pbgra32);
  target.Render(elem);
  var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(target));
  using var output=File.Create(name+".png");png.Save(output);
 }
 async Task ScanEmptyPreview(){
  var now=Scan();
  await Task.Delay(250);Capture("refreshCurrent");await now;
 }
 async Task ScanPreview(){
  var initial=Scan();
  await Task.Delay(190);Capture("starting");
  await initial;await Task.Delay(270);Capture("ready");
  await ScanEmptyPreview();
  mockList=true;
  await Scan();await Task.Delay(360);
  if(Rows.Items.Count>1)Rows.SelectedItems.Remove(Rows.Items[1]);
  var was=Rows.SelectedItems.Cast<Item>().ToArray();
  var retry=Scan();
  await Task.Delay(280);Capture("refreshing");
  bool kept=Rows.SelectedItems.Cast<Item>().SequenceEqual(was);
  await retry;await Task.Delay(190);Capture("refreshed");
  File.WriteAllText("refresh-check.txt",$"before={was.Length} during={kept} after={Rows.SelectedItems.Cast<Item>().SequenceEqual(was)}");
  Close();
 }
#endif
 public Desk(bool preview,bool scanPreview=false,bool testing=false){
  InitializeComponent();usePreview=!preview&&!testing;ConfigureWindow(usePreview);opts=Store.Load();ReadManual();SetControls();InitPlaceholder();
  SourceInitialized+=(_,_)=>{
   IntPtr h=new System.Windows.Interop.WindowInteropHelper(this).Handle;
   var source=System.Windows.Interop.HwndSource.FromHwnd(h);
   if(source?.CompositionTarget!=null)source.CompositionTarget.BackgroundColor=Color.FromRgb(25,27,38);
   int dark=1,corner=2;
   DwmSetWindowAttribute(h,20,ref dark,4); DwmSetWindowAttribute(h,33,ref corner,4);
  };
  SizeChanged+=(_,_)=>Adapt();
  if(preview){ShowInTaskbar=false;Left=-20000;Top=-20000;WindowStartupLocation=WindowStartupLocation.Manual;}
  Loaded+=async (_,_)=>{
#if DEBUG
   if(testing)return;
   if(scanPreview){await ScanPreview();return;}
#endif
   await Scan();
#if DEBUG
   if(preview){
    if(Rows.SelectedItems.Cast<Item>().Any(x=>!x.Suggested))throw new Exception("Review-only item selected");
    await Task.Delay(390);Capture("dashboard");Page(Setup);ShowTab(GeneralTab);Capture("general");ShowTab(CategoryTab);Capture("categories");ShowTab(PathTab);Capture("paths");Page(Back);Width=392;await Task.Delay(250);Capture("small");Close();return;
   }
#endif
  };
  Closing+=(_,_)=>exit.Cancel();
 }
 void Adapt(){
  bool small=ActualWidth<680;
  ChartPanel.Visibility=small?Visibility.Collapsed:Visibility.Visible;
  LeftColumn.Width=small?new GridLength(0):new GridLength(48,GridUnitType.Star);
  NextRun.Visibility=Visibility.Collapsed;
  Status.MaxWidth=Math.Max(56,ActualWidth-314);
  if(!busy&&scanning==null&&report!=null)Status.Text=small?shortStatus:longStatus;
  if(small&&filter!=null){filter=null;Populate();}
 }
 void Drag(object sender,System.Windows.Input.MouseButtonEventArgs e){
  if(e.OriginalSource is DependencyObject s){
   for(var p=s;p!=null && p!=sender;p=VisualTreeHelper.GetParent(p))if(p is Button)return;
  }
  if(e.ClickCount==2)WindowState=WindowState==WindowState.Normal?WindowState.Maximized:WindowState.Normal;
  else if(e.LeftButton==System.Windows.Input.MouseButtonState.Pressed)DragMove();
 }
 void Quit(object s,RoutedEventArgs e)=>Close();
 void Minimize(object s,RoutedEventArgs e){
  WindowState=WindowState.Minimized;
 }
 void Keys(object s,System.Windows.Input.KeyEventArgs e){
  if(e.Key==System.Windows.Input.Key.Escape){if(Picker.IsOpen)Picker.IsOpen=false;else if(!HomePanel.IsVisible)Page(Back);else if(busy)StopCleaning();else CancelScan();}
  if(e.Key==System.Windows.Input.Key.F5&&!busy&&scanning==null&&HomePanel.IsVisible)_=Scan();
 }
 void GoSettings(object s,RoutedEventArgs e)=>Page(Setup);
 void Navigate(object s,RoutedEventArgs e)=>Page(s);
 void Page(object s){
  bool home=s==Back;
  HomePanel.Visibility=Logo.Visibility=Status.Visibility=home?Visibility.Visible:Visibility.Collapsed;
  ScanBtn.Visibility=home||busy||scanning!=null?Visibility.Visible:Visibility.Collapsed;
  Back.Visibility=home?Visibility.Collapsed:Visibility.Visible;
  RulesPanel.Visibility=s==Setup?Visibility.Visible:Visibility.Collapsed;
  LogPanel.Visibility=s==Journal?Visibility.Visible:Visibility.Collapsed;
  Heading.Text=home?"Sift":s==Setup?"设置":"记录";
  if(s==Journal){try{History.Text=string.Join("\n",Store.History().Split('\n').Where(x=>!x.Contains("准备移至")&&!x.Contains("每周检查")).Select(x=>{
    if(x.Length<21)return x;
    var title=x[21..].Trim();
    if(title.StartsWith("跳过 "))title="跳过  ·  "+title.Split(" · ").Last();
    if(title.StartsWith("已移入回收站"))title="已回收  ·  "+Path.GetFileName(title.Split("  保留 ")[0]);
    return x[5..16].Replace("-","/")+"      "+title.Replace("计划完成  已移入回收站","每周清理   ").Replace("计划已开启  ","已启用   ");
   }).Distinct());History.ScrollToHome();}catch(Exception ex){History.Text=ex.Message;}}
  if(s==Setup)SetControls();
 }
 void SetControls(){
  On.IsChecked=opts.Enabled;
  SetChoice(Week,opts.Day);SetChoice(Hour,opts.Hour);SetChoice(CacheAge,opts.CacheDays);SetChoice(MediaAge,opts.MediaDays);
  Timing.Text=opts.Enabled?opts.When:"已暂停";NextRun.Text=opts.Enabled?Scheduler.Next():"";
  Schedule.ToolTip=NextRun.Text+"   点击调整计划";
  InitSettings();
 }
 string Label(Button b,int v)=>b==Week?"周"+"日一二三四五六"[v]:b==Hour?$"{v:00}:00":$"保留 {v} 天";
 void SetChoice(Button b,int v){b.Content=Label(b,v)+"  ▾";b.Tag=v;}
 int[] Values(Button b)=>b==Week?Enumerable.Range(0,7).ToArray():b==Hour?Enumerable.Range(0,24).ToArray():b==CacheAge?cc:mm;
 void Choose(object s,RoutedEventArgs e){
  choice=(Button)s;var values=Values(choice);
  Choices.ItemsSource=values.Select(v=>Label(choice,v)).ToArray();
  Choices.SelectedIndex=Array.IndexOf(values,(int)choice.Tag);
  Picker.PlacementTarget=choice;Picker.IsOpen=true;Choices.ScrollIntoView(Choices.SelectedItem);Choices.Focus();
 }
 void Picked(object s,System.Windows.Input.MouseButtonEventArgs e)=>Accept();
 void PickKey(object s,System.Windows.Input.KeyEventArgs e){
  if(e.Key==System.Windows.Input.Key.Enter)Accept();
  if(e.Key==System.Windows.Input.Key.Escape)Picker.IsOpen=false;
 }
 void Accept(){
  if(choice==TypeFilter&&Choices.SelectedIndex>=0){Remember();selectedKind=filterIds[Choices.SelectedIndex];Picker.IsOpen=false;BindItems();return;}
  if(choice!=null && Choices.SelectedIndex>=0)SetChoice(choice,Values(choice)[Choices.SelectedIndex]);
  Picker.IsOpen=false;
 }
 void Info(object s,RoutedEventArgs e)=>MessageBox.Show(this,"只检查日期 / 会话 / work 以及已识别的 Codex 缓存。目录联接按真实路径合并。\n\n新识别的单份媒体、模型、压缩包和项目依赖需自己选择。清理可能影响项目复用，请查看完整路径。\n\n每周任务只处理启用每周开关的类型。应用缓存须退出 Codex 后清理。移到回收站后仍占用磁盘。","Sift");
 void Reveal(object s,RoutedEventArgs e){
  if(((Button)s).DataContext is FolderReading f && Directory.Exists(f.Full))Open("explorer.exe",f.Full);
 }
 void InitPlaceholder(){
  var shade=ColorOf("#2B3040");
  for(int i=0;i<13;i++)Bars.Children.Add(new Border{Background=shade,CornerRadius=new CornerRadius(5),Margin=new Thickness(2,0,2,0)});
  foreach(int width in new[]{103,78,126,85,108}){
   var row=new DockPanel{Height=44};
   var dot=new Border{Width=15,Height=15,CornerRadius=new CornerRadius(8),Background=shade,Margin=new Thickness(0,0,13,0)};
   var number=new Border{Width=49,Height=9,Background=shade,CornerRadius=new CornerRadius(4)};
   DockPanel.SetDock(number,Dock.Right);
   row.Children.Add(dot);row.Children.Add(number);
   var name=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left};
   name.Children.Add(new Border{Width=width,Height=10,CornerRadius=new CornerRadius(4),Background=shade,HorizontalAlignment=HorizontalAlignment.Left});
   name.Children.Add(new Border{Width=width*.71,Height=6,CornerRadius=new CornerRadius(3),Background=shade,Margin=new Thickness(0,6,0,0),HorizontalAlignment=HorizontalAlignment.Left,Opacity=.67});
   row.Children.Add(name);GhostRows.Children.Add(row);
  }
  Queue.Content="待清理  —";Queue.Background=ColorOf("#30394F");
 }
 void ShowActivity(bool active){
  if(!SystemParameters.ClientAreaAnimation){
   Activity.Opacity=active?.85:0;
   return;
  }
  if(active){
   var glide=new DoubleAnimation(-.69,.69,TimeSpan.FromMilliseconds(1380)){RepeatBehavior=RepeatBehavior.Forever};
   Glide.BeginAnimation(TranslateTransform.XProperty,glide);
  }else {var current=Glide.X;Glide.BeginAnimation(TranslateTransform.XProperty,null);Glide.X=current;}
  Activity.BeginAnimation(OpacityProperty,new DoubleAnimation(active?1:0,TimeSpan.FromMilliseconds(active?130:85)));
 }
 void Busy(bool b){
  busy=b;SaveBtn.IsEnabled=Rows.IsEnabled=Immediate.IsEnabled=Fragments.IsEnabled=Queue.IsEnabled=Ranking.IsEnabled=ChartPanel.IsEnabled=!b;
  TypeFilter.IsEnabled=!b;RefreshControls();
 }
 void Selected(object s,SelectionChangedEventArgs e){
  if(rebinding)return;
  All.Content=Rows.SelectedItems.Count>0&&Rows.SelectedItems.Count==Rows.Items.Count?"取消全选":"全选";
  CleanBtn.IsEnabled=!busy&&Rows.SelectedItems.Count>0;
  int count=Rows.SelectedItems.Count;
  CleanBtn.Content=count==0?"移入回收站":$"移入回收站  {Engine.Size(Rows.SelectedItems.Cast<Item>().Sum(x=>x.Bytes))}";
  CleanBtn.ToolTip=$"已选 {count} / {Rows.Items.Count} 项，确认后可还原";
 }
 void ShowList(object s,RoutedEventArgs e){queue=s==Queue;filter=null;Populate();}
 void Populate(){
  var r=report;
  RankScroll.Visibility=queue?Visibility.Collapsed:Visibility.Visible;
  Rows.Visibility=queue?Visibility.Visible:Visibility.Collapsed;
  Quick.Visibility=CleanBtn.Visibility=queue?Visibility.Visible:Visibility.Collapsed;
  Ranking.Content=filter==null?"目录":filter[5..].Replace("-","/")+"  ×";
  if(r==null)return;
  Queue.Content="待清理  "+Engine.Size(Rows.Items.Cast<Item>().Sum(i=>i.Bytes));
  Queue.ToolTip="候选合计 "+Engine.Size(r.Sum)+" · 仅处理勾选项";
  var active=ColorOf("#30394F");var inactive=ColorOf("#ADB5C8");
  Ranking.Background=queue?Brushes.Transparent:active;Ranking.Foreground=queue?inactive:Brushes.White;
  Queue.Background=queue?active:Brushes.Transparent;Queue.Foreground=queue?Brushes.White:r.Sum>0?ColorOf("#65DEBF"):inactive;
  var folders=r.Folders.Where(f=>f.Bytes>0&&(filter==null||f.Stamp==filter)).OrderByDescending(f=>f.Bytes).ToList();
  if(Ranks.ItemsSource is not IEnumerable<FolderReading> oldFolders || !oldFolders.SequenceEqual(folders)){Ranks.ItemsSource=folders;RankScroll.ScrollToTop();}
  Empty.Visibility=(queue?r.Items.Count:folders.Count)==0?Visibility.Visible:Visibility.Collapsed;
  Empty.Text=queue?(review.IgnoreAge?"暂无待清理项":"暂无到期项目"):"暂无目录";
  foreach(Border b in Bars.Children)b.Opacity=filter==null||filter==(string)b.Tag?1:.42;
 }
 void Plot(Result r){
  Used.Text=Engine.Size(r.Total);Totals.Text=$"{r.Count} 个目录";
  var volumes=r.Folders.Select(f=>f.Drive).Distinct().Order().ToArray();
  string first=volumes.FirstOrDefault()??"C";
  DriveA.Text=first+":";DriveB.Text=volumes.Length==2?volumes[1]+":":"其他";
  OtherDrive.Visibility=volumes.Length>1?Visibility.Visible:Visibility.Collapsed;
  var primary=r.Folders.Where(f=>f.Drive==first).Sum(f=>f.Bytes);
  CSize.Text=Engine.Size(primary);DSize.Text=Engine.Size(r.Total-primary);
  var days=r.Folders.Where(f=>f.Bytes>0).GroupBy(f=>f.Stamp).OrderBy(x=>x.Key).ToList();
  Bars.Children.Clear();
  if(days.Count==0){FirstDay.Text=LastDay.Text="";return;}
  FirstDay.Text=days.First().First().Date;LastDay.Text=days.Last().First().Date;
  var max=(double)days.Max(g=>g.Sum(f=>f.Bytes));
  foreach(var day in days){
   long total=day.Sum(f=>f.Bytes),c=day.Where(f=>f.Drive==first).Sum(f=>f.Bytes),d=total-c;
   var col=new Border{CornerRadius=new CornerRadius(5),Background=ColorOf("#303241"),Margin=new Thickness(2,0,2,0),Tag=day.Key,Cursor=System.Windows.Input.Cursors.Hand,
    ToolTip=$"{day.Key}   ·   {day.Count()} 个目录\n{DriveA.Text}  {Engine.Size(c)}     {DriveB.Text}  {Engine.Size(d)}\n点击查看当天的目录"};
   ToolTipService.SetInitialShowDelay(col,250);
   var fill=new Border{VerticalAlignment=VerticalAlignment.Bottom,CornerRadius=new CornerRadius(5)};
   double frac=(double)c/total;
   var brush=new LinearGradientBrush{StartPoint=new Point(0,1),EndPoint=new Point(0,0)};
   var green=System.Windows.Media.Color.FromRgb(87,213,190);var blue=System.Windows.Media.Color.FromRgb(105,158,255);
   brush.GradientStops.Add(new GradientStop(green,frac));brush.GradientStops.Add(new GradientStop(blue,frac));
   fill.Background=c==0?ColorOf("#699EFF"):d==0?ColorOf("#57D5BE"):brush;
   col.Child=fill;col.SizeChanged+=(_,_)=>fill.Height=Math.Max(2,col.ActualHeight*total/max);
   col.MouseEnter+=(_,_)=>{Range.Text=day.First().Date+"   "+Engine.Size(total);col.Background=ColorOf("#444963");};
   col.MouseLeave+=(_,_)=>{Range.Text="";col.Background=ColorOf("#303241");};
   col.MouseLeftButtonDown+=(_,_)=>{queue=false;filter=filter==day.Key?null:day.Key;Populate();};
   Bars.Children.Add(col);
  }
 }
 async void Clean(object s,RoutedEventArgs e){
  var picked=Rows.SelectedItems.Cast<Item>().ToArray();if(picked.Length==0)return;
  var details=string.Join("\n",picked.GroupBy(x=>x.Kind).Select(g=>$"{g.Key}   {Engine.Size(g.Sum(i=>i.Bytes))}"));
  if(MessageBox.Show(this,$"将所选 {picked.Length} 组（{Engine.Size(picked.Sum(x=>x.Bytes))}）移到回收站？\n\n{details}\n\n单份文件和依赖可能仍被项目引用。可从回收站还原。","确认清理",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
  CancelScan();
  using var active=CancellationTokenSource.CreateLinkedTokenSource(exit.Token);
  cleaning=active;Busy(true);Status.Text="检查范围…";Status.ToolTip="Esc 停止清理";
  var moved=new HashSet<Item>();
  var cfg=opts;var mode=review;
  var source=new TaskCompletionSource<(int count,long sum)>(TaskCreationOptions.RunContinuationsAsynchronously);
  var elapsed=Stopwatch.StartNew();
  long lastUpdate=-100;
  void Notify(CleanupStep step){
   // Record actual moves even if the user cancels during a shell operation.
   if(step.Phase=="已回收"&&step.Entry!=null)moved.Add(step.Entry);
   long now=elapsed.ElapsedMilliseconds;
   if(now-Interlocked.Read(ref lastUpdate)<90&&step.Files>0&&step.Checked<step.Files)return;
   Interlocked.Exchange(ref lastUpdate,now);
   Dispatcher.BeginInvoke(()=>{
    if(cleaning!=active||active.IsCancellationRequested)return;
    ShowCleanupProgress(step);
   });
  }
  var t=new Thread(()=>{
   try{source.SetResult(Program.Locked(()=>engine.Clean(cfg,picked,Store.Log,mode,active.Token,Notify)));}
   catch(Exception ex){source.SetException(ex);}
  });
  t.SetApartmentState(ApartmentState.STA);t.Start();
  string msg;
  try{
   var done=await source.Task;
   msg=active.IsCancellationRequested?$"已停止 · 已回收 {done.count} 项":$"已回收 {Engine.Size(done.sum)} · 跳过 {picked.Length-done.count}";
  }catch(Exception ex){msg=ex.Message;}
  if(exit.IsCancellationRequested)return;
  cleaning=null;
  if(report!=null&&moved.Count>0){
   Remember();
   report.Items.RemoveAll(moved.Contains);
   BindItems();
  }
  Busy(false);
  if(active.IsCancellationRequested)EndStatus(msg,"已保留未处理的项目 · F5 刷新");
  else await Scan(msg);
 }
 CancellationTokenSource? cleaning;
 void StopCleaning(){
  if(cleaning==null||cleaning.IsCancellationRequested)return;
  cleaning.Cancel();ScanBtn.IsEnabled=false;
  Status.Text="正在停止…";
  Status.ToolTip="已交给 Windows 的移动操作结束后停止";
 }
 void ShowCleanupProgress(CleanupStep step){
  string pos=$"{step.Position}/{step.Total}";
  string files=step.Files>0?$" · {step.Checked:N0}/{step.Files:N0}":"";
  string kind=step.Entry?.Kind??"";
  Status.Text=ActualWidth<470?(step.Files>0?$"核验 {100L*step.Checked/step.Files}%":pos):ActualWidth<680?$"{step.Phase} {pos}":$"{step.Phase} {pos}  {kind}{files}".TrimEnd();
  Status.ToolTip=$"{step.Phase} {pos}  {kind}{files}\n{step.Entry?.Full}\nEsc 停止清理";
 }
 void Save(object s,RoutedEventArgs e){
  try{
   var cfg=EditOptions();
   Program.Locked(()=>{Store.Save(cfg);return 0;});opts=cfg;SetControls();if(tray!=null)AttachTray();Page(Back);
   _=Scan("已保存");
  }catch(Exception ex){MessageBox.Show(this,ex.Message,"无法保存");}
 }
 void OpenBin(object s,RoutedEventArgs e)=>Open("explorer.exe","shell:RecycleBinFolder");
 void Logs(object s,RoutedEventArgs e)=>Open("notepad.exe",Store.Logfile);
 void Open(string app,string arg){
  try{var p=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,app)){UseShellExecute=true};if(app=="explorer.exe")p.FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),app);p.ArgumentList.Add(arg);Process.Start(p);}catch(Exception ex){Status.Text=ex.Message;}
 }
}
