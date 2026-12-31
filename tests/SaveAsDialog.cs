using System;
using System.Reflection;
using System.Collections;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Text;
using System.IO;
class DialogTest {
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string name);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
 [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr z,int x,int y,int w,int hgt,int flags);
 [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
 [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
 static Process child;
 static IntPtr OwnDialog(){
  IntPtr h=IntPtr.Zero;
  while((h=FindWindowEx(IntPtr.Zero,h,"#32770",null))!=IntPtr.Zero){
   uint pid;GetWindowThreadProcessId(h,out pid);if(pid==child.Id)return h;
  }
  return IntPtr.Zero;
 }

 static readonly Assembly app=Assembly.LoadFrom("DesktopShelf.exe");
 static readonly Type shelf=app.GetType("Shelf"),target=app.GetType("SaveTargets"),pins=app.GetType("DocumentPins"),linked=app.GetType("LinkedFiles");
 const BindingFlags flags=BindingFlags.Public|BindingFlags.Static|BindingFlags.Instance|BindingFlags.NonPublic;
 static object Call(object o,string name,params object[] args){return (o as Type??o.GetType()).GetMethod(name,flags).Invoke(o is Type?null:o,args);}
 static void Set(Type t,string name,object value){t.GetField(name,flags).SetValue(null,value);}
 static object Get(object o,string name){return (o as Type??o.GetType()).GetField(name,flags).GetValue(o is Type?null:o);}
 static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
 [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")]static extern IntPtr GetDlgItem(IntPtr h,int id);

 static void Negative(string root,bool open){
  using(FileDialog dlg=open?(FileDialog)new OpenFileDialog():new SaveFileDialog())
  using(var timer=new Timer{Interval=80}){
   dlg.Title="另存为...";dlg.InitialDirectory=root;dlg.FileName="cancel.txt";dlg.RestoreDirectory=true;
   int count=0;Exception error=null;
   Set(target,"ActiveDialog",new Func<IntPtr>(OwnDialog));
   timer.Tick+=delegate{
    var h=OwnDialog();if(h==IntPtr.Zero)return;
    SetWindowPos(h,IntPtr.Zero,-25000,-25000,0,0,0x15);
    if(++count!=5)return;
    try{
     Call(target,"Tick");
     var bar=(Form)Get(target,"bar");
     if(open)Check(bar==null,"Open dialog excluded even with Save As title");
     else {
      Check(bar!=null&&bar.Visible,"cancel test has active bar");
      Call(((Button[])Get(bar,"buttons"))[4],"OnClick",EventArgs.Empty);
      Call(bar.Controls["dismiss"],"OnClick",EventArgs.Empty);
      Call(target,"Tick");
      Check(!bar.Visible,"close stays hidden on this dialog");
     }
    }catch(Exception ex){error=ex;}
    finally{PostMessage(h,0x10,IntPtr.Zero,IntPtr.Zero);}
   };
   timer.Start();var status=dlg.ShowDialog();timer.Stop();Call(target,"Dismiss");
   if(error!=null)throw error;
   Check(status==DialogResult.Cancel&&!Directory.EnumerateFiles(root).Any(),"no files on cancel");
  }
 }
 static void Run(string root){
  string docs=Directory.CreateDirectory(Path.Combine(root,"文档")).FullName;
  string desk=Directory.CreateDirectory(Path.Combine(root,"桌面")).FullName;
  string original=Directory.CreateDirectory(Path.Combine(desk,"原目录")).FullName;
  string custom=Directory.CreateDirectory(Path.Combine(root,"绑定保存目录")).FullName;
  string store=Path.Combine(root,"pins.txt"), config=Path.Combine(root,"groups.txt");
  File.WriteAllLines(config,new[]{"[设计与修图]","[影音与创作]","[AI 与开发]","[办公与沟通]","[浏览与工具]"});
  Set(shelf,"Desk",desk);Set(shelf,"Shared",Directory.CreateDirectory(Path.Combine(root,"shared")).FullName);
  Set(shelf,"config",config);Set(pins,"Storage",store);Set(app.GetType("Cleanup"),"Storage",Path.Combine(root,"removed.txt"));Set(target,"documents",docs);
  Call(pins,"SaveDirectory",4,custom);
  Call(shelf,"Load",true);
  // Only target a dialog belonging to this test's child process.
  Set(target,"ActiveDialog",new Func<IntPtr>(OwnDialog));
  var exe=Assembly.GetExecutingAssembly().Location;
  using(child=Process.Start(new ProcessStartInfo(exe,"save \""+original+"\""){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8})){
   var t=new Timer{Interval=60};int ticks=0;
   Exception error=null;bool done=false;string expected=null;
   t.Tick+=delegate{
    var h=OwnDialog();if(h==IntPtr.Zero)return;
    SetWindowPos(h,IntPtr.Zero,-25000,-25000,0,0,0x15);
    if(++ticks<8)return;
    if(error!=null||ticks>90){PostMessage(h,0x10,IntPtr.Zero,IntPtr.Zero);return;}
    if(done){if(ticks==17)PostMessage(GetDlgItem(h,1),0xf5,IntPtr.Zero,IntPtr.Zero);return;}
    try{
     var front=GetForegroundWindow();
     IntPtr edit=(IntPtr)Call(target,"EditorFor",h);
     Check(edit!=IntPtr.Zero,"filename edit detected");
     Call(target,"Tick");
     var bar=(Form)Get(target,"bar");
     Check(bar!=null&&bar.Visible&&GetForegroundWindow()==front,"toolbar without stealing focus");
     var buttons=(Button[])Get(bar,"buttons");
     Check(buttons.Length==6&&buttons[3].Text=="AI 与开发","six matching groups");
     using(var bmp=new Bitmap(bar.Width,bar.Height)){bar.DrawToBitmap(bmp,new Rectangle(0,0,bmp.Width,bmp.Height));bmp.Save("save-targets.png");}
     SendMessage(buttons[4].Handle,0x201,(IntPtr)1,(IntPtr)0x000a000a);
     SendMessage(buttons[4].Handle,0x202,IntPtr.Zero,(IntPtr)0x000a000a);
     string file=(string)Call(target,"Read",edit,1024);
     Check(Path.GetDirectoryName(file)==custom,"existing destination reused");
     SendMessage(buttons[3].Handle,0x201,(IntPtr)1,(IntPtr)0x000a000a);
     SendMessage(buttons[3].Handle,0x202,IntPtr.Zero,(IntPtr)0x000a000a);
     Check(GetForegroundWindow()==front,"clicks do not take foreground focus");
     expected=Path.Combine(docs,"桌面分类框","AI 与开发","微信图片_测试样例.png");
     string chosen=(string)Call(target,"Read",edit,1024);
     Check(chosen==Path.ChangeExtension(expected,null)||chosen==expected,"change group keeps basename");
     Check(!File.Exists(expected)&&!File.Exists(Path.Combine(original,Path.GetFileName(expected))),"selection does not save");
     using(var bmp=new Bitmap(bar.Width,bar.Height)){bar.DrawToBitmap(bmp,new Rectangle(0,0,bmp.Width,bmp.Height));bmp.Save("save-selected.png");}
     done=true;

    }catch(Exception e){error=e;PostMessage(h,0x10,IntPtr.Zero,IntPtr.Zero);}
   };
   t.Start();
   while(!child.HasExited){Application.DoEvents();System.Threading.Thread.Sleep(10);}
   t.Stop();t.Dispose();Call(target,"Dismiss");
   string returned=child.StandardOutput.ReadToEnd().Trim();
   if(error!=null)throw error;
   Check(child.ExitCode==0&&expected!=null&&returned==expected,"Windows returns selected group and .png extension");
   using(var image=new Bitmap(2,2)){image.Save(returned,System.Drawing.Imaging.ImageFormat.Png);}
   Action poll=delegate{
    for(int i=0;i<100&&(bool)Get(linked,"busy");i++){Application.DoEvents();System.Threading.Thread.Sleep(10);}
    Call(linked,"Poll");
    for(int i=0;i<100&&(bool)Get(linked,"busy");i++){Application.DoEvents();System.Threading.Thread.Sleep(10);}
   };
   poll();
   var group=((IList)Get(shelf,"Groups"))[3];
   Check(((IList)Get(group,"Items")).Cast<object>().Any(e=>(string)Get(e,"Full")==expected),"saved picture appears in targeted group");
   Check(!Directory.EnumerateFiles(original).Any()&&!Directory.EnumerateFiles(custom).Any(),"previous locations untouched");
  }
  child=Process.GetCurrentProcess();
  Negative(custom,true);Negative(custom,false);
  Check(!Directory.EnumerateFiles(custom).Any(),"cancel leaves bound directory untouched");
  var existing=Directory.CreateDirectory(Path.Combine(docs,"桌面分类框","设计与修图")).FullName;
  Check((string)Call(target,"EnsureDirectory",1)==existing+" (2)","avoid existing unbound folder");
  Check((string)Call(target,"EnsureDirectory",1)==existing+" (2)","new destination persists");
  for(int i=0;i<6;i++)Check(Directory.Exists((string)Call(target,"EnsureDirectory",i)),"destination for group "+i);
  foreach(string bad in new[]{"..","a|b","*.png","name\\.."}){
   bool blocked=false;
   try{Call(target,"Leaf",bad);}catch(TargetInvocationException){blocked=true;}
   Check(blocked,"reject invalid leaf "+bad);
  }
 }
 [STAThread]static int Main(string[] args){
  if(args.Length==2&&args[0]=="save"){
   Application.EnableVisualStyles();
   Console.OutputEncoding=new UTF8Encoding(false);
   using(var watchdog=new Timer{Interval=15000})
   using(var dlg=new SaveFileDialog{Title="另存为...",InitialDirectory=args[1],FileName="微信图片_测试样例",Filter="图片文件|*.png",RestoreDirectory=true}){
    watchdog.Tick+=delegate{Environment.Exit(2);};watchdog.Start();
    if(dlg.ShowDialog()!=DialogResult.OK)return 1;
    Console.WriteLine(dlg.FileName);return 0;
   }
  }
  Application.EnableVisualStyles();
  string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"ShelfSaveQA-"+Guid.NewGuid().ToString("N"))).FullName;
  try{Run(root);return 0;}catch(Exception ex){Console.WriteLine(ex);return 1;}
  finally{if(Path.GetFullPath(root).StartsWith(Path.Combine(Path.GetTempPath(),"ShelfSaveQA-"),StringComparison.OrdinalIgnoreCase))Directory.Delete(root,true);}
 }
}