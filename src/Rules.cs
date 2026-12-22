global using System;
global using System.Collections.Generic;
global using System.Linq;
global using System.Threading;
global using System.Threading.Tasks;
using System.Text.RegularExpressions;
namespace Sift;
record Rule(string Id,string Title,string Group,string Note,bool Auto=false,bool Legacy=false);
static class Catalog {
 public static readonly Rule[] All=[
  new("npm","npm","开发缓存","只匹配 npm-cache 内标准缓存结构",true,true),
  new("webpack","webpack","开发缓存","只匹配 node_modules 内的 webpack 缓存包",true,true),
  new("py","Python 字节码","开发缓存","仅含 .pyc / .pyo 的 __pycache__",true),
  new("node","node_modules","开发缓存","可重装依赖，须有项目清单和锁文件。清理后需重新安装。"),
  new("appmeta","Codex 目录缓存","应用缓存","工具与插件目录索引，不处理会话、凭据或正在使用的缓存",true),
  new("apphttp","Codex 网页缓存","应用缓存","Cache_Data 和查询缓存，须退出 Codex",true),
  new("appcode","Codex 代码缓存","应用缓存","仅 Code Cache，须退出 Codex",true),
  new("appgpu","Codex 图形缓存","应用缓存","GPUCache 与 Dawn 缓存，须退出 Codex",true),
  new("dframes","帧图副本","媒体副本","校验生成记录与整组内容，保留一份",true,true),
  new("dpcm","转写音频副本","媒体副本","校验转写脚本、记录与 PCM 内容，保留一份",true,true),
  new("frames","单份帧序列","临时媒体","帧目录中的编号图像，可能是唯一一份。"),
  new("png","临时 PNG","临时媒体","临时文件名、预览图或临时子目录"),
  new("jpg","临时 JPG / WebP","临时媒体","临时文件名、缩略图或临时子目录"),
  new("wav","临时 WAV","临时媒体","临时目录、提取音频或工作脚本记录"),
  new("mp3","临时 MP3","临时媒体","临时目录、提取音频或工作脚本记录"),
  new("pcm","临时 PCM","临时媒体","生成的原始转写音频"),
  new("video","FFmpeg 中间视频","临时媒体","临时片段、预览、转码或拼接中间文件"),
  new("fflog","FFmpeg 辅助文件","临时媒体","两遍编码日志和 mbtree",true),
  new("archive","已解压的压缩包","文件核对","ZIP、TAR、TAR.GZ、TGZ 逐项验证解压文件"),
  new("model","重复 AI 模型","文件核对","按大小与 SHA-256 比对 ONNX、GGUF、模型权重等"),
  new("duplicate","其他重复文件","文件核对","逐份比对内容并保留一份。请确认项目没有引用副本。"),
  new("parts","下载分片","文件核对","校验分片与完整文件中对应字节，支持额外指定完整文件")
 ];
 public static readonly Dictionary<string,Rule> ById=All.ToDictionary(x=>x.Id);
 public static bool Media(string id)=>id is "dframes" or "dpcm" or "frames" or "png" or "jpg" or "wav" or "mp3" or "pcm" or "video" or "model" or "duplicate";
}
record Options(bool Enabled=false,int Day=0,int Hour=20,int CacheDays=7,int MediaDays=14,bool Cache=true,bool Media=true) {
 public Dictionary<string,int> Rules{get;init;}=new();
 public string[] Roots{get;init;}=[];
 public string[] CacheRoots{get;init;}=[];
 public string[] Packages{get;init;}=[];
 public bool Autostart{get;init;}
 public bool Tray{get;init;}=true;
 public bool DefaultRoots{get;init;}=true;
 public int Mode(string id){
  var rule=Catalog.ById[id];
  int m=Rules.TryGetValue(id,out var v)?v:rule.Legacy?(Catalog.Media(id)?Media:Cache)?2:0:1;
  return rule.Auto?m:Math.Min(m,1);
 }
 [System.Text.Json.Serialization.JsonIgnore] public string When=>$"每周{"日一二三四五六"[Day]}  {Hour:00}:00";
 public void Validate(){
  if(Day is <0 or >6||Hour is <0 or >23||CacheDays is <1 or >365||MediaDays is <1 or >365||Rules==null||Roots==null||CacheRoots==null||Packages==null||Rules.Values.Any(m=>m is <0 or >2))throw new InvalidDataException("请检查设置与保留期限。");
 }
}
readonly record struct Review(bool IgnoreAge=false,bool Downloads=false,[property:System.Text.Json.Serialization.JsonIgnore]bool Manual=true);
record Item(string Full,string Id,long Bytes,string Signature,string? Keeper=null,string? Members=null) {
 public string Size=>Engine.Size(Bytes);
 public string Kind=>Catalog.ById[Id].Title;
 public bool Suggested=>Catalog.ById[Id].Legacy||Id is "py" or "fflog" or "parts";
 public string Label=>Id=="parts"?$"下载分片 · {Members?.Split('|').Length} 个":Id.StartsWith("app")||Id is "node" or "py" or "dframes" or "npm" or "webpack"?Kind:Kind+" · "+Path.GetFileName(Full);
 public string Location{
  get{
   var path=Full.Split('\\');
   int i=Array.FindIndex(path,s=>Regex.IsMatch(s,@"^\d{4}-\d\d-\d\d$"));
   if(i<0||i+1>=path.Length)return Full;
   string suffix=i>0&&path[i-1].Equals("Outputs",StringComparison.OrdinalIgnoreCase)?" · Outputs":"";
   string leaf=Id is "node" or "py"?Path.GetFileName(Path.GetDirectoryName(Full))??"":"";
   return $"{path[0]}   {path[i][5..].Replace('-','/')}   {path[i+1]}{suffix}"+(leaf!=""&&leaf!="work"?" / "+leaf:"");
  }
 }
 public string Detail=>Full+(Members==null?"":"\n"+string.Join("\n",Members.Split('|').Take(3))+"\n…")+(Keeper==null?"":"\n保留  "+Keeper)+"\n"+Catalog.ById[Id].Note;
}
record FolderReading(string Full, long Bytes,string? ActualStamp=null) {
 public string Stamp=>ActualStamp??Directory.GetParent(Full)!.Parent!.Name;
 public string Date=>Stamp[5..].Replace("-","/");
 public string Caption=>ActualStamp!=null?"Codex · "+Path.GetFileName(Full):Directory.GetParent(Full)!.Name+(Full.Contains(@"\Outputs\",StringComparison.OrdinalIgnoreCase)?" · Outputs":"");
 public string Drive=>Full[..1].ToUpperInvariant();
 public string Size=>Engine.Size(Bytes);
 public string Color=>Drive=="C"?"#57D5BE":"#709FFF";
 public string Tint=>Drive=="C"?"#204443":"#273A58";
}
static partial class Paths {
 public static string Local=>Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
 public static string[] Roots(Options opt){
  var defaults=new[]{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Codex"),
   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),@"Documents\Codex"),
   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),@".codex\workspaces")};
  return opt.Roots.Concat(opt.DefaultRoots?defaults:[]).Where(IsLocal).Select(Path.GetFullPath).Select(Path.TrimEndingDirectorySeparator).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
 }
 public static bool IsLocal(string path)=>!string.IsNullOrWhiteSpace(path)&&Path.IsPathFullyQualified(path)&&path.Length>3&&path[1]==':'&&path[2]=='\\'&&new DriveInfo(path[..3]).DriveType==DriveType.Fixed;
 public static string[] CodexProfiles(){
  var list=new List<string>{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Codex"),Path.Combine(Local,"Codex")};
  string apps=Path.Combine(Local,"Packages");
  if(Directory.Exists(apps))try{
   list.AddRange(Directory.EnumerateDirectories(apps,"OpenAI.Codex_*").Select(p=>Path.Combine(p,@"LocalCache\Roaming\Codex")));
  }catch(IOException){}catch(UnauthorizedAccessException){}
  return list.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
 }
 public static bool CodexOpen(){
  try{return Process.GetProcessesByName("Codex").Length!=0;}catch{return true;}
 }
}
