using System.Windows;
using System.Windows.Automation;
using System.Text.Json;
namespace Sift;
public partial class Desk {
 record SizePreference(double Width,double Height);
 static string SizeFile=>Path.Combine(Store.Home,"window.json");
 void ConfigureWindow(bool remember){
  if(remember){
   try{
    if(File.Exists(SizeFile)&&JsonSerializer.Deserialize<SizePreference>(File.ReadAllText(SizeFile)) is {} size){
     var area=SystemParameters.WorkArea;
     Width=Math.Clamp(size.Width,MinWidth,Math.Max(MinWidth,area.Width));
     Height=Math.Clamp(size.Height,MinHeight,Math.Max(MinHeight,area.Height));
    }
   }catch{}
   Closing+=(_,_)=>{
    try{
     var bounds=RestoreBounds;
     if(!bounds.IsEmpty&&bounds.Width>=MinWidth&&bounds.Height>=MinHeight)
      File.WriteAllText(SizeFile,JsonSerializer.Serialize(new SizePreference(bounds.Width,bounds.Height)));
    }catch(IOException){}catch(UnauthorizedAccessException){}
   };
  }
  StateChanged+=(_,_)=>{
   if(WindowState==WindowState.Minimized)return;
   bool max=WindowState==WindowState.Maximized;
   Grip.Visibility=max?Visibility.Collapsed:Visibility.Visible;
   Frame.Margin=max?SystemParameters.WindowResizeBorderThickness:new Thickness(0);
   MaxButton.Content=max?"\uE923":"\uE922";
   MaxButton.ToolTip=max?"还原":"最大化";
   AutomationProperties.SetName(MaxButton,(string)MaxButton.ToolTip);
  };
 }
 void Maximize(object sender,RoutedEventArgs e)=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
}
