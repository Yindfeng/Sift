#if DEBUG
using System.IO.Compression;
namespace Sift;
static class MoreTests {
 public static void Run(string[] homes,string root,StreamWriter log,Action<bool,string> check){
  string data=Path.Combine(root,"extra-root");
  string w=Path.Combine(data,"2025-06-07","非英文 测试","work");
  void Create(string p,string s="x"){
   string file=Path.Combine(w,p);Directory.CreateDirectory(Path.GetDirectoryName(file)!);File.WriteAllText(file,s);
  }
  Create("frames/0001.jpg");Create("frames/0002.png");
  foreach(var ext in new[]{"png","jpg","wav","mp3","pcm","mp4"})Create("tmp/sample."+ext,"tmp"+ext);
  Create("tmp/ffmpeg2pass-0.log","log");Create("pkg/package.json");Create("pkg/yarn.lock");
  Create("pkg/node_modules/lib/package.json");Create("python/__pycache__/a.cpython-313.pyc");
  Create("copy1.onnx","sameModel");Create("copy2.onnx","sameModel");
  Create("a.txt","sameFile");Create("b.txt","sameFile");
  Create("range0","one");Create("range3","two");
  Create("packed/sub/copy.dat","abc");
  Create("inputs/temp.wav");Create("originals/preview.png");Create("keep.jpg","unique");Create("video.mp4","unique-movie");
  Create("secret.key","sameFile");Create("other.key","sameFile");
  var zip=Path.Combine(w,"packed.zip");
  ZipFile.CreateFromDirectory(Path.Combine(w,"packed"),zip);
  var reference=Path.Combine(root,"完整 文件.bin");File.WriteAllText(reference,"onetwo");
  var eg=new Engine([data]);
  var cfg=new Options{Packages=[reference]};
  var manual=new Review(true,true);
  var found=eg.Scan(cfg,manual);
  var index=new ScanIndex();
  var first=eg.Scan(cfg,manual,next:index);
  var file=Path.Combine(root,"test-preview.json");
  new ScanSnapshot("demo",DateTime.Now,first,index).Save(default,file);
  var saved=ScanSnapshot.Load("demo",file);
  check(saved!=null&&saved.Report.Items.SequenceEqual(found.Items)&&saved.Index.Entries.Count>0,"preview round trip");
  check(ScanSnapshot.Load("different",file)==null,"discard preview after configuration or root changes");
  File.WriteAllText(file,"{invalid");
  check(ScanSnapshot.Load("demo",file)==null,"ignore interrupted cache writes");
  var warm=eg.Scan(cfg,manual,previous:saved!.Index,next:new());
  check(warm.Items.SequenceEqual(found.Items),"warm and cold candidates match");
  var copy=warm.Items.Single(i=>i.Id=="duplicate");
  var stamp=File.GetLastWriteTimeUtc(copy.Full);
  File.WriteAllText(copy.Full,"newData!");
  File.SetLastWriteTimeUtc(copy.Full,stamp.AddSeconds(3));
  check(!eg.Scan(cfg,manual,previous:index,next:new()).Items.Contains(copy),"changed file invalidates digest");
  File.SetLastWriteTimeUtc(copy.Full,stamp);
  check(eg.Clean(cfg,[copy],log.WriteLine,manual).count==0&&File.Exists(copy.Full),"clean ignores stale digest even for same size and timestamp");
  File.WriteAllText(copy.Full,"sameFile");
  using(var cancel=new CancellationTokenSource()){
   bool stopped=false;
   try{eg.Scan(cfg,manual,cancel.Token,progress:_=>cancel.Cancel());}
   catch(OperationCanceledException){stopped=true;}
   check(stopped,"cancel scan without publishing partial results");
  }
  foreach(var item in found.Items)log.WriteLine(item.Id+" "+item.Full);
  var ids=new[]{"frames","png","jpg","wav","mp3","pcm","video","fflog","node","py","model","duplicate","archive","parts"};
  foreach(string id in ids){
   check(found.Items.Count(x=>x.Id==id)==1,"manual "+id);
   var off=cfg with {Rules=new(){{id,0}}};
   check(!eg.Scan(off,manual).Items.Any(i=>i.Id==id),"switch off "+id);
  }
  check(!found.Items.Any(i=>i.Full.Contains("originals")||i.Full.Contains("inputs")||i.Full.EndsWith("keep.jpg")||i.Full.EndsWith(".key")),"protected file boundaries");
  check(eg.Scan(cfg).Items.Count==0,"manual extras never enter weekly by default");
  Create("packed/sub/copy.dat","changed");Create("range3","xxx");
  check(!eg.Scan(cfg,manual).Items.Any(i=>i.Id is "parts" or "archive"),"changed extract and fragment skipped");
  var dup=found.Items.Single(i=>i.Id=="model");
  File.WriteAllText(dup.Keeper!,"changed");
  check(eg.Clean(cfg,[dup],log.WriteLine,manual).count==0&&File.Exists(dup.Full),"model preserved if keeper changes");
  for(int j=0;j<640;j++)Create($"pkg/node_modules/lib/example{j}.js","// fixture");
  var node=eg.Scan(cfg,manual).Items.Single(x=>x.Id=="node");
  using(var cancel=new CancellationTokenSource()){
   bool started=false;
   var done=eg.Clean(cfg,[node],log.WriteLine,manual,cancel.Token,step=>{
    if(step.Files>=640&&step.Checked==0){started=true;cancel.Cancel();}
   });
   check(started&&done.count==0&&Directory.Exists(node.Full),"stop inside large dependency verification");
  }
  bool changed=false;
  var result=eg.Clean(cfg,[node],log.WriteLine,manual,default,step=>{
   if(step.Files>0&&step.Checked==step.Files){Create("pkg/node_modules/lib/late.txt","new");changed=true;}
  });
  check(changed&&result.count==0&&Directory.Exists(node.Full),"skip dependency directory changed during check");
  var updatedNode=eg.Scan(cfg,manual).Items.Single(x=>x.Id=="node");
  using(var locked=new FileStream(Path.Combine(node.Full,"lib","example320.js"),FileMode.Open,FileAccess.Read,FileShare.None)){
   check(eg.Clean(cfg,[updatedNode],log.WriteLine,manual).count==0&&Directory.Exists(node.Full),"locked dependency retained during parallel checks");
  }
  using(var cancel=new CancellationTokenSource()){
   var reached=false;
   var stopped=eg.Clean(cfg,[updatedNode],log.WriteLine,manual,cancel.Token,step=>{
    if(step.Phase=="移入回收站"){reached=true;cancel.Cancel();}
   });
   check(reached&&stopped.count==0&&Directory.Exists(node.Full),"valid dependency reaches move stage and can still be stopped");
  }
  var p=Path.Combine(root,"fake-profile");
  foreach(var (name,id) in new[]{("GPUCache","appgpu"),("Code Cache","appcode"),("Cache/Cache_Data","apphttp"),("remote_plugin_catalog","appmeta")}){
   var sub=Path.Combine(p,name);Directory.CreateDirectory(sub);
   File.WriteAllText(Path.Combine(sub,id=="appmeta"?"aabbccddeeff1122.json":"index"),"t");
   var t=new Tree(sub);t.Read(new DirectoryInfo(sub));check(Engine.CacheShape(t,id),"normal "+id);
   File.WriteAllText(Path.Combine(sub,"photo.png"),"untouched");
   t=new Tree(sub);t.Read(new DirectoryInfo(sub));check(!Engine.CacheShape(t,id),"unrecognized files protected "+id);
  }
  var app=new Options{DefaultRoots=false,CacheRoots=[p,p],Roots=[data,data]};
  var locations=Paths.Locations(app);
  check(Paths.Caches(locations).Count(x=>x.full.StartsWith(p))==4,"discovery multiple cache classes without double counting");
  check(locations.Count(x=>x.Role=="工作区")==1,"custom project root dedup");
  var restart=System.Text.Json.JsonSerializer.Deserialize<Options>(System.Text.Json.JsonSerializer.Serialize(cfg with{Autostart=true,Tray=true}));
  check(restart!.Autostart&&restart.Tray,"startup preference persists");
 }
}
#endif
