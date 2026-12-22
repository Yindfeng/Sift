using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Text;
namespace Sift;
record Location(string From,string Path,string Role){
 public string Display=>From.Equals(Path,StringComparison.OrdinalIgnoreCase)?Path:$"{From}   →   {Path}";
}
static partial class Paths {
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr attrs,uint mode,uint flags,IntPtr template);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern uint GetFinalPathNameByHandle(SafeFileHandle file,StringBuilder buffer,uint size,uint flags);
 public static string? Physical(string dir){
  try{
   if(!IsLocal(dir)||!Directory.Exists(dir))return null;
   using var h=CreateFile(dir,0,7,IntPtr.Zero,3,0x02000000,IntPtr.Zero);
   if(h.IsInvalid)return null;
   var sb=new StringBuilder(32768);
   uint len=GetFinalPathNameByHandle(h,sb,(uint)sb.Capacity,0);
   if(len==0||len>=sb.Capacity)return null;
   string f=sb.ToString();
   if(f.StartsWith(@"\\?\"))f=f[4..];
   return IsLocal(f)?Path.TrimEndingDirectorySeparator(Path.GetFullPath(f)):null;
  }catch{return null;}
 }
 public static readonly string[] Meta={"codex_app_directory","codex_apps_server_info","codex_apps_tools","remote_plugin_catalog"};
 public static readonly Dictionary<string,string> Browser=new(StringComparer.OrdinalIgnoreCase){
  [@"Cache\Cache_Data"]="apphttp",[@"Cache\No_Vary_Search"]="apphttp",["Code Cache"]="appcode",["GPUCache"]="appgpu",["DawnGraphiteCache"]="appgpu",["DawnWebGPUCache"]="appgpu"
 };
 public static IEnumerable<string> CodexHomes(){
  foreach(var name in new[]{Environment.GetEnvironmentVariable("CODEX_HOME"),Environment.GetEnvironmentVariable("CODEX_HOME",EnvironmentVariableTarget.User),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex")})
   if(!string.IsNullOrEmpty(name)&&IsLocal(name))yield return name;
 }
 public static List<Location> Locations(Options cfg){
  var found=new List<Location>();
  void Add(string dir,string role){
   if(Physical(dir) is not string to)return;
   if(!found.Any(x=>x.Path.Equals(to,StringComparison.OrdinalIgnoreCase)&&x.Role==role))found.Add(new(dir,to,role));
  }
  foreach(var p in Roots(cfg))Add(p,"工作区");
  foreach(var home in CodexHomes().Distinct(StringComparer.OrdinalIgnoreCase))Add(Path.Combine(home,"cache"),"工具缓存");
  foreach(var p in CodexProfiles())Add(p,"桌面版");
  foreach(var p in cfg.CacheRoots.Where(IsLocal)){
   if(Meta.Any(n=>Directory.Exists(Path.Combine(p,n))))Add(p,"工具缓存");
   if(Browser.Keys.Any(n=>Directory.Exists(Path.Combine(p,n))))Add(p,"桌面版");
  }
  return found;
 }
 public static bool Danger(string path){
  var denied=new HashSet<string>(new[]{ "sessions","archived_sessions","generated_images","visualizations","auth","credentials",".git","local storage","session storage","network","secrets","cookies"},StringComparer.OrdinalIgnoreCase);
  return path.Split('\\').Any(denied.Contains);
 }
 public static IEnumerable<(string full,string id)> Caches(IEnumerable<Location> locs){
  var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var l in locs.Where(l=>l.Role!="工作区")){
   var names=l.Role=="工具缓存"?Meta.ToDictionary(k=>k,k=>"appmeta"):Browser;
   foreach(var (name,id) in names){
    var actual=Physical(Path.Combine(l.Path,name));
    if(actual!=null&&!Danger(actual)&&Path.GetFileName(actual).Equals(Path.GetFileName(name),StringComparison.OrdinalIgnoreCase)&&seen.Add(actual))yield return (actual,id);
   }
  }
 }
}
