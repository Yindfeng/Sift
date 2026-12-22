using System.Runtime.InteropServices;
using System.Text.Json;
using System.Security.Principal;
namespace Sift;

[ComVisible(true),Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IProgressGuard {
 void StartOperations();void FinishOperations(int result);
 void PreRenameItem(uint flags,IntPtr item,IntPtr name);void PostRenameItem(uint flags,IntPtr item,IntPtr name,int result,IntPtr dest);
 void PreMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name);void PostMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int result,IntPtr dest);
 void PreCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name);void PostCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int result,IntPtr dest);
 [PreserveSig]int PreDeleteItem(uint flags,IntPtr item);void PostDeleteItem(uint flags,IntPtr item,int result,IntPtr dest);
 void PreNewItem(uint flags,IntPtr folder,IntPtr name);void PostNewItem(uint flags,IntPtr folder,IntPtr name,IntPtr template,uint attr,int result,IntPtr dest);
 void UpdateProgress(uint total,uint sofar);void ResetTimer();void PauseTimer();void ResumeTimer();
}
[ComVisible(true),ClassInterface(ClassInterfaceType.None)]
public class ProgressGuard:IProgressGuard {
 public bool Recycled=false;
 public void StartOperations(){} public void FinishOperations(int result){}
 public void PreRenameItem(uint flags,IntPtr item,IntPtr name){} public void PostRenameItem(uint flags,IntPtr item,IntPtr name,int result,IntPtr dest){}
 public void PreMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name){} public void PostMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int result,IntPtr dest){}
 public void PreCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name){} public void PostCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int result,IntPtr dest){}
 public int PreDeleteItem(uint flags,IntPtr item)=>(flags&0x80)!=0?0:unchecked((int)0x80004004);
 public void PostDeleteItem(uint flags,IntPtr item,int result,IntPtr dest){Recycled=result>=0&&dest!=IntPtr.Zero;}
 public void PreNewItem(uint flags,IntPtr folder,IntPtr name){} public void PostNewItem(uint flags,IntPtr folder,IntPtr name,IntPtr template,uint attr,int result,IntPtr dest){}
 public void UpdateProgress(uint total,uint sofar){} public void ResetTimer(){} public void PauseTimer(){} public void ResumeTimer(){}
}
sealed class Recycle {
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
 static extern bool GetVolumeNameForVolumeMountPoint(string mount,System.Text.StringBuilder buffer,uint cap);
 [StructLayout(LayoutKind.Sequential)] struct BinInfo {public uint length;public long bytes,items;}
 [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern int SHQueryRecycleBin(string volume,ref BinInfo info);
 // SHQueryRecycleBin enumerates an entire volume. Only reuse its success within this
 // cleanup, for a short bounded interval. Every move still checks current policy and flags.
 readonly Dictionary<string,(long expires,int remaining)> checkedVolumes=new(StringComparer.OrdinalIgnoreCase);
 internal void CheckBin(string p,long size){
  var volume=new System.Text.StringBuilder(100);
  if(!GetVolumeNameForVolumeMountPoint(Path.GetPathRoot(p)!,volume,100))throw new IOException("卷信息不可用");
  var id=volume.ToString().Split('{')[1].Split('}')[0];
  using var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\{"+id+"}");
  if(key?.GetValue("NukeOnDelete") is int flag&&flag!=0 || key?.GetValue("MaxCapacity") is int cap&&size>=(long)cap*1024*1024/2)throw new IOException("回收站未开启或容量不足");
  if(checkedVolumes.TryGetValue(id,out var check)&&check.expires>Environment.TickCount64&&check.remaining>0){
   checkedVolumes[id]=(check.expires,check.remaining-1);
   return;
  }
  var info=new BinInfo{length=(uint)Marshal.SizeOf<BinInfo>()};
  if(SHQueryRecycleBin(Path.GetPathRoot(p)!,ref info)<0)throw new IOException("无法确认回收站状态");
  checkedVolumes[id]=(Environment.TickCount64+4000,31);
 }
 [ComImport,Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface IShellItem {}
 [DllImport("shell32.dll", CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
 static extern void SHCreateItemFromParsingName(string name,IntPtr context,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IShellItem item);
 [ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface IFileOperation {
  void Advise();void Unadvise();void SetOperationFlags(uint flags);void SetProgressMessage();void SetProgressDialog();void SetProperties();void SetOwnerWindow();
  void ApplyPropertiesToItem();void ApplyPropertiesToItems();void RenameItem();void RenameItems();void MoveItem();void MoveItems();void CopyItem();void CopyItems();
  void DeleteItem([MarshalAs(UnmanagedType.Interface)] IShellItem item, [MarshalAs(UnmanagedType.Interface)] IProgressGuard sink);
  void DeleteItems();void NewItem();void PerformOperations();
  void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)]out bool aborted);
 }
 public void Send(string p,long size,CancellationToken stop){
  CheckBin(p,size);
  if(new DriveInfo(Path.GetPathRoot(p)!).DriveType!=DriveType.Fixed)throw new IOException("仅允许本地固定盘");
  Guid iid=new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
  SHCreateItemFromParsingName(p,IntPtr.Zero,ref iid,out var item);
  var op=(IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09"))!)!;
  try{
   // FOFX_RECYCLEONDELETE, FOFX_EARLYFAILURE, FOFX_ADDUNDORECORD, FOF_NOERRORUI, FOF_SILENT, FOF_NOCONFIRMATION.
   op.SetOperationFlags(0x80000|0x100000|0x20000000|0x400|4|16|0x40|0x2000);
   var guard=new ProgressGuard();op.DeleteItem(item,guard);stop.ThrowIfCancellationRequested();op.PerformOperations(); op.GetAnyOperationsAborted(out bool aborted);
   if(aborted||!guard.Recycled||Path.Exists(p))throw new IOException("回收站未接收该项");
  }finally{Marshal.FinalReleaseComObject(op);Marshal.FinalReleaseComObject(item);}
 }
}
static class Store {
 public static string Home=>Path.Combine(Paths.Local,"Sift");
 public static string Exe=>Path.Combine(Home,"Sift.exe");
 static string Config=>Path.Combine(Home,"settings.json");
 public static string Logfile=>Path.Combine(Home,"history.log");
 public static Options Load(){
  if(!File.Exists(Config))return new Options(Enabled:false);
  var cfg=JsonSerializer.Deserialize<Options>(File.ReadAllText(Config))??throw new IOException("配置无法读取");
  cfg.Validate();return cfg;
 }
 public static void Log(string line){
  Directory.CreateDirectory(Home);
  if(File.Exists(Logfile)&&new FileInfo(Logfile).Length>2000000)File.Move(Logfile,Logfile+".1",true);
  File.AppendAllText(Logfile,$"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}\r\n");
 }
 public static string History()=>File.Exists(Logfile)?string.Join("\n",File.ReadLines(Logfile).TakeLast(300).Reverse()):"还没有清理记录。";
 public static void Save(Options o){
  o.Validate();
  Directory.CreateDirectory(Home);
  if(o.Enabled||o.Autostart)EnsureInstalled();
  var temp=Config+"."+Guid.NewGuid().ToString("N");
  File.WriteAllText(temp,JsonSerializer.Serialize(o,new JsonSerializerOptions{WriteIndented=true}));
  var prior=Load();
  try{
   if(o.Enabled||prior.Enabled)Scheduler.Apply(o);
   if(o.Autostart||prior.Autostart)Startup.Set(o.Autostart);
   File.Move(temp,Config,true);
  }catch{
   try{if(o.Enabled||prior.Enabled)Scheduler.Apply(prior);if(o.Autostart||prior.Autostart)Startup.Set(prior.Autostart);}catch{}
   throw;
  }
  Log(o.Enabled?"计划已开启  "+o.When:"自动清理已暂停");
 }
 public static void EnsureInstalled(){
  Directory.CreateDirectory(Home);
  if(!File.Exists(Exe)){
   var src=Environment.ProcessPath??throw new IOException("无法定位 Sift");
   if(!Path.GetFileName(src).Equals("Sift.exe",StringComparison.OrdinalIgnoreCase)&&!FileVersionInfo.GetVersionInfo(src).ProductName!.StartsWith("Sift"))throw new IOException("请使用发布版 Sift");
   var tmp=Path.Combine(Home,Guid.NewGuid()+".tmp");
   File.Copy(src,tmp);File.Move(tmp,Exe);
  }
 }
 public static int Weekly(){
  var o=Load();
  if(!o.Enabled){Log("计划已暂停，本次跳过。");return 0;}
  var eg=new Engine();
  var r=eg.Scan(o);
  Log($"每周检查  扫描 {r.Count} 个工作目录，跳过 {r.Skipped} 项，符合条件 {r.Items.Count} 项");
  foreach(var note in r.Notes)Log("跳过 "+note);
  var done=eg.Clean(o,r.Items,Log);
  Log($"计划完成  已移入回收站 {done.count} 项，{Engine.Size(done.sum)}");
  return done.count==r.Items.Count?0:2;
 }
}
static class Scheduler {
 const string Name="Sift - Codex Weekly Cleanup";
 static dynamic Folder(){
  dynamic svc=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
  svc.Connect();return svc;
 }
 public static string Next(){
  try{
   dynamic t=Folder().GetFolder(@"\").GetTask(Name);
   if(!t.Enabled)return "已暂停";
   DateTime at=t.NextRunTime;
   return at.Year>2000?"下次运行  "+at.ToString("MM 月 dd 日  HH:mm"):"等待调度";
  }catch{return "未启用任务";}
 }
 public static void Apply(Options o){
  dynamic svc=Folder(),folder=svc.GetFolder(@"\");
  dynamic? existing=null;
  try{existing=folder.GetTask(Name);}catch(COMException e)when((uint)e.HResult==0x80070002){}
  catch(FileNotFoundException){}
  if(existing!=null && !string.Equals((string)existing!.Definition.Actions.Item(1).Path,Store.Exe,StringComparison.OrdinalIgnoreCase))throw new IOException("发现同名的其他计划任务。");
  if(!o.Enabled){if(existing!=null)folder.DeleteTask(Name,0);return;}
  dynamic task=svc.NewTask(0);
  string user=WindowsIdentity.GetCurrent().Name;
  task.RegistrationInfo.Description="Sift · 按已启用的每周规则将缓存和已核验副本移到回收站。";
  task.RegistrationInfo.Author=user;
  task.Principal.UserId=user;task.Principal.LogonType=3;task.Principal.RunLevel=0;
  dynamic s=task.Settings;
  s.StartWhenAvailable=true;s.AllowDemandStart=true;s.DisallowStartIfOnBatteries=false;s.StopIfGoingOnBatteries=false;
  s.MultipleInstances=2;s.ExecutionTimeLimit="PT1H";s.Enabled=true;
  dynamic trig=task.Triggers.Create(3);
  var next=DateTime.Today.AddDays((o.Day-(int)DateTime.Today.DayOfWeek+7)%7).AddHours(o.Hour);
  if(next<=DateTime.Now)next=next.AddDays(7);
  trig.StartBoundary=next.ToString("yyyy-MM-dd'T'HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture);
  trig.DaysOfWeek=(short)(1<<o.Day);trig.WeeksInterval=(short)1;trig.Enabled=true;
  dynamic act=task.Actions.Create(0);act.Path=Store.Exe;act.Arguments="--weekly";act.WorkingDirectory=Store.Home;
  folder.RegisterTaskDefinition(Name,task,6,user,null,3,null);
 }
}
