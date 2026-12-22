using System.Runtime.InteropServices;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
namespace Sift;
partial class Engine {
 [StructLayout(LayoutKind.Sequential)] struct FileData {
  public uint attr,cl,ch,al,ah,wl,wh,disk,hi,lo,links,ih,il;
 }
 [DllImport("kernel32.dll",SetLastError=true)]
 static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle h,out FileData data);
 static bool SingleLink(string p){
  using var f=File.OpenHandle(p,FileMode.Open,FileAccess.Read,FileShare.Read);
  return GetFileInformationByHandle(f,out var b)&&b.links==1;
 }
 static bool IsArchive(string p)=>Regex.IsMatch(p,@"\.(?:zip|tar|tgz|tar\.gz)$",RegexOptions.IgnoreCase);
 static bool Same(Stream from,Stream to,long length,byte[] a,byte[] b,CancellationToken stop=default){
  for(long left=length;left>0;){
   stop.ThrowIfCancellationRequested();
   int n=(int)Math.Min(left,a.Length);from.ReadExactly(a,0,n);to.ReadExactly(b,0,n);
   if(!a.AsSpan(0,n).SequenceEqual(b.AsSpan(0,n)))return false;
   left-=n;
  }
  return true;
 }
 static string? Expanded(string p,CancellationToken stop=default){
  var f=new FileInfo(p);
  if(!Safe(f.DirectoryName!)||!SingleLink(p)||f.Length>4L*1024*1024*1024)return null;
  var stem=Regex.Replace(f.Name,@"\.(?:zip|tar|tgz|tar\.gz)$","",RegexOptions.IgnoreCase);
  if(stem.Length==0||stem is "." or "..")return null;
  var dir=Path.Combine(f.DirectoryName!,stem);
  if(!Safe(dir)||Guard(stem))return null;
  int count=0;long bytes=0;
  var a=new byte[131072];var b=new byte[a.Length];
  var checkedNames=new HashSet<string>(CI);
  bool Verify(string key,long length,Func<Stream> data){
   var name=key.Replace('/','\\');
   if(name.StartsWith(@".\"))name=name[2..];
   if(Path.IsPathRooted(name)||name.Contains(':')||name.Split('\\').Any(s=>s is "" or "." or "..")||Guard(name))return false;
   if(++count>30000||length<0||length>8L*1024*1024*1024-bytes)return false;
   bytes+=length;
   string file=Path.GetFullPath(Path.Combine(dir,name));
   if(!File.Exists(file)&&name.StartsWith(stem+@"\",StringComparison.OrdinalIgnoreCase))file=Path.GetFullPath(Path.Combine(f.DirectoryName!,name));
   if(!In(file,dir)||!checkedNames.Add(file)||!Safe(Path.GetDirectoryName(file)!))return false;
   var target=new FileInfo(file);
   if(!target.Exists||target.Length!=length||(target.Attributes&(FileAttributes.Offline|FileAttributes.ReparsePoint))!=0)return false;
   using var local=target.OpenRead();using var part=data();
   return Same(part,local,length,a,b,stop)&&part.ReadByte()==-1;
  }
  using var file=f.OpenRead();
  if(p.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)){
   using var zip=new ZipArchive(file,ZipArchiveMode.Read);
   foreach(var e in zip.Entries){
    if(e.Name.Length==0&&e.Length==0)continue;
    if(!Verify(e.FullName,e.Length,e.Open))return null;
   }
  }else{
   using Stream input=p.EndsWith(".tar",StringComparison.OrdinalIgnoreCase)?file:new GZipStream(file,CompressionMode.Decompress);
   using var reader=new TarReader(input);
   while(reader.GetNextEntry() is {} e){
    if(e.EntryType==TarEntryType.Directory)continue;
    if(e.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)||!Verify(e.Name,e.Length,()=>e.DataStream??Stream.Null))return null;
   }
  }
  return count>0&&bytes>0?dir:null;
 }
 static (string prefix,long n,bool offset)? PartInfo(string p){
  var m=Regex.Match(Path.GetFileName(p),@"^(?:(range)[_-]?(\d{1,14})|(.+?)\.part[._-]?(\d{1,7}))$",RegexOptions.IgnoreCase);
  if(!m.Success)return null;
  return m.Groups[1].Success?("",long.Parse(m.Groups[2].Value),true):(m.Groups[3].Value,long.Parse(m.Groups[4].Value),false);
 }
 static bool ComparePart(string file,FileStream src,long start,byte[] a,byte[] b,CancellationToken stop=default){
  var f=new FileInfo(file);
  if(!Safe(f.DirectoryName!)||f.FullName.Length>=248||!f.Exists||!Available(f)||!SingleLink(file)||f.Length<=0||start<0||start>src.Length-f.Length||f.Length==src.Length)return false;
  using var fs=f.OpenRead();src.Position=start;
  return Same(fs,src,f.Length,a,b,stop);
 }
 static void CheckParts(List<(Unit u,string rel,FileInfo file)> parts,List<FileInfo> big,HashSet<string> keep,HashSet<string> taken,Options cfg,Review mode,Result result,CancellationToken stop){
  if(parts.Count==0)return;
  // Filter by size and name before walking each source file’s parent directories.
  var sources=cfg.Packages.Where(p=>Paths.IsLocal(p)&&File.Exists(p)).Select(p=>new FileInfo(p)).Concat(big).Where(f=>!taken.Contains(f.FullName)&&(f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))==0).DistinctBy(f=>f.FullName,CI).ToArray();
  var a=new byte[262144];var b=new byte[a.Length];
  foreach(var group in parts.GroupBy(x=>(x.file.DirectoryName,PartInfo(x.rel)!.Value.prefix))){
   try{
    stop.ThrowIfCancellationRequested();
    var rows=group.OrderBy(x=>PartInfo(x.rel)!.Value.n).ToArray();
    if(!Due(cfg,mode,"parts",rows[0].u.T,rows[0].u.Day))continue;
    bool offsets=group.Key.prefix=="";
    int first=PartInfo(rows[0].rel)!.Value.n==0?0:1;
    if(!offsets&&(rows.Length<2||!rows.Select((x,i)=>PartInfo(x.rel)!.Value.n==i+first).All(v=>v)))continue;
    var paths=rows.Select(r=>r.file.FullName).ToArray();
    if(paths.Any(p=>p.Contains('|')||keep.Contains(p)))continue;
    long sum=rows.Sum(x=>x.file.Length);
    long min=offsets?rows.Max(x=>PartInfo(x.rel)!.Value.n+x.file.Length):sum;
    foreach(var src in sources.Where(f=>offsets?f.Length>=min:f.Length==sum&&CI.Equals(f.Name,group.Key.prefix)).OrderBy(f=>f.Length).Where(f=>Safe(f.DirectoryName!)).Take(64)){
     stop.ThrowIfCancellationRequested();
     if(paths.Any(p=>CI.Equals(p,src.FullName)))continue;
     using var stream=src.OpenRead();long cursor=0;bool ok=true;
     foreach(var x in rows){
      if(!ComparePart(x.file.FullName,stream,offsets?PartInfo(x.rel)!.Value.n:cursor,a,b,stop)){ok=false;break;}
      cursor+=x.file.Length;
     }
     if(!ok)continue;
     keep.Add(src.FullName);
     result.Items.Add(new(group.Key.DirectoryName!,"parts",sum,Digest(src,stop),src.FullName,string.Join('|',paths)));break;
    }
   }catch(Exception ex)when(ex is not OperationCanceledException){result.Skip("分片 · "+ex.Message);}
  }
 }
 static long MoveParts(Item i,Action<string> log,CancellationToken stop,Recycle bin){
  if(i.Keeper==null||i.Members==null||!Safe(i.Full)||!Safe(Path.GetDirectoryName(i.Keeper)!)||(File.GetAttributes(i.Keeper)&FileAttributes.ReparsePoint)!=0)return 0;
  var a=new byte[262144];var b=new byte[a.Length];
  using var src=File.OpenRead(i.Keeper);
  if(Digest(new FileInfo(i.Keeper),stop)!=i.Signature)return 0;
  long total=0;
  foreach(string p in i.Members.Split('|')){
   if(stop.IsCancellationRequested)break;
   if(!CI.Equals(Path.GetDirectoryName(p),i.Full)||PartInfo(p) is not {} info||!ComparePart(p,src,info.offset?info.n:total,a,b,stop))break;
   var n=new FileInfo(p).Length;
   try{
    log("准备移至回收站 "+p);
    if(stop.IsCancellationRequested)break;
    bin.Send(p,n,stop);total+=n;log("已移入回收站  "+p+"  保留 "+i.Keeper);
   }catch(Exception e){log("未完成 "+p+" "+e.Message);break;}
  }
  return total;
 }
}
