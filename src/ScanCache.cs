using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
namespace Sift;

// The preview index is disposable. Weekly runs and verification never use it.
record DigestEntry(long Length,long Modified,long Created,string Hash);
sealed class ScanIndex {
 public System.Collections.Concurrent.ConcurrentDictionary<string,DigestEntry> Entries {get;init;}=new(StringComparer.OrdinalIgnoreCase);
 public string Get(FileInfo f,ScanIndex? previous,CancellationToken stop){
  string path=f.FullName;
  if(Entries.TryGetValue(path,out var entry))return entry.Hash;
  if(previous==null||!previous.Entries.TryGetValue(path,out entry)||entry==null||entry.Length!=f.Length||
     entry.Modified!=f.LastWriteTimeUtc.Ticks||entry.Created!=f.CreationTimeUtc.Ticks||entry.Hash?.Length!=64){
   entry=new(f.Length,f.LastWriteTimeUtc.Ticks,f.CreationTimeUtc.Ticks,Engine.Digest(f,stop));
  }
  Entries[path]=entry;
  return entry.Hash;
 }
}
sealed record ScanSnapshot(string Key,DateTime Saved,Result Report,ScanIndex Index){
 static readonly JsonSerializerOptions Json=new(){IncludeFields=true,IgnoreReadOnlyProperties=true};
 static string FileName=>Path.Combine(Store.Home,"preview-v1.json");
 const long Limit=32*1024*1024;
 public static string Identity(Options o,Review m){
  var data=new {history=File.GetLastWriteTimeUtc(Store.Logfile).Ticks,o.CacheDays,o.MediaDays,o.Rules,o.DefaultRoots,o.Roots,o.CacheRoots,o.Packages,m,locations=Paths.Locations(o)};
  return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(data)));
 }
 public static ScanSnapshot? Load(string key,string? file=null){
  try{
   var info=new FileInfo(file??FileName);
   if(!info.Exists||info.Length>Limit||(info.Attributes&FileAttributes.ReparsePoint)!=0)return null;
   using var stream=info.OpenRead();
   var s=JsonSerializer.Deserialize<ScanSnapshot>(stream,Json);
   if(s==null||s.Key!=key||s.Index.Entries==null||s.Report.Folders.Any(f=>!Local(f.Full)||f.Stamp.Length!=10||f.Bytes<0)||
      s.Report.Items.Any(i=>!Catalog.ById.ContainsKey(i.Id)||!Local(i.Full)||i.Bytes<=0||i.Keeper!=null&&!Local(i.Keeper))||
      s.Report.Locations.Any(l=>!Local(l.Path)||!Local(l.From))||s.Report.CacheSizes==null||s.Report.Notes==null)return null;
   _=s.Report.Sum;
   return s;
  }catch{return null;}
  static bool Local(string p)=>p.Length>3&&char.IsAsciiLetter(p[0])&&p[1]==':'&&p[2]=='\\'&&Path.GetFullPath(p)==p;
 }
 public void Save(CancellationToken stop,string? file=null){
  file??=FileName;
  string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{
   using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
    JsonSerializer.Serialize(stream,this,Json);
    if(stream.Length>Limit)return;
   }
   if(!stop.IsCancellationRequested)File.Move(tmp,file,true);
  }catch(IOException){}catch(UnauthorizedAccessException){}
  finally{try{File.Delete(tmp);}catch{}}
 }
}