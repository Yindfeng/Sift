global using System.IO;
global using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Globalization;
namespace Sift;

record CleanupStep(int Position,int Total,string Phase,Item? Entry=null,int Checked=0,int Files=0);
class Result {
 public List<FolderReading> Folders=new();
 public int Count,Skipped;
 public Dictionary<string,long> CacheSizes=new(StringComparer.OrdinalIgnoreCase);
 public long AppSize;public bool AppBusy;
 public long Total;
 public List<Location> Locations=new();
 public List<Item> Items=new();
 public List<string> Notes=new();
 public long Sum=>Items.Sum(x=>x.Bytes);
 public void Skip(string s){Skipped++; if(Notes.Count<15)Notes.Add(s);}
}
class Tree(string path) {
 public string Path=path;
 public Dictionary<string,FileInfo> Files=new(StringComparer.OrdinalIgnoreCase);
 public HashSet<string> Dirs=new(StringComparer.OrdinalIgnoreCase);
 public long Size;
 Dictionary<string,List<KeyValuePair<string,FileInfo>>>? pyDirs;
 public List<KeyValuePair<string,FileInfo>> PyFiles(string rel){
  pyDirs??=Files.Where(f=>f.Key.Contains(@"__pycache__\",StringComparison.OrdinalIgnoreCase))
   .GroupBy(f=>System.IO.Path.GetDirectoryName(f.Key)!,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.ToList(),StringComparer.OrdinalIgnoreCase);
  return pyDirs.GetValueOrDefault(rel)??[];
 }
 public DateTime Latest;
 public void Read(DirectoryInfo d,string prefix="",CancellationToken stop=default){
  stop.ThrowIfCancellationRequested();
  if((d.Attributes & FileAttributes.ReparsePoint)!=0) throw new IOException("含目录联接");
  Latest=Latest>d.LastWriteTimeUtc?Latest:d.LastWriteTimeUtc;
  foreach(var f in d.EnumerateFileSystemInfos()){
   if((f.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)throw new IOException("含链接或离线文件");
   stop.ThrowIfCancellationRequested();
   string rel=prefix+f.Name;
   if(f is DirectoryInfo sub){
    if(sub.Name.Equals("outputs",StringComparison.OrdinalIgnoreCase) || sub.Name.Equals(".codex",StringComparison.OrdinalIgnoreCase))throw new IOException("嵌套保护目录");
    if(!Dirs.Add(rel)) throw new IOException("路径重名");
    Read(sub,rel+@"\",stop);
   }else{
    var fi=(FileInfo)f;
    Files.Add(rel,fi);Size+=fi.Length;
    if(fi.LastWriteTimeUtc>Latest) Latest=fi.LastWriteTimeUtc;
   }
  }
 }
}
partial class Engine(string[]? roots=null) {

 public static string Size(long n){
  double x=n;int i=0;
  while(x>=1024&&i<4){x/=1024;i++;}
  return $"{x:0.##} {new[]{"B","KiB","MiB","GiB","TiB"}[i]}";
 }
 static bool Match(string path,string pattern)=>Regex.IsMatch(path,@"\A(?:"+pattern+@")\z",RegexOptions.CultureInvariant);
 static bool Safe(string path){
  for(var p=new DirectoryInfo(path);p!=null;p=p.Parent)
    if(!p.Exists || (p.Attributes & FileAttributes.ReparsePoint)!=0)return false;
  return true;
 }
 static IEnumerable<DirectoryInfo> Direct(string dir)=>new DirectoryInfo(dir).EnumerateDirectories().Where(x=>(x.Attributes&FileAttributes.ReparsePoint)==0);
 internal static string Digest(FileInfo file,CancellationToken stop=default) {
  using var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan);
  if(stream.Length!=file.Length)throw new IOException("大小有变动");
  if(!stop.CanBeCanceled)return Convert.ToHexString(SHA256.HashData(stream));
  using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
  var buffer=System.Buffers.ArrayPool<byte>.Shared.Rent(262144);
  try{
   int n;
   while((n=stream.Read(buffer,0,buffer.Length))>0){
    stop.ThrowIfCancellationRequested();
    hash.AppendData(buffer,0,n);
   }
   return Convert.ToHexString(hash.GetHashAndReset());
  }finally{System.Buffers.ArrayPool<byte>.Shared.Return(buffer);}
 }
 static string Fingerprint(Tree t,string rel,out long bytes,bool content,CancellationToken stop=default) {
  using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
  if(t.Files.TryGetValue(rel,out var single)){bytes=single.Length;return content?Digest(single,stop):$"{single.Length}/{single.LastWriteTimeUtc.Ticks}";}
  bytes=0;
  var members=Path.GetFileName(rel)=="__pycache__"?t.PyFiles(rel).AsEnumerable():t.Files.Where(x=>x.Key.Equals(rel,StringComparison.OrdinalIgnoreCase)||x.Key.StartsWith(rel+@"\",StringComparison.OrdinalIgnoreCase));
  foreach(var (p,f) in members.OrderBy(x=>x.Key,StringComparer.Ordinal)){
   bytes+=f.Length;
   stop.ThrowIfCancellationRequested();
   string token=content?Digest(f,stop):f.LastWriteTimeUtc.Ticks.ToString();
   hash.AppendData(System.Text.Encoding.UTF8.GetBytes($"{p}|{f.Length}|{token}\n"));
  }
  return Convert.ToHexString(hash.GetHashAndReset());
 }
 // Match complete, known cache structures. Unknown children disqualify the entire directory.
 static bool IsCache(Tree t,string rel,bool npm) {
  string prefix=rel+@"\";
  string[] entries=t.Files.Keys.Where(k=>k.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)).Select(k=>k[prefix.Length..]).ToArray();
  if(entries.Length==0)return false;
  var dirs=t.Dirs.Where(k=>k.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)).Select(k=>k[prefix.Length..]);
  if(npm){
   const string root=@"_cacache\\(?:content-v2\\sha512|index-v5)";
   return entries.Any(k=>k.StartsWith(@"_cacache\")) &&
   entries.All(k=>Match(k,root+@"\\[0-9a-f]{2}\\[0-9a-f]{2}\\[0-9a-f]{36,128}|_logs\\[0-9TZ_.-]+-debug-\d+\.log|_update-notifier-last-checked")) &&
   dirs.All(k=>Match(k,@"_logs|_cacache|_cacache\\(?:tmp|content-v2)|"+root+@"(?:\\[0-9a-f]{2}){0,2}"));
  }
  return entries.All(k=>Match(k,@"(?:[\w.-]+\\)?(?:index|\d+)\.pack(?:\.(?:gz|br))?(?:\.old)?")) && dirs.All(k=>Match(k,@"[\w.-]+"));
 }
 static bool Marked(Tree t,string name,params string[] markers){
  if(!t.Files.TryGetValue(name,out var f)||f.Length>1024*1024)return false;
  var s=File.ReadAllText(f.FullName);
  return markers.All(m=>s.Contains(m,StringComparison.Ordinal));
 }
 static bool Frames(Tree t){
  if(!Marked(t,"video.cjs","fs.writeFileSync","frames/","frame.data")||!Marked(t,@"frames\list.txt","duration ","file '0.jpg'"))return false;
  if(t.Dirs.Any(k=>k.StartsWith(@"frames\",StringComparison.OrdinalIgnoreCase)))return false;
  var names=t.Files.Keys.Where(k=>k.StartsWith(@"frames\",StringComparison.OrdinalIgnoreCase)).ToArray();
  if(names.Length<3||!names.All(k=>Match(k,@"frames\\(?:list\.txt|\d{1,8}\.jpg)")))return false;
  var list=File.ReadAllLines(t.Files[@"frames\list.txt"].FullName);
  return list.Length==2*(names.Length-1) && Enumerable.Range(0,names.Length-1).All(i=>list[i*2]==$"file '{i}.jpg'" && t.Files.ContainsKey($@"frames\{i}.jpg") && Match(list[i*2+1],@"duration \d+(?:\.\d+)?"));
 }
 static bool Audio(Tree t,string r)=>Match(r,@"\d{1,4}\.pcm")&&t.Files.ContainsKey(r)&&t.Files.ContainsKey(Path.ChangeExtension(r,"jsonl"))&&Marked(t,"asr.py",".pcm",".jsonl","memmap");

 static readonly StringComparer CI=StringComparer.OrdinalIgnoreCase;
 static readonly HashSet<string> Protected=new("outputs|output|final|finals|input|inputs|source|sources|original|originals|raw|素材|原始素材|成品|assets|.git|.codex|secrets|auth|sessions|archived_sessions|generated_images|visualizations|credentials".Split('|'),CI);
 static bool Guard(string rel)=>rel.Split('\\').Any(Protected.Contains);
 static bool In(string path,string parent)=>CI.Equals(path,parent)||path.StartsWith(parent+@"\",StringComparison.OrdinalIgnoreCase);
 static bool IsModel(string p)=>Regex.IsMatch(p,@"\.(onnx|gguf|safetensors|pt|pth|tflite|ckpt|mlmodel|pb)$|(?:^|\\)(?:pytorch_model|model)(?:-[\d-]+)?\.bin$",RegexOptions.IgnoreCase);
 static bool Library(string p)=>p.Split('\\').Any(v=>v.StartsWith('.')||v.EndsWith("_deps",StringComparison.OrdinalIgnoreCase)||v.EndsWith(".dist-info",StringComparison.OrdinalIgnoreCase)||
   v.ToLowerInvariant() is "node_modules" or "npm-cache" or "__pycache__" or "venv" or "frames" or "site-packages" or "lib" or "lib64" or "obj" or "bin" or "vendor" or "skills" or "plugins" or "src" or "tests" or "references" or "reference" or "docs" or "assets" or "proto" or "target" or "packages" or "include");
 static bool Eligible(string p){
  string name=Path.GetFileName(p);
  if(name.StartsWith('.')||Regex.IsMatch(name,@"(secret|credentials?|token|password|cookie|auth\.|^config\.|^private|^id_|^license|^readme|^package(-lock)?\.|\.db|\.sqlite|\.json|\.env|\.key|\.pem|\.log|\.pyc|\.ps1|\.exe|\.dll)",RegexOptions.IgnoreCase))return false;
  return !Guard(p)&&Path.HasExtension(name)&&!Regex.IsMatch(name,@"\.(cs|py|swift|c|h|cpp|hpp|js|ts|jsx|tsx|mjs|cjs|ps1|sh|bat|java|rs|go|xml|toml|ya?ml|csproj|xaml|lock|pdb|pyd|so|jar|css|map|props|targets|ini|cfg|config|targets|sln|resx|suo|gitignore)$",RegexOptions.IgnoreCase);
 }
 static bool Fits(Options o,Review m,string id)=>o.Mode(id)>=(m.Manual?1:2)&&(m.Manual||Catalog.ById[id].Auto);
 static bool Due(Options o,Review m,string id,Tree tree,DateTime day){
  int keep=Catalog.Media(id)?o.MediaDays:o.CacheDays;
  return Fits(o,m,id) ? (m.Manual&&m.IgnoreAge)||(tree.Latest<=DateTime.UtcNow.AddDays(-keep)&&day<=DateTime.Today.AddDays(-keep)):false;
 }
 static bool HasChildren(Tree t,string dir)=>t.Files.Keys.Any(p=>In(p,dir));
 static bool IsPy(Tree t,string rel)=>t.PyFiles(rel).Count>0&&!t.Dirs.Any(p=>p.StartsWith(rel+@"\",StringComparison.OrdinalIgnoreCase))&&t.PyFiles(rel).All(p=>Match(Path.GetFileName(p.Key),@"[\w.+-]+\.py[co]"));
 static bool IsModules(Tree t,string rel){
  var par=Path.GetDirectoryName(rel)??"";
  return t.Files.ContainsKey(Path.Combine(par,"package.json"))&&new[]{"package-lock.json","yarn.lock","pnpm-lock.yaml","npm-shrinkwrap.json","bun.lock"}.Any(f=>t.Files.ContainsKey(Path.Combine(par,f)))&&
   t.Files.Keys.Any(p=>In(p,rel)&&Path.GetFileName(p)=="package.json")&&
   !t.Files.Keys.Any(p=>In(p,rel)&&p.Split('\\').Any(k=>k is ".git" or "outputs" or "originals" or "inputs" or "secrets"));
 }
 static bool IsFrameSet(Tree t,string dir){
  if(!Regex.IsMatch(Path.GetFileName(dir),@"^(?:frames?|extracted_frames|video_frames|frames_\w+|抽帧|帧图)$",RegexOptions.IgnoreCase))return false;
  if(t.Dirs.Any(p=>!CI.Equals(p,dir)&&In(p,dir)))return false;
  int n=0;
  foreach(var p in t.Files.Keys.Where(k=>In(k,dir))){
   var name=Path.GetFileName(p);
   if(name=="list.txt"&&Marked(t,p,"file '"))continue;
   if(!Regex.IsMatch(name,@"^(?:frame|img|shot|f)?[_-]?\d{1,10}\.(?:jpeg|jpg|png|webp)$",RegexOptions.IgnoreCase))return false;
   n++;
  }
  return n>=2;
 }
 static string? TempKind(Tree t,string p){
  var ext=Path.GetExtension(p).ToLowerInvariant();var nm=Path.GetFileName(p).ToLowerInvariant();
  if(Match(nm,@"(?:ffmpeg2pass|x26[45]|pass)[\w.-]*\.log(?:\.mbtree)?|[\w.-]+\.mbtree"))return "fflog";
  var id=ext switch{".png"=>"png",".jpg" or ".jpeg" or ".webp"=>"jpg",".wav"=>"wav",".mp3"=>"mp3",".pcm"=>"pcm",".mp4" or ".webm" or ".mov" or ".mkv" or ".avi" or ".ts" or ".m4v"=>"video",_=>null};
  if(id==null)return null;
  var stem=Path.GetFileNameWithoutExtension(nm);
  bool temp=Regex.IsMatch(p,@"(?:^|\\)(?:tmp|temp|scratch|previews?|thumbnails?|thumbs|proxies|intermediates?|ffmpeg[-_]\w+|temp[-_]\w+|临时|预览)\\",RegexOptions.IgnoreCase)
   ||Regex.IsMatch(stem,@"^(?:tmp|temp|preview|thumb|thumbnail|contact[_-]?sheet|probe|extracted|ffmpeg|proxy|pass[12]|intermediate|segment|render[_-]?test|audio[_-]?chunk|waveform|sample[_-]?frame|screenshot)(?:$|[._-]|\d)|(?:[._-](?:tmp|temp|preview|intermediate|proxy))$|^[fs]\d+_\d+$");
  if(id=="pcm"&&Audio(t,p))temp=true;
  if(!temp&&id is "wav" or "mp3" or "video"){
   temp=Regex.IsMatch(stem,@"^(speech|audio|voice|clip|chunk|segment|part|track|concat|silent|normalized)([_-]?\d+)?$")&&
    t.Files.Keys.Any(k=>!k.Contains('\\')&&Regex.IsMatch(k,@"\.(py|ps1|cmd|cjs|js|mjs)$")&&Marked(t,k,nm));
  }
  return temp?id:null;
 }
 record Unit(Tree T,DateTime Day,string Key,int Priority);
 static string? RelTarget(string file,string root)=>In(file,root)?Path.GetRelativePath(root,file):null;
 public Result Scan(Options cfg,Review mode=default,CancellationToken stop=default,
  ScanIndex? previous=null,ScanIndex? next=null,Action<string>? progress=null)
  =>Inspect(cfg,mode,stop,previous,next,progress,null);

 // A selection narrows enumeration only. Roots, rules, recipients and signatures
 // still come from the live filesystem, never from the saved preview.
 Result Inspect(Options cfg,Review mode,CancellationToken stop,ScanIndex? previous,ScanIndex? next,
                Action<string>? progress,Item[]? selection){
  stop.ThrowIfCancellationRequested();
  var relevant=selection?.SelectMany(i=>new[]{i.Full,i.Keeper}).OfType<string>().ToHashSet(CI);
  var workKeys=new HashSet<string>(CI);
  if(relevant!=null){
   foreach(var path in relevant){
    for(var d=new DirectoryInfo(path);d?.Parent?.Parent!=null;d=d.Parent)
     if(CI.Equals(d.Name,"work"))workKeys.Add(Path.Combine(d.Parent.Parent.Name,d.Parent.Name));
   }
  }
  bool Wanted(string p)=>relevant==null||relevant.Contains(p);
  progress?.Invoke("读取目录");
  cfg.Validate();var result=new Result();
#if DEBUG
  var sw=Stopwatch.StartNew();
  void Note(string label){if(roots==null)File.AppendAllText("timeline.txt",$"{sw.ElapsedMilliseconds} {label}\n");}
#else
  void Note(string label){}
#endif
  Note("start");
  var units=new List<Unit>();
  result.Locations=roots==null?Paths.Locations(cfg):roots.Select(x=>new Location(x,x,"工作区")).ToList();
  var seen=new HashSet<string>(CI);
  int pri=0;
  foreach(var root in result.Locations.Where(x=>x.Role=="工作区").Select(l=>l.Path)){
   pri++;
   try{
    if(!Safe(root)||Paths.Danger(root))continue;
    foreach(var d in new DirectoryInfo(root).EnumerateDirectories()){
     if(!DateTime.TryParseExact(d.Name,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var day))continue;
     var datePath=Paths.Physical(d.FullName);
     if(datePath==null||Paths.Danger(datePath)||Path.GetFileName(datePath)!=d.Name||!seen.Add(datePath))continue;
     foreach(var chat in Direct(datePath)){
      stop.ThrowIfCancellationRequested();
      if(relevant!=null&&!workKeys.Contains(Path.Combine(d.Name,chat.Name)))continue;
      var w=Path.Combine(chat.FullName,"work");
      if(!Directory.Exists(w)||chat.Name.StartsWith('.')||Guard(chat.Name))continue;
      try{
       if(!Safe(w)){result.Skip(w);continue;}
       var t=new Tree(w);t.Read(new DirectoryInfo(w),stop:stop);
       result.Count++;result.Total+=t.Size;result.Folders.Add(new(w,t.Size));
       if(t.Size>0)units.Add(new(t,day,d.Name+@"\"+chat.Name,pri));
      }catch(Exception e)when(e is not OperationCanceledException){result.Skip(w+" · "+e.Message);}
     }
    }
   }catch(Exception e)when(e is not OperationCanceledException){result.Skip(root+" · "+e.Message);}
  }
  Note("trees");
  stop.ThrowIfCancellationRequested();
  progress?.Invoke("检查类型");
  var keep=new HashSet<string>(CI);
  var taken=new HashSet<string>(CI);
  var dirs=new HashSet<string>(CI);
  var locks=new HashSet<string>(CI);
  bool Covered(string path){
   if(taken.Contains(path)||keep.Contains(path))return true;
   for(var dir=Path.GetDirectoryName(path);dir!=null;dir=Path.GetDirectoryName(dir))
    if(dirs.Contains(dir)||keep.Contains(dir))return true;
   return false;
  }
  void Add(Unit u,string rel,string id,string? keeper=null,bool digest=false,string? knownHash=null){
   Tree t=u.T;string path=Path.Combine(t.Path,rel);
   if(Guard(rel)||Covered(path)||!Due(cfg,mode,id,t,u.Day))return;
   bool folder=t.Dirs.Contains(rel);
   if(path.Length>=248||(folder&&(id=="py"?t.PyFiles(rel).Any(f=>f.Value.FullName.Length>=248):t.Files.Any(f=>f.Value.FullName.Length>=248&&In(f.Key,rel))))){result.Skip("路径过长 "+path);return;}
   long len=knownHash==null?0:t.Files[rel].Length;
   var sig=knownHash??Fingerprint(t,rel,out len,digest,stop);
   if(len==0)return;
   result.Items.Add(new(path,id,len,sig,keeper));taken.Add(path);
   if(folder)dirs.Add(path);
   if(keeper!=null)keep.Add(keeper);
  }
  foreach(var group in units.GroupBy(u=>u.Key,CI)){
   var main=group.First();var src=main.T;
   foreach(var u in group.Skip(1)){
    var t=u.T;
    try{
     void Copy(string rel,string id){
      string kp=Path.Combine(src.Path,rel),fp=Path.Combine(t.Path,rel);
      if(Fingerprint(t,rel,out _,true,stop)!=Fingerprint(src,rel,out _,true,stop))return;
      keep.Add(kp);
      if(Due(cfg,mode,id,src,main.Day))Add(u,rel,id,kp,true);
      locks.Add(kp);locks.Add(fp);
     }
     if(Frames(t)&&Frames(src))Copy("frames","dframes");
     foreach(var p in t.Files.Keys.Where(k=>Audio(t,k)&&Audio(src,k)))Copy(p,"dpcm");
    }catch(Exception e)when(e is not OperationCanceledException){result.Skip(t.Path+" · "+e.Message);}
   }
  }
  Note("pairs");
  var potential=new List<(Unit u,string rel,FileInfo file,string id)>();
  var archiveList=new List<(Unit u,string rel,FileInfo file)>();
  var allParts=new List<(Unit u,string rel,FileInfo file)>();
  var big=new List<FileInfo>();
  bool checkDownloads=mode.Manual&&mode.Downloads&&Fits(cfg,mode,"parts");
  foreach(var u in units){
   stop.ThrowIfCancellationRequested();
   var t=u.T;
   try{
    foreach(var dir in t.Dirs.OrderBy(x=>x.Length)){
     stop.ThrowIfCancellationRequested();
     if(!Regex.IsMatch(Path.GetFileName(dir),@"^(node_modules|__pycache__|npm-cache|webpack|frames?|extracted_frames|video_frames|frames_\w+|抽帧|帧图)$",RegexOptions.IgnoreCase))continue;
     if(Guard(dir)||Covered(Path.Combine(t.Path,dir))||locks.Contains(Path.Combine(t.Path,dir)))continue;
     var name=Path.GetFileName(dir);
     if(name=="node_modules"&&IsModules(t,dir))Add(u,dir,"node");
     else if(name=="__pycache__"&&IsPy(t,dir))Add(u,dir,"py");
     else if(name=="npm-cache"&&IsCache(t,dir,true))Add(u,dir,"npm");
     else if(dir.EndsWith(@"node_modules\.cache\webpack",StringComparison.OrdinalIgnoreCase)&&IsCache(t,dir,false))Add(u,dir,"webpack");
     else if(mode.Manual&&!dir.Split('\\').Any(d=>d is "node_modules" or "skills" or "site-packages" or "vendor")&&IsFrameSet(t,dir))Add(u,dir,"frames",null,true);
    }
    foreach(var (p,f) in t.Files){
     stop.ThrowIfCancellationRequested();
     if(f.Length<=0||Guard(p)||Library(p)||locks.Contains(f.FullName)||Covered(f.FullName))continue;
     if(mode.Manual&&mode.Downloads&&PartInfo(p)!=null){if(checkDownloads)allParts.Add((u,p,f));continue;}
     if(checkDownloads&&f.Length>=1024)big.Add(f);
     if(mode.Manual&&IsArchive(p)){archiveList.Add((u,p,f));continue;}
     if(TempKind(t,p) is string kind){Add(u,p,kind);continue;}
     if(!mode.Manual||!Eligible(p))continue;
     var dup=IsModel(p)?"model":"duplicate";
     if(Wanted(f.FullName)&&Fits(cfg,mode,dup))potential.Add((u,p,f,dup));
    }
   }catch(Exception e)when(e is not OperationCanceledException){result.Skip(t.Path+" · "+e.Message);}
  }
  Note($"examined files {potential.Count} dup candidates");
  if(mode.Manual){
   if(checkDownloads)CheckParts(allParts,big,keep,taken,cfg,mode,result,stop);
   foreach(var (u,rel,f) in archiveList){
    if(!Due(cfg,mode,"archive",u.T,u.Day)||Covered(f.FullName))continue;
    try{
     var dest=Expanded(f.FullName,stop);
     if(dest!=null&&!taken.Any(p=>In(p,dest))){Add(u,rel,"archive",dest,true);keep.Add(dest);}
    }catch(Exception ex)when(ex is not OperationCanceledException){result.Skip(f.FullName+" · "+ex.Message);}
   }
   Note("archives");
   progress?.Invoke("比对副本");
   // Bound disk traffic and preserve the original priority order regardless of completion order.
   var groups=potential.Where(x=>!Covered(x.file.FullName)&&x.file.FullName.Length<248)
     .GroupBy(x=>(x.id,x.file.Length)).Where(g=>g.Count()>1)
     .Select(g=>g.OrderBy(x=>x.u.Priority).ThenBy(x=>x.file.CreationTimeUtc).ThenBy(x=>x.file.FullName,CI).ToArray())
     .Select(g=>(files:g,last:Array.FindLastIndex(g,x=>Due(cfg,mode,x.id,x.u.T,x.u.Day))))
     .Where(g=>g.last>0).ToList();
   var hashes=new System.Collections.Concurrent.ConcurrentDictionary<string,string>(CI);
   var errors=new System.Collections.Concurrent.ConcurrentQueue<string>();
   var options=new ParallelOptions{MaxDegreeOfParallelism=next==null?1:3,CancellationToken=stop};
   Parallel.ForEach(groups.SelectMany(g=>g.files.Take(g.last+1)),options,x=>{
    var file=x.file;
    try{
     if(SingleLink(file.FullName))hashes[file.FullName]=next?.Get(file,previous,stop)??Digest(file,stop);
    }catch(Exception ex)when(ex is not OperationCanceledException){errors.Enqueue(file.FullName+" · "+ex.Message);}
   });
   foreach(var message in errors)result.Skip(message);
   foreach(var (files,last) in groups){
    stop.ThrowIfCancellationRequested();
    var first=new Dictionary<string,string>();
    for(int j=0;j<=last;j++){
     var (u,rel,f,id)=files[j];
     if(!hashes.TryGetValue(f.FullName,out var hash))continue;
     if(first.TryGetValue(hash,out var master))Add(u,rel,id,master,true,hash);
     else first[hash]=f.FullName;
    }
   }
  }
  Note("dupes");
  stop.ThrowIfCancellationRequested();
  if(roots==null)AppScan(cfg,mode,result,stop,relevant);
  stop.ThrowIfCancellationRequested();
  Note($"complete {result.Items.Count} candidates");
  return result;
 }

 internal static bool CacheShape(Tree t,string id){
  if(t.Files.Count==0)return false;
  if(id=="appmeta")return t.Dirs.Count==0&&t.Files.Keys.All(k=>Match(k,@"[a-fA-F0-9]{12,128}\.json"));
  return t.Dirs.All(d=>Match(d,@"(?:(?:js|wasm)\\)?index-dir|js|wasm"))&&t.Files.Keys.All(k=>Match(Path.GetFileName(k),@"index|the-real-index|temp-index|journal\.baj|snapshot\.baf|data_[0-9]+|f_[0-9a-f]+|[a-f0-9]{16}_[0-9s]+|[a-f0-9]{16}_s"));
 }
 static void AppScan(Options o,Review mode,Result r,CancellationToken stop,HashSet<string>? relevant){
  r.AppBusy=Paths.CodexOpen();
  foreach(var (full,id) in Paths.Caches(r.Locations)){
   try{
    stop.ThrowIfCancellationRequested();
    if(relevant!=null&&!relevant.Contains(full))continue;
    var t=new Tree(full);t.Read(new DirectoryInfo(full),stop:stop);
    if(t.Size==0)continue;
    r.CacheSizes[full]=t.Size;r.AppSize+=t.Size;r.Total+=t.Size;r.Count++;
    r.Folders.Add(new(full,t.Size,t.Latest.ToLocalTime().ToString("yyyy-MM-dd")));
    if(!Fits(o,mode,id)||r.AppBusy||!CacheShape(t,id)||(!mode.IgnoreAge&&t.Latest>DateTime.UtcNow.AddDays(-o.CacheDays)))continue;
    if(t.Files.Values.Any(f=>f.FullName.Length>=248))continue;
    r.Items.Add(new(full,id,t.Size,DirectorySignature(t)));
   }catch(Exception e)when(e is not OperationCanceledException){r.Skip(full+" · "+e.Message);}
  }
 }
 static string DirectorySignature(Tree t){
  using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
  foreach(var (k,f) in t.Files.OrderBy(p=>p.Key,StringComparer.Ordinal))sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"{k}|{f.Length}|{f.LastWriteTimeUtc.Ticks}\n"));
  return Convert.ToHexString(sha.GetHashAndReset());
 }
 // Only a fresh scan can supply paths. An installation folder or protected origin is never passed to the shell.
 public (int count,long sum) Clean(Options cfg,IEnumerable<Item> selected,Action<string> log,Review mode=default,CancellationToken stop=default,Action<CleanupStep>? progress=null){
  var pending=selected.Distinct().ToArray();
  if(pending.Length==0||stop.IsCancellationRequested)return (0,0);
  var bin=new Recycle();
  progress?.Invoke(new(0,pending.Length,"检查范围"));
  HashSet<Item> valid;
  try{valid=Inspect(cfg,mode,stop,null,null,phase=>progress?.Invoke(new(0,pending.Length,phase)),pending).Items.ToHashSet();}
  catch(OperationCanceledException)when(stop.IsCancellationRequested){return (0,0);}
  int count=0;long sum=0;
  int position=0;
  foreach(var item in pending){
   position++;
   void Report(string phase,int filesDone=0,int fileCount=0)=>progress?.Invoke(new(position,pending.Length,phase,item,filesDone,fileCount));
   if(stop.IsCancellationRequested)break;
   try{
    Report("核验");
    if(!valid.Contains(item)||!Fits(cfg,mode,item.Id)){log("已跳过变动项 "+item.Full);continue;}
    if(item.Id=="parts"){
     long n=MoveParts(item,log,stop,bin);sum+=n;if(n==item.Bytes){count++;Report("已回收");}continue;
    }
    if(!ValidateAgain(item,stop,(done,total)=>Report("核验",done,total))){log("已跳过变动项 "+item.Full);continue;}
    if(stop.IsCancellationRequested)break;
    Report("移入回收站");
    if(stop.IsCancellationRequested)break;
    log("准备移至回收站 "+item.Full);
    if(stop.IsCancellationRequested)break;
    bin.Send(item.Full,item.Bytes,stop);
    count++;sum+=item.Bytes;Report("已回收");
    log($"已移入回收站  {item.Size}  {item.Full}"+(item.Keeper!=null?"  保留 "+item.Keeper:""));
   }catch(OperationCanceledException)when(stop.IsCancellationRequested){break;}
   catch(Exception e){log("未完成 "+item.Full+"  "+e.Message);}
  }
  return(count,sum);
 }
 static bool CheckFiles(FileInfo[] files,CancellationToken stop,Action<int,int> report){
  if(files.Length<512){
   for(int i=0;i<files.Length;i++){
    stop.ThrowIfCancellationRequested();
    if(files.Length>=64&&i%64==0)report(i,files.Length);
    if(!Available(files[i]))return false;
   }
   return true;
  }
  int done=0;
  report(0,files.Length);
  var options=new ParallelOptions{CancellationToken=stop,MaxDegreeOfParallelism=4};
  var loop=Parallel.ForEach(files,options,(file,state)=>{
   if(!Available(file)){state.Stop();return;}
   int n=Interlocked.Increment(ref done);
   if(n%128==0||n==files.Length)report(n,files.Length);
  });
  return loop.IsCompleted&&done==files.Length;
 }
 static bool ValidateAgain(Item item,CancellationToken stop,Action<int,int> report){
  if(item.Members!=null||item.Full.Length>=248)return false;
  if(item.Id.StartsWith("app")){
   if(Paths.CodexOpen()||!Safe(item.Full))return false;
   var a=new Tree(item.Full);a.Read(new DirectoryInfo(item.Full),stop:stop);
   if(a.Size!=item.Bytes||!CacheShape(a,item.Id)||DirectorySignature(a)!=item.Signature)return false;
   return CheckFiles(a.Files.Values.ToArray(),stop,report)&&!Paths.CodexOpen();
  }
  var file=new FileInfo(item.Full);
  if(file.Exists){
   if(!Safe(file.DirectoryName!)||!Available(file)||file.Length!=item.Bytes)return false;
   if(item.Id is "model" or "duplicate" or "dpcm" or "archive"){
    if(Digest(file,stop)!=item.Signature||item.Keeper==null)return false;
    if(item.Id=="archive")return Expanded(item.Full,stop)==item.Keeper;
    var original=new FileInfo(item.Keeper);
    if(!original.Exists||!Safe(original.DirectoryName!)||(original.Attributes&FileAttributes.ReparsePoint)!=0||original.Length!=file.Length||Digest(original,stop)!=item.Signature)return false;
    return file.Length>0;
   }
   return $"{file.Length}/{file.LastWriteTimeUtc.Ticks}"==item.Signature;
  }
  if(!Safe(item.Full))return false;
  if(item.Id=="py"){
   var pt=new Tree(item.Full);pt.Read(new DirectoryInfo(item.Full),stop:stop);
   if(pt.Dirs.Count!=0||pt.Files.Count==0||pt.Size!=item.Bytes||!CheckFiles(pt.Files.Values.ToArray(),stop,report))return false;
   var path=new DirectoryInfo(item.Full);
   while(path.Name!="work")path=path.Parent??throw new IOException();
   var folder=Path.GetRelativePath(path.FullName,item.Full);
   var shortTree=new Tree(path.FullName);
   foreach(var f in pt.Files.Values)shortTree.Files.Add(Path.GetRelativePath(path.FullName,f.FullName),f);
   return IsPy(shortTree,folder)&&Fingerprint(shortTree,folder,out _,false)==item.Signature;
  }
  string w=Path.GetDirectoryName(item.Full)!;
  while(!Path.GetFileName(w).Equals("work",StringComparison.OrdinalIgnoreCase))w=Path.GetDirectoryName(w)??throw new IOException();
  var rel=Path.GetRelativePath(w,item.Full);
  // Re-read only the selected subtree. Keep relative paths identical to the scan,
  // and include the sibling manifest and lock file needed to verify dependencies.
  Tree ReadTarget(){
   var tree=new Tree(w);
   if(item.Id=="dframes")tree.Read(new DirectoryInfo(w),stop:stop);
   else{
    tree.Dirs.Add(rel);
    tree.Read(new DirectoryInfo(item.Full),rel+Path.DirectorySeparatorChar,stop);
    if(item.Id=="node"){
     var parent=Path.GetDirectoryName(item.Full)!;
     foreach(string name in new[]{"package.json","package-lock.json","yarn.lock","pnpm-lock.yaml","npm-shrinkwrap.json","bun.lock"}){
      var f=new FileInfo(Path.Combine(parent,name));
      if(f.Exists&&(f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))==0)
       tree.Files.Add(Path.GetRelativePath(w,f.FullName),f);
     }
    }
   }
   return tree;
  }
  var t=ReadTarget();
  if(item.Id=="frames"&&!IsFrameSet(t,rel)||item.Id=="node"&&!IsModules(t,rel)||item.Id=="py"&&!IsPy(t,rel))return false;
  if(item.Id is "npm" or "webpack"&&!IsCache(t,rel,item.Id=="npm"))return false;
  if(Fingerprint(t,rel,out long n,item.Id is "frames" or "dframes",stop)!=item.Signature||n!=item.Bytes)return false;
  if(item.Id=="dframes"){
   var dir=Path.GetDirectoryName(item.Keeper!)!;
   if(!Safe(dir))return false;
   var src=new Tree(dir);src.Read(new DirectoryInfo(dir),stop:stop);
   if(!Frames(t)||!Frames(src)||Fingerprint(src,rel,out _,true,stop)!=item.Signature)return false;
  }
  var files=t.Files.Where(f=>In(f.Key,rel)).Select(f=>f.Value).ToArray();
  if(!CheckFiles(files,stop,report)||!Safe(item.Full))return false;
  if(files.Length<64)return true;
  // An edit during a lengthy handle check invalidates the group.
  var after=ReadTarget();
  return t.Dirs.SetEquals(after.Dirs)&&DirectorySignature(t)==DirectorySignature(after);
 }
 static bool Available(FileInfo f){
  if(f.FullName.Length>=248||(f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)return false;
  using var fs=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.None);
  return fs.Length==f.Length;
 }
}
