#if DEBUG
namespace Sift;
static class Tests {
 public static int Run(){
  using var log=new StreamWriter("tests.txt"){AutoFlush=true};
  void Check(bool test,string what){
   if(!test)throw new Exception("FAIL "+what);
   log.WriteLine("PASS "+what);
  }
  try{
   var root=Path.GetFullPath("fixture-"+Guid.NewGuid().ToString("N")[..12]);
   var homes=new[]{"primary","replica","third"}.Select(d=>Path.Combine(root,d)).ToArray();
   foreach(var h in homes)Directory.CreateDirectory(h);
   var older=DateTime.UtcNow.AddDays(-45);
   string W(int i,string name)=>Path.Combine(homes[i],"2025-01-05",name,"work");
   void FileAt(string w,string file,string data="test"){
    var p=Path.Combine(w,file);Directory.CreateDirectory(Path.GetDirectoryName(p)!);File.WriteAllText(p,data);
    File.SetLastWriteTimeUtc(p,older);
   }
   void Age(string w){foreach(var d in Directory.GetDirectories(w,"*",SearchOption.AllDirectories)) Directory.SetLastWriteTimeUtc(d,older);Directory.SetLastWriteTimeUtc(w,older);}
   var npm=@"npm-cache\_cacache\index-v5\ab\ce\"+new string('a',60);
   var wp=@"site\node_modules\.cache\webpack\prod\0.pack";
   var cache=W(0,"sample");
   FileAt(cache,npm);FileAt(cache,wp);Age(cache);
   var unsafeW=W(0,"unsafe");
   FileAt(unsafeW,wp);FileAt(unsafeW,npm);FileAt(unsafeW,@"npm-cache\original.jpg");FileAt(unsafeW,@"site\node_modules\.cache\webpack\myfilm.mp4");Age(unsafeW);
   FileAt(W(0,"new"),npm);FileAt(Path.Combine(homes[0],"2025-01-05","sample","outputs"),npm);
   foreach(int i in new[]{0,1,2}){
    var w=W(i,"media");
    FileAt(w,"asr.py","memmap .pcm .jsonl");FileAt(w,"0.pcm",i==2?"unmatched":"test");FileAt(w,"0.jsonl");
    FileAt(w,"video.cjs","fs.writeFileSync frames/ frame.data");
    FileAt(w,@"frames\0.jpg");FileAt(w,@"frames\1.jpg");FileAt(w,@"frames\list.txt","file '0.jpg'\nduration 1\nfile '1.jpg'\nduration 1\n");
    if(i==2)FileAt(w,@"frames\my_photo.jpg");
    Age(w);
   }
   var lng=W(0,"very-long-name-to-force-legacy-Windows-length-limit-"+new string('x',60));
   FileAt(lng,@"npm-cache\_cacache\content-v2\sha512\ab\ce\"+new string('a',124));Age(lng);
   var engine=new Engine(homes);var cfg=new Options{Rules=Catalog.All.ToDictionary(rule=>rule.Id,rule=>rule.Legacy?2:0)};var r=engine.Scan(cfg);
   Check(r.Notes.Any(line=>line.Contains("路径过长")),"overlong cache excluded before submission");
   foreach(var c in r.Items)log.WriteLine(c.Full);
   Check(r.Items.Count==4&&r.Items.Count(i=>i.Keeper!=null)==2,"2 known caches and 2 identical generated copies, protected unknowns and outputs");
   Check(!r.Items.Any(i=>i.Full.StartsWith(W(0,"media"))||i.Full.StartsWith(W(2,"media"))),"keep primary, originals and differing media");
   Check(engine.Scan(cfg with {Rules=Catalog.All.ToDictionary(x=>x.Id,_=>0)}).Items.Count==0,"disabled rules");
   var fresh=new Review(true,false);
   var manual=engine.Scan(cfg,fresh);
   Check(manual.Items.Count==5&&manual.Items.All(i=>!i.Full.StartsWith(unsafeW)),"immediate mode only adds new, recognized cache");
   var recent=manual.Items.Single(i=>i.Full.StartsWith(W(0,"new")));
   using(var stop=new CancellationTokenSource()){
    Check(engine.Clean(cfg,[recent],_=>stop.Cancel(),fresh,stop.Token).count==0&&Directory.Exists(recent.Full),"exit cancels a pending move");
   }
   Check(engine.Clean(cfg,[recent],log.WriteLine).count==0&&Directory.Exists(recent.Full),"weekly rejects unexpired manual selection");
   Check(engine.Clean(cfg,[recent],log.WriteLine,fresh).count==1&&!Directory.Exists(recent.Full),"manual recycle bypasses age only");
   var duplicate=r.Items.Single(i=>i.Id=="dframes");
   Directory.SetLastWriteTimeUtc(W(1,"media"),DateTime.UtcNow);
   Check(!engine.Scan(cfg).Items.Contains(duplicate)&&engine.Scan(cfg,fresh).Items.Contains(duplicate),"media: weekly protects, manual allows");
   Check(engine.Clean(cfg,[duplicate],log.WriteLine,fresh).count==1&&Directory.Exists(Path.Combine(W(0,"media"),"frames")),"manual media recycle keeps master");
   Age(W(1,"media"));
   FileAt(W(0,"media"),"0.pcm","changed");Age(W(0,"media"));
   Check(engine.Clean(cfg,r.Items.Where(i=>i.Id=="dpcm"),log.WriteLine).count==0,"changed master kept");
   FileAt(cache,@"site\node_modules\.cache\webpack\new.mp4");Age(cache);
   Check(engine.Clean(cfg,r.Items.Where(i=>i.Kind.Contains("webpack")),log.WriteLine).count==0,"unknown child during recheck");
   var one=r.Items.Single(i=>i.Kind.StartsWith("npm"));
   using(var locked=new FileStream(Path.Combine(cache,npm),FileMode.Open,FileAccess.Read,FileShare.None))
     Check(engine.Clean(cfg,[one],log.WriteLine).count==0,"locked file retained");
   Check(engine.Clean(cfg,[one],log.WriteLine).count==1 && !Directory.Exists(one.Full),"Windows recycle operation on synthetic npm cache");
   Check(File.Exists(Path.Combine(unsafeW,@"npm-cache\original.jpg")),"original retained");
   MoreTests.Run(homes,root,log,Check);
   return 0;
  }catch(Exception e){log.WriteLine(e);return 1;}
 }
}
#endif
