using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
namespace Sift;
public partial class Desk{
 readonly Dictionary<string,(CheckBox scan,CheckBox? auto)> controlMap=new();
 List<string> extra=[],caches=[],packages=[];
 string selectedKind="";
 string[] filterIds=[];
 readonly HashSet<Item> included=new();
 bool rebinding;
 Button? activeTab;
 void SwitchTab(object sender,RoutedEventArgs e)=>ShowTab((Button)sender);
 void ShowTab(Button b){
  activeTab=b;
  foreach(var (button,panel) in new (Button,FrameworkElement)[]{(GeneralTab,GeneralPane),(CategoryTab,CategoryPane),(PathTab,PathPane)}){
   button.Foreground=ColorOf(button==b?"#F0F4FF":"#AAB1C5");
   button.Background=button==b?ColorOf("#30394F"):Brushes.Transparent;
   panel.Visibility=button==b?Visibility.Visible:Visibility.Collapsed;
  }
  Hint.Text=b==GeneralTab?"关闭自启动不影响每周任务":b==CategoryTab?"横线表示仅限手动，悬停查看条件":"箭头指向实际位置，同一路径只计一次";
  Hint.ToolTip=Hint.Text;
  if(b==PathTab)DrawPaths();
 }
 void TrayChanged(object s,RoutedEventArgs e){if(TrayToggle.IsChecked!=true)AutoToggle.IsChecked=false;}
 void AutoChanged(object s,RoutedEventArgs e){if(AutoToggle.IsChecked==true)TrayToggle.IsChecked=true;}
 TextBlock HeadingRow(string text)=>new(){Text=text,Foreground=ColorOf("#8CAAEB"),FontSize=12,Margin=new Thickness(0,11,0,6)};
 void InitSettings(){
  extra=opts.Roots.ToList();caches=opts.CacheRoots.ToList();packages=opts.Packages.ToList();
  TrayToggle.IsChecked=opts.Tray;AutoToggle.IsChecked=opts.Autostart&&Startup.Active();
  DefaultPaths.IsChecked=opts.DefaultRoots;
  controlMap.Clear();TypeList.Children.Clear();
  foreach(var g in Catalog.All.GroupBy(x=>x.Group)){
   TypeList.Children.Add(HeadingRow(g.Key));
   foreach(var rule in g){
    var line=new DockPanel{Height=35,ToolTip=rule.Note,Background=Brushes.Transparent};
    var scan=new CheckBox{IsChecked=opts.Mode(rule.Id)>0,HorizontalAlignment=HorizontalAlignment.Center,ToolTip="识别"+rule.Title};
    var auto=rule.Auto?new CheckBox{IsChecked=opts.Mode(rule.Id)==2,HorizontalAlignment=HorizontalAlignment.Center,ToolTip="加入每周清理"}:null;
    controlMap[rule.Id]=(scan,auto);
    if(auto!=null){
     scan.Unchecked+=(_,_)=>auto.IsChecked=false;
     auto.Checked+=(_,_)=>scan.IsChecked=true;
    }
    void Right(UIElement child,double w){var box=new Grid{Width=w};box.Children.Add(child);DockPanel.SetDock(box,Dock.Right);line.Children.Add(box);}
    Right((UIElement?)auto??new TextBlock{Text="—",Foreground=ColorOf("#737F98"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center},46);
    Right(scan,68);
    long size=report?.Items.Where(i=>i.Id==rule.Id).Sum(i=>i.Bytes)??0;
    if(rule.Id.StartsWith("app")&&report!=null)size=Paths.Caches(report.Locations).Where(x=>x.id==rule.Id).Sum(x=>report.CacheSizes.GetValueOrDefault(x.full));
    if(size>0)Right(new TextBlock{Text=Engine.Size(size),Style=(Style)FindResource("Sub"),HorizontalAlignment=HorizontalAlignment.Right},78);
    line.Children.Add(new TextBlock{Text=rule.Title,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
    TypeList.Children.Add(line);
   }
  }
  ShowTab(GeneralTab);
 }
 Options EditOptions()=>opts with{Enabled=On.IsChecked==true,Day=(int)Week.Tag,Hour=(int)Hour.Tag,CacheDays=(int)CacheAge.Tag,MediaDays=(int)MediaAge.Tag,
  Rules=controlMap.ToDictionary(x=>x.Key,x=>x.Value.scan.IsChecked!=true?0:x.Value.auto?.IsChecked==true?2:1),
  Tray=TrayToggle.IsChecked==true,Autostart=AutoToggle.IsChecked==true,DefaultRoots=DefaultPaths.IsChecked==true,Roots=extra.ToArray(),CacheRoots=caches.ToArray(),Packages=packages.ToArray()};
 void AddRoot(object s,RoutedEventArgs e)=>AddDirectory(extra);
 void AddCache(object s,RoutedEventArgs e)=>AddDirectory(caches);
 void AddDirectory(List<string> list){
  var dlg=new Microsoft.Win32.OpenFolderDialog{Title=list==extra?"选择包含日期文件夹的 Codex 工作区":"选择 cache 目录或 Codex 桌面版用户目录"};
  if(dlg.ShowDialog(this)!=true)return;
  var p=dlg.FolderName;
  if(Paths.Physical(p) is not {} actual||Paths.Danger(actual)){MessageBox.Show(this,"请选择本地工作区或缓存目录。");return;}
  if(list==caches&&!Paths.Meta.Concat(Paths.Browser.Keys).Any(n=>Directory.Exists(Path.Combine(actual,n)))){MessageBox.Show(this,"未发现支持的 Codex 缓存结构。");return;}
  if(!list.Contains(p,StringComparer.OrdinalIgnoreCase))list.Add(p);
  DrawPaths();
 }
 void AddPackage(object s,RoutedEventArgs e){
  var dlg=new Microsoft.Win32.OpenFileDialog{Title="用于比对下载分片的完整文件（只读）",Multiselect=true};
  if(dlg.ShowDialog(this)!=true)return;
  foreach(var p in dlg.FileNames)if(Paths.IsLocal(p)&&!packages.Contains(p,StringComparer.OrdinalIgnoreCase))packages.Add(p);
  DrawPaths();
 }
 void UpdatePaths(object s,RoutedEventArgs e)=>DrawPaths();
 void DrawPaths(){
  PathList.Children.Clear();
  var cfg=EditOptions();var locations=Paths.Locations(cfg);
  void Row(string display,string full,List<string>? list=null){
   var grid=new DockPanel{MinHeight=26,Margin=new Thickness(0,2,0,1)};
   if(list!=null){
    var remove=new Button{Content="×",Style=(Style)FindResource("SoftRemove"),ToolTip="从扫描位置移除，不删除文件"};
    remove.Click+=(_,_)=>{list.Remove(full);DrawPaths();};DockPanel.SetDock(remove,Dock.Right);grid.Children.Add(remove);
   }
   var text=new TextBlock{Text=display,ToolTip=display,VerticalAlignment=VerticalAlignment.Center,FontSize=12.5,Foreground=ColorOf("#D0D6E6"),TextWrapping=TextWrapping.Wrap,Cursor=Cursors.Hand};
   text.MouseLeftButtonUp+=(_,_)=>{if(Directory.Exists(full))Open("explorer.exe",full);else if(File.Exists(full))Open("explorer.exe",Path.GetDirectoryName(full)!);};
   grid.Children.Add(text);PathList.Children.Add(grid);
  }
  PathList.Children.Add(HeadingRow("工作区"));
  foreach(var l in locations.Where(l=>l.Role=="工作区"&&!extra.Contains(l.From)))Row(l.Display,l.From);
  foreach(var x in extra)Row(locations.FirstOrDefault(l=>l.From==x)?.Display??x+"  ·  未找到或已合并",x,extra);
  var header="应用缓存  ·  "+Engine.Size(report?.AppSize??0)+(report?.AppBusy==true?"  ·  Codex 运行中，仅统计":"");
  PathList.Children.Add(HeadingRow(header));
  foreach(var l in locations.Where(l=>l.Role!="工作区"&&!caches.Contains(l.From))){
   long size=Paths.Caches(new[]{l}).Sum(x=>report?.CacheSizes.GetValueOrDefault(x.full)??0L);
   Row(l.Role+"   "+Engine.Size(size)+"\n"+l.Display,l.From);
  }
  foreach(var x in caches)Row(locations.FirstOrDefault(l=>l.From==x)?.Display??x+"  ·  未找到或已合并",x,caches);
  if(packages.Count>0)PathList.Children.Add(HeadingRow("完整文件 · 只读"));
  foreach(var x in packages)Row(x,x,packages);
 }
 void FilterMenu(object s,RoutedEventArgs e){
  if(report==null)return;
  choice=TypeFilter;filterIds=new[]{""}.Concat(report.Items.Select(i=>i.Id).Distinct()).ToArray();
  Choices.ItemsSource=filterIds.Select(id=>id==""?"全部类型":Catalog.ById[id].Title).ToArray();
  Choices.SelectedIndex=Array.IndexOf(filterIds,selectedKind);
  Picker.PlacementTarget=choice;Picker.IsOpen=true;Choices.Focus();
 }
 void Remember(){
  var selected=Rows.SelectedItems.Cast<Item>().ToHashSet();
  foreach(Item item in Rows.Items){
   if(selected.Contains(item)){included.Add(item);excluded.Remove(item);}
   else {included.Remove(item);excluded.Add(item);}
  }
 }
 void BindItems(){
  if(report==null)return;
  if(!report.Items.Any(i=>i.Id==selectedKind))selectedKind="";
  TypeFilter.Content=selectedKind==""?"全部 ▾":Catalog.ById[selectedKind].Title+" ▾";
  TypeFilter.ToolTip=TypeFilter.Content;
  var updated=report.Items.Where(i=>selectedKind==""||i.Id==selectedKind).OrderByDescending(i=>i.Bytes).ToArray();
  if(Rows.ItemsSource==null||!Rows.Items.Cast<Item>().SequenceEqual(updated)){
   rebinding=true;
   try{
    Rows.ItemsSource=updated;
    foreach(var i in updated)if(included.Contains(i)||i.Suggested&&!excluded.Contains(i))Rows.SelectedItems.Add(i);
   }finally{rebinding=false;}
  }
  Populate();Selected(Rows,null!);
 }
}
