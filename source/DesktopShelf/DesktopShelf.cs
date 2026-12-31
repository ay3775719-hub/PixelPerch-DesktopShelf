using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Timer=System.Windows.Forms.Timer;

class Entry {
 public string Full,Name,Label,Section;
 public bool Folder,Broken;
 public string Caption { get {return Name+(Broken?"   ·  目标未找到":"");} }
 public bool Match(string s){return (Name+" "+Label+" "+Section).IndexOf(s,StringComparison.OrdinalIgnoreCase)>=0;}
 public void Run(){
  try {
   if(Broken && Shelf.MissingTarget(Full)) throw new IOException("这个快捷方式指向的位置已不存在，请检查原快捷方式。");
   if(Folder)Shelf.OpenFolder(Full);else Shelf.Launch(Full);
  }catch(Exception e){ MessageBox.Show(e.Message,Name,MessageBoxButtons.OK,MessageBoxIcon.Information); }
 }
}
class Section {
 public string Name;
 public Color Accent;
 public List<Entry> Items=new List<Entry>();
 public Section(string s,string color){Name=s;Accent=ColorTranslator.FromHtml(color);}
}
static class Shelf {
 public static readonly string Home=AppDomain.CurrentDomain.BaseDirectory;
 public static readonly string Desk=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
 static readonly string Shared=Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
 static string[] palette={"#FFD47C","#9FCEFF","#FFA593","#BCADFF","#7CE0C4","#87D9FF"};
 public static List<Section> Groups=new List<Section>();
 public static List<Entry> Others=new List<Entry>();
 public static IEnumerable<Entry> All { get {return Groups.SelectMany(g=>g.Items).Concat(Others);} }
 public static PanelWindow[] Panels=new PanelWindow[6];
 static Dictionary<string,Bitmap> icons=new Dictionary<string,Bitmap>();
 public static Font title=new Font("Microsoft YaHei UI",11.4f,FontStyle.Bold);
 public static Font small=new Font("Microsoft YaHei UI",9f);
 public static Font label=new Font("Microsoft YaHei UI",8.8f);
 public static Font symbol=new Font("Segoe Fluent Icons",12f);
 static string stamp="";
 static SearchForm finder;
 static string config=Path.Combine(Home,"分类.txt");
 public static bool Load(bool force){
  var desktop=new DirectoryInfo(Desk).GetFileSystemInfos().Where(Visible).ToList();
  var links=desktop.OfType<FileInfo>().Concat(new DirectoryInfo(Shared).GetFiles().Where(Visible)).Where(Link).ToList();
  var dirs=desktop.OfType<DirectoryInfo>().OrderByDescending(f=>f.LastWriteTimeUtc).ThenBy(f=>f.Name).ToList();
  var sig=File.GetLastWriteTimeUtc(config).Ticks+"|"+string.Join("|",desktop.Concat(links).Select(i=>i.FullName+i.LastWriteTimeUtc.Ticks));
  if(!force && stamp==sig)return false;
  Cleanup.Read();
  var groups=new List<Section>{new Section("桌面文件夹",palette[0])};
  foreach(var dir in dirs)groups[0].Items.Add(new Entry{Full=dir.FullName,Name=dir.Name,Label=dir.Name,Folder=true,Section=groups[0].Name});
  foreach(string str in File.ReadAllLines(config,Encoding.UTF8)){
   string line=str.Trim();
   if(line.Length==0 || line.StartsWith("#"))continue;
   if(line.StartsWith("[") && line.EndsWith("]")){
    if(groups.Count>=6)throw new InvalidDataException("请保留五个软件分类。");
    groups.Add(new Section(line.Trim('[',']'),palette[groups.Count]));continue;
   }
   if(groups.Count<2)continue;
   var parts=line.Split('|');
   var item=links.FirstOrDefault(l=>string.Equals(Path.GetFileNameWithoutExtension(l.Name),parts[0],StringComparison.OrdinalIgnoreCase));
   if(item==null)continue;
   AddLink(groups.Last(),item,parts.Length>1?parts[1]:parts[0]);links.Remove(item);
  }
  if(groups.Count!=6)throw new InvalidDataException("请保留五个软件分类。");
  foreach(var l in links)AddLink(groups.Last(),l,Path.GetFileNameWithoutExtension(l.Name));
  Others=desktop.OfType<FileInfo>().Where(f=>!Link(f)).Select(f=>new Entry{Full=f.FullName,Name=f.Name,Label=f.Name,Section="桌面文件"}).ToList();
  foreach(var group in groups)group.Items.RemoveAll(e=>Cleanup.Hidden(e)||(!e.Folder && e.Name=="桌面模式切换"));
  Groups=groups;stamp=sig;
  return true;
 }
 static bool Visible(FileSystemInfo i){return (i.Attributes & (FileAttributes.Hidden|FileAttributes.System))==0;}
 static bool Link(FileInfo f){return new[]{".lnk",".url",".appref-ms"}.Contains(f.Extension.ToLowerInvariant());}
 static object scripts;
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern uint GetFileAttributes(string path);
 public static bool MissingTarget(string file){
  if(!file.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))return false;
  object link=null;
  try{
   if(scripts==null)scripts=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
   link=((dynamic)scripts).CreateShortcut(file);
   string target=((dynamic)link).TargetPath;
   if(string.IsNullOrEmpty(target)||target.Length<3||target[1]!=':'||target[2]!='\\')return false;
   if(new DriveInfo(target.Substring(0,3)).DriveType!=DriveType.Fixed)return false;
   if(GetFileAttributes(target)!=0xffffffff)return false;
   int error=Marshal.GetLastWin32Error();return error==2||error==3;
  }catch{return false;}
  finally{if(link!=null&&Marshal.IsComObject(link))Marshal.ReleaseComObject(link);}
 }
 static void AddLink(Section g,FileInfo file,string label){
  string name=Path.GetFileNameWithoutExtension(file.Name);
  bool broken=MissingTarget(file.FullName);
  g.Items.Add(new Entry{Full=file.FullName,Label=label,Name=name,Section=g.Name,Broken=broken});
 }
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct Info{
  public IntPtr icon;public int idx;public uint attrs;
  [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]public string title;
  [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)]public string type;
 }
 [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern IntPtr SHGetFileInfo(string file,uint attrs,ref Info info,uint size,uint flags);
 [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr h);
 public static Bitmap GetIcon(Entry e){
  string key=e.Full; Bitmap b;
  if(icons.TryGetValue(key,out b))return b;
  Info si=new Info();
  try{
   if(e.Name.StartsWith("LAVdata")||e.Broken||!e.Full.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))
    SHGetFileInfo("software.exe",128,ref si,(uint)Marshal.SizeOf(si),0x110);
   else SHGetFileInfo(key,0,ref si,(uint)Marshal.SizeOf(si),0x100);
   if(si.icon!=IntPtr.Zero){using(Icon ic=Icon.FromHandle(si.icon))b=ic.ToBitmap();}
  }catch{}finally{if(si.icon!=IntPtr.Zero)DestroyIcon(si.icon);}
  if(b==null)b=SystemIcons.Application.ToBitmap();
  icons[key]=b;return b;
 }
 public static void Launch(string path){
  var th=new Thread(delegate(){ try{Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}catch(Exception e){MessageBox.Show(e.Message,"无法打开");}});
  th.SetApartmentState(ApartmentState.STA);th.Start();
 }
 public static void Browse(){OpenExplorer(Desk,false);}
 public static void Search(bool folder){
  if(finder==null||finder.IsDisposed)finder=new SearchForm();
  finder.Open(folder);
 }

 public static PanelWindow Browser;
 static Rectangle browserRect;
 static float zoom=1;
 public static void OpenFolder(string path){
  if(Browser==null||!Browser.Alive){
   Browser=new PanelWindow(6,PanelWindow.FindDesktop(),browserRect,zoom);
  }
  Browser.Navigate(path);
 }
 public static void CloseBrowser(){
  if(Browser!=null){Browser.ClosePanel();Browser=null;}
 }
 public static void RefreshView(){RefreshCategories();if(Browser!=null && Browser.Alive)Browser.RefreshFolder();}
 public static void RefreshCategories(){
  try{
   Load(true);
   foreach(var p in Panels)if(p!=null){p.ClearSelection();p.Draw();}
   if(finder!=null&&!finder.IsDisposed&&finder.Visible)finder.Filter();
  }catch(Exception e){MessageBox.Show(e.Message,"刷新分类区");}
 }
 public static void OpenExplorer(string path,bool select){
  if(!Directory.Exists(path)&&!File.Exists(path)){MessageBox.Show("这个项目已经被移动或删除，请刷新分类区。");return;}
  var explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
  Process.Start(explorer,(select?"/select,":"")+"\""+path+"\"");
 }
 public static void Guard(Action action){
  try{action();}catch(Exception e){MessageBox.Show(e.Message,"桌面分类区",MessageBoxButtons.OK,MessageBoxIcon.Information);}
 }

 static Rectangle Work(){var r=Screen.PrimaryScreen.WorkingArea;var b=Screen.PrimaryScreen.Bounds;return Rectangle.FromLTRB(r.Left,r.Top,r.Right,Math.Min(r.Bottom,b.Bottom-74));}
 static void Setup(){
  IntPtr host=PanelWindow.FindDesktop();

  var work=Work();float scale=Math.Min(1.0f,Math.Min(work.Width/1450f,work.Height/860f));
  int w=(int)(388*scale),h=(int)(238*scale),gap=(int)(22*scale);
  int top=work.Top+(work.Height-3*h-2*gap)/2;
  int side=Math.Min(58,(int)(work.Width*.033));
  CloseBrowser();zoom=scale;browserRect=new Rectangle(work.Left+side+w+gap,top,(int)(542*scale),(int)(756*scale));
  for(int i=0;i<6;i++){
   if(Panels[i]!=null)Panels[i].ClosePanel();
   Panels[i]=new PanelWindow(i,host,new Rectangle(i<3?work.Left+side:work.Right-side-w,top+i%3*(h+gap),w,h),scale);
  }
 }
 public static void Reload(){
  try{Load(true);foreach(var p in Panels){p.Page=0;p.Draw();}}
  catch(Exception e){MessageBox.Show(e.Message,"分类设置");}
 }
 static bool quitting=false;
 public static void Stop(){quitting=true;Application.ExitThread();}
 [STAThread]static int Main(string[] args){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  try {
   if(args.Length==3 && args[0]=="--guard")return DesktopMode.Watch(args);
   if(args.Contains("--original")){DesktopMode.RequestStop();return 0;}
   if(args.Contains("--check")){
    Load(true);
    var report=Groups.Select(g=>g.Name+" "+g.Items.Count).ToList();
    report.Add("entries "+All.Count()+" distinct "+All.Select(e=>e.Full).Distinct().Count());
    report.Add("broken "+All.Count(e=>e.Broken)+" searchPS "+All.Count(e=>e.Match("photoshop")));
    using(var snap=new Bitmap(820,776)){
     using(var gr=Graphics.FromImage(snap)){
      gr.Clear(Color.FromArgb(105,135,145));
      for(int i=0;i<6;i++){
       var test=new PanelWindow(i);using(Bitmap a=test.Render())gr.DrawImageUnscaled(a,14+404*(i/3),12+254*(i%3));
       for(int j=1;j<test.Pages;j++){test.Page=j;using(Bitmap a=test.Render()){}}
      }
     }
     snap.Save(Path.Combine(Home,"preview.png"),ImageFormat.Png);
    }
    File.WriteAllLines(Path.Combine(Home,"check.txt"),report,Encoding.UTF8);return 0;
   }
   if(!DesktopMode.Prepare(args.Contains("--toggle")))return 0;
   bool first;
   using(var guard=new Mutex(true,@"Local\DesktopShelf.Categories.1",out first)){
    if(!first){
     EventWaitHandle wake;
     if(EventWaitHandle.TryOpenExisting(@"Local\DesktopShelf.Refresh.1",out wake)){wake.Set();wake.Dispose();}
     return 0;
    }
    var refresh=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\DesktopShelf.Refresh.1");
    try{
    DesktopMode.Listen();
    Feedback.ShowNote("正在切换到玻璃桌面…","取消",DesktopMode.Cancel,0);
    if(DesktopMode.Cancelled())return 0;
    Load(true);
    foreach(var e in All.Where(e=>!e.Folder && e.Section!="桌面文件")){
     if(DesktopMode.Cancelled())return 0;
     GetIcon(e);
    }
    if(DesktopMode.Cancelled())return 0;
    Glass.Start();
    if(DesktopMode.Cancelled())return 0;
    Setup();
    if(DesktopMode.Cancelled())return 0;
    DesktopMode.Begin();
    Feedback.Dismiss();
    if(DesktopMode.Exiting())return 0;
    Rectangle old=Work();int ticks=0;
    var timer=new Timer(){Interval=125};
    int gone=0;
    timer.Tick+=delegate{
     if(quitting)return;
     if(Browser!=null)Browser.Hover();
     foreach(var p in Panels)p.Hover();
     if(DesktopMode.Exiting()){Stop();return;}
     if(++ticks%4!=0)return;
     if(!Glass.IsUp()){if(++gone>5){Stop();return;}}else gone=0;
     if(refresh.WaitOne(0)) {Setup();Reload();}
     var desk=PanelWindow.FindDesktop();
     DesktopMode.Maintain(desk);
     foreach(var panel in Panels)panel.EnsureDesktop(desk);
     if(Browser!=null)Browser.EnsureDesktop(desk);
     if(ticks%16!=0)return;
     if(Panels.Any(p=>!p.Alive)){Setup();return;}
     if(Work()!=old){old=Work();Setup();}
     if(ticks%80==0){try{if(Load(false))foreach(var p in Panels)p.Draw();}catch{}}
    };
    timer.Start();Application.Run();timer.Dispose();refresh.Dispose();
    }finally{
     Feedback.Dismiss();DesktopMode.End();Glass.Stop(false);CloseBrowser();foreach(var p in Panels)if(p!=null)p.ClosePanel();
    }
   }
   return 0;
  } catch(Exception e){File.WriteAllText(Path.Combine(Home,"error.txt"),e.ToString());if(args.Length==0||args.Contains("--toggle"))MessageBox.Show(e.Message,"桌面模式");return 1;}
 }
}

class SearchForm:Form{
 TextBox query=new TextBox();ListBox list=new ListBox();CheckBox dirs=new CheckBox();Label count=new Label();
 public SearchForm(){
  Text="桌面速查";Size=new Size(620,530);MinimumSize=Size; MaximumSize=Size;FormBorderStyle=FormBorderStyle.FixedDialog;
  StartPosition=FormStartPosition.CenterScreen;ShowInTaskbar=false;MinimizeBox=MaximizeBox=false;KeyPreview=true;
  BackColor=Color.FromArgb(26,37,44);ForeColor=Color.White;
  Font=new Font("Microsoft YaHei UI",10);
  var prompt=new Label(){Text="搜索桌面文件夹、软件和文件",Location=new Point(20,16),Size=new Size(332,26)};
  dirs.Text="只看文件夹";dirs.SetBounds(465,13,120,28);
  query.SetBounds(20,50,560,32);query.Font=new Font("Microsoft YaHei UI",12);
  list.SetBounds(20,94,560,345);list.BackColor=BackColor;list.ForeColor=ForeColor;list.BorderStyle=BorderStyle.None;list.ItemHeight=34;
  list.DrawMode=DrawMode.OwnerDrawFixed;list.IntegralHeight=false;
  list.DrawItem+=delegate(object s,DrawItemEventArgs ev){
   if(ev.Index<0)return;
   var item=(Entry)list.Items[ev.Index];var r=ev.Bounds;
   using(var b=new SolidBrush((ev.State&DrawItemState.Selected)!=0?Color.FromArgb(56,83,99):BackColor))ev.Graphics.FillRectangle(b,r);
   TextRenderer.DrawText(ev.Graphics,item.Caption,Font,new Rectangle(10,r.Y,390,34),Color.White,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
   TextRenderer.DrawText(ev.Graphics,item.Section,Shelf.small,new Rectangle(402,r.Y,r.Width-416,34),Color.LightBlue,TextFormatFlags.Right|TextFormatFlags.VerticalCenter);
  };
  count.SetBounds(20,451,560,30);count.ForeColor=Color.LightGray;
  Controls.AddRange(new Control[]{prompt,dirs,query,list,count});
  query.TextChanged+=delegate{Filter();};dirs.CheckedChanged+=delegate{Filter();};
  list.DoubleClick+=delegate{if(list.IndexFromPoint(list.PointToClient(Cursor.Position))>=0)Go();};
  KeyDown+=delegate(object s,KeyEventArgs e){
   if(e.KeyCode==Keys.Escape){Hide();e.SuppressKeyPress=true;}
   else if(e.KeyCode==Keys.Enter){Go();e.SuppressKeyPress=true;}
   else if(query.Focused && (e.KeyCode==Keys.Down||e.KeyCode==Keys.Up)&&list.Items.Count>0){
    list.SelectedIndex=Math.Max(0,Math.Min(list.Items.Count-1,list.SelectedIndex+(e.KeyCode==Keys.Down?1:-1)));e.SuppressKeyPress=true;
   }
  };
  Deactivate+=delegate{Hide();};
 }
 public void Filter(){
  list.BeginUpdate();list.Items.Clear();
  foreach(Entry item in Shelf.All.Where(i=>(!dirs.Checked||i.Folder)&&i.Match(query.Text.Trim())))list.Items.Add(item);
  if(list.Items.Count>0)list.SelectedIndex=0;
  list.EndUpdate();count.Text=list.Items.Count+" 项     ↑ ↓ 选择       Enter 或双击打开       Esc 关闭";
 }
 void Go(){Entry e=list.SelectedItem as Entry;if(e!=null){Hide();e.Run();}}
 public void Open(bool onlyDirs){dirs.Checked=onlyDirs;query.Clear();Filter();Show();Activate();query.Focus();}
}


class PanelWindow:NativeWindow{
 int index,hot=-1,down=-1;
 public int Page=0;
 float scale=1;
 int width=388,height=238;
 Section Group{get{return Shelf.Groups[index];}}
 int Per{get{return IsBrowser?13:(index==0?6:10);}}
 public int Pages{get{return Math.Max(1,(Items.Count+Per-1)/Per);}}
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string cls,string name);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string name);
 [DllImport("user32.dll")]static extern bool IsWindow(IntPtr h);
 [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")]static extern bool ScreenToClient(IntPtr h,ref Point p);
 [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point p);
 [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int ht,int flags);
 [DllImport("user32.dll",SetLastError=true)]static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr dc,IntPtr dest,ref Size size,IntPtr src,ref Point pt,int key,ref Blend b,uint flags);
 [DllImport("gdi32.dll")]static extern IntPtr CreateCompatibleDC(IntPtr dc);
 [DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
 [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
 [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
 [StructLayout(LayoutKind.Sequential,Pack=1)]struct Blend{public byte op,flag,alpha,format;}

 bool IsBrowser{get{return index==6;}}
 readonly List<Entry> contents=new List<Entry>();
 List<Entry> Items{get{return IsBrowser?contents:Group.Items;}}
 string folderPath="",notice="";
 int generation;
 static string baseFolder=Path.GetFullPath(Shelf.Desk);
 HashSet<string> selection=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
 string lastFile="";
 int lastTime=0,anchor=-1;
 Point lastPoint;
 Entry At(int n){int k=Page*Per+n;return n>=0&&n<Per&&k<Items.Count?Items[k]:null;}
 public void ClearSelection(){selection.Clear();anchor=-1;lastFile="";down=-1;}
 public void RefreshFolder(){if(IsBrowser && folderPath.Length!=0)Navigate(folderPath,true);}
 public static List<Entry> Scan(string path){
  var d=new DirectoryInfo(path);
  var results=d.GetFileSystemInfos().Where(i=>(i.Attributes&(FileAttributes.Hidden|FileAttributes.System))==0)
   .OrderByDescending(f=>f is DirectoryInfo).ThenBy(f=>f.Name,StringComparer.CurrentCultureIgnoreCase);
  return results.Select(i=>new Entry{Full=i.FullName,Name=i.Name,Label=i.Name,Folder=i is DirectoryInfo,Section="文件浏览"}).ToList();
 }
 FileSystemWatcher watcher;
 Timer poll;
 int dirty,quietTicks,heartbeat;
 bool loading;
 string returnTo;
 readonly Dictionary<string,int> positions=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
 void StopWatching(){
  if(watcher!=null){watcher.Dispose();watcher=null;}
  if(poll!=null){poll.Stop();poll.Dispose();poll=null;}
 }
 void Watch(){
  StopWatching();dirty=0;quietTicks=0;heartbeat=0;
  try{
   watcher=new FileSystemWatcher(folderPath);
   watcher.NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.Attributes;
   watcher.Changed+=Mark;watcher.Created+=Mark;watcher.Deleted+=Mark;watcher.Renamed+=Mark;
   watcher.Error+=delegate{Interlocked.Exchange(ref dirty,1);};
   watcher.EnableRaisingEvents=true;
  }catch{if(watcher!=null)watcher.Dispose();watcher=null;}
  poll=new Timer{Interval=150};
  poll.Tick+=delegate{
   if(!Alive){StopWatching();return;}
   if(Interlocked.Exchange(ref dirty,0)!=0)quietTicks=2;
   if(loading||down>=0)return;
   if(++heartbeat>=68 || (quietTicks>0&&--quietTicks==0)){
    heartbeat=quietTicks=0;RefreshFolder();
   }
  };
  poll.Start();
 }
 void Mark(object sender,FileSystemEventArgs args){Interlocked.Exchange(ref dirty,1);}
 public void Navigate(string path,bool reload=false){
  if(!IsBrowser)return;
  string target=Path.GetFullPath(path);
  string origin=returnTo;returnTo=null;
  bool same=String.Equals(target,folderPath,StringComparison.OrdinalIgnoreCase);
  if(!reload){
   if(folderPath.Length>0&&!loading)positions[folderPath]=Page;
   if(positions.Count>128)positions.Clear();
   Page=0;
   ClearSelection();contents.Clear();notice="正在读取文件夹…";
  }
  folderPath=target;loading=true;
  if(!same||poll==null)Watch();
  if(!reload)Draw();
  int expected=++generation;
  var bg=new System.ComponentModel.BackgroundWorker();
  bg.DoWork+=delegate(object s,System.ComponentModel.DoWorkEventArgs e){e.Result=Scan(target);};
  bg.RunWorkerCompleted+=delegate(object s,System.ComponentModel.RunWorkerCompletedEventArgs e){
   bg.Dispose();
   if(expected!=generation || !Alive)return;
   loading=false;
   if(e.Error==null){
    var next=(List<Entry>)e.Result;
    if(reload && notice.Length==0 && contents.Count==next.Count &&
     contents.Zip(next,(x,y)=>x.Full==y.Full&&x.Folder==y.Folder).All(equal=>equal))return;
    int saved;
    if(!reload&&origin!=null&&positions.TryGetValue(target,out saved))Page=saved;
    contents.Clear();contents.AddRange(next);
    selection.RemoveWhere(p=>!contents.Any(x=>x.Full==p));
    if(!String.IsNullOrEmpty(origin)){
     int pos=contents.FindIndex(x=>String.Equals(x.Full,origin,StringComparison.OrdinalIgnoreCase));
     if(pos>=0){Page=pos/Per;selection.Clear();selection.Add(contents[pos].Full);}
    }
    notice=contents.Count==0?"文件夹是空的":"";
   }else{contents.Clear();notice="无法读取这个目录。请返回上一级或用资源管理器打开。";}
   down=-1;lastFile="";Draw();
  };
  bg.RunWorkerAsync();
 }
 void Up(){
  if(String.Equals(folderPath,baseFolder,StringComparison.OrdinalIgnoreCase)){Shelf.CloseBrowser();return;}
  var parent=Directory.GetParent(folderPath);returnTo=folderPath;
  Navigate(parent==null?baseFolder:parent.FullName);
 }
 ContextMenuStrip PathMenu(){
  var menu=new ContextMenuStrip{Font=Shelf.small,ShowImageMargin=false};
  var d=new DirectoryInfo(folderPath);
  while(d!=null){
   string path=d.FullName;
   bool root=String.Equals(path,baseFolder,StringComparison.OrdinalIgnoreCase);
   string child=path;string originalPath=folderPath;
   var item=new ToolStripMenuItem((root?"桌面":d.Name).Replace("&","&&"),null,delegate{
    if(!Alive||folderPath!=originalPath)return;
    string relative=folderPath.Substring(child.Length).TrimStart('\\');
    returnTo=Path.Combine(child,relative.Split('\\')[0]);Navigate(child);
   });menu.Items.Insert(0,item);
   item.Enabled=path!=folderPath;item.ToolTipText=path;
   if(root)break;d=d.Parent;
  }
  return menu;
 }
 void Ancestors(){
  var menu=PathMenu();
  menu.Closed+=delegate{var timer=new Timer{Interval=300};timer.Tick+=delegate{timer.Dispose();menu.Dispose();};timer.Start();};
  menu.Show(Cursor.Position);
 }
 string ShortPath(Graphics g){
  string text=folderPath;
  if(g.MeasureString(text,Shelf.small).Width<=333)return text;
  string prefix=folderPath.StartsWith(baseFolder+"\\",StringComparison.OrdinalIgnoreCase)?"桌面\\…\\":Path.GetPathRoot(folderPath)+"…\\";
  if(prefix.StartsWith("桌面")){
   text=folderPath.Substring(baseFolder.Length+1);
   if(g.MeasureString("桌面\\"+text,Shelf.small).Width<=333)return "桌面\\"+text;
  }
  int start=0;
  while(start<text.Length&&g.MeasureString(prefix+text.Substring(start),Shelf.small).Width>333)start++;
  if(start<text.Length&&char.IsLowSurrogate(text[start]))start++;
  int boundary=text.IndexOf('\\',start);
  if(boundary>=0&&text.Length-boundary>16)start=boundary+1;
  return prefix+text.Substring(start);
 }
 static Rectangle BrowserCell(int i){return new Rectangle(12,96+i*46,518,43);}
 Bitmap RenderFolder(){
  using(var smallBold=new Font("Microsoft YaHei UI",9f,FontStyle.Bold)){
   var b=new Bitmap(width,height,PixelFormat.Format32bppPArgb);
   using(var g=Graphics.FromImage(b)){
    g.ScaleTransform(scale,scale);g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
    Color accent=Color.FromArgb(255,212,124),sub=Color.FromArgb(196,212,225);
    Box(g,new RectangleF(1,1,540,754),Color.FromArgb(242,24,36,47),21);
    Box(g,new RectangleF(16,15,76,32),Color.FromArgb(26,Color.White),10);
    TextAt(g,"‹  返回",smallBold,accent,new Rectangle(16,13,76,34),false);
    var here=folderPath==baseFolder?"桌面":Path.GetFileName(folderPath);
    TextAt(g,here,Shelf.title,Color.White,new Rectangle(103,12,237,36),true);
    TextAt(g,"资源管理器打开",Shelf.small,sub,new Rectangle(347,12,133,36),false);
    TextAt(g,"✕",Shelf.title,sub,new Rectangle(484,10,42,40),false);
    TextAt(g,ShortPath(g),Shelf.small,hot==32?accent:sub,new Rectangle(20,51,337,31),true);
    for(int k=0;k<3;k++){
     int x=361+56*k;
     Box(g,new RectangleF(x,53,51,27),Color.FromArgb(hot==33+k?50:21,Color.White),8);
     TextAt(g,k==0?"层级":k==1?"复制":"刷新",Shelf.small,hot==33+k?accent:sub,new Rectangle(x,51,51,30),false);
    }
    using(var p=new Pen(Color.FromArgb(30,Color.White)))g.DrawLine(p,18,88,519,88);
    if(notice.Length!=0)TextAt(g,notice,Shelf.small,sub,new Rectangle(26,310,490,80),false);
    for(int i=0;i<Per;i++){
     var e=At(i);if(e==null)break;
     var r=BrowserCell(i);bool sel=selection.Contains(e.Full);
     if(sel||hot==i)Box(g,r,sel?Color.FromArgb(73,76,160,205):Color.FromArgb(29,Color.White),9);
     if(e.Folder){
      Box(g,new Rectangle(24,r.Y+11,13,9),Color.Orange,2);
      Box(g,new Rectangle(24,r.Y+14,25,17),accent,3);
      TextAt(g,"›",Shelf.title,sub,new Rectangle(477,r.Y,40,40),false);
     }else{
      Box(g,new Rectangle(25,r.Y+10,18,23),Color.LightSteelBlue,3);
      var type=Path.GetExtension(e.Name).TrimStart('.').ToUpperInvariant();
      TextAt(g,type,Shelf.small,sub,new Rectangle(443,r.Y,76,41),false);
     }
     TextAt(g,e.Name,Shelf.small,Color.White,new Rectangle(61,r.Y,378,42),true);
    }
    if(hot==32&&g.MeasureString(folderPath,Shelf.small).Width>333){
     int h=Math.Min(560,26+(int)g.MeasureString(folderPath,Shelf.small,476).Height);
     Box(g,new RectangleF(14,89,514,h),Color.FromArgb(255,48,68,85),12);
     using(var brush=new SolidBrush(Color.White))g.DrawString(folderPath,Shelf.small,brush,new RectangleF(30,100,480,h-17));
    }
    TextAt(g,Items.Count+" 项    单击进入文件夹 · 双击打开文件",Shelf.small,sub,new Rectangle(18,699,313,44),true);
    TextAt(g,"‹",Shelf.title,Color.White,new Rectangle(337,697,44,44),false);
    TextAt(g,(Page+1)+" / "+Pages,Shelf.small,sub,new Rectangle(383,699,91,44),false);
    TextAt(g,"›",Shelf.title,Color.White,new Rectangle(481,697,44,44),false);
   }
   return b;
  }
 }
 int BrowserHit(int x,int y){
  if(y<53)return x<98?30:x>480?31:x>342?36:-1;
  if(y<89)return x<358?32:x<414?33:x<470?34:35;
  if(y>=695)return (x>=320 && x<390)?22:x>=470?23:-1;
  for(int i=0;i<Per;i++)if(At(i)!=null&&BrowserCell(i).Contains(x,y))return i;
  return -1;
 }

 public static IntPtr FindDesktop(){
  var p=FindWindow("Progman",null);
  if(p!=IntPtr.Zero && FindWindowEx(p,IntPtr.Zero,"SHELLDLL_DefView",null)!=IntPtr.Zero)return p;
  IntPtr w=IntPtr.Zero;
  while((w=FindWindowEx(IntPtr.Zero,w,"WorkerW",null))!=IntPtr.Zero)
   if(FindWindowEx(w,IntPtr.Zero,"SHELLDLL_DefView",null)!=IntPtr.Zero)return w;
  return IntPtr.Zero;
 }
 public bool Alive{get{return Handle!=IntPtr.Zero&&IsWindow(Handle);}}
 public PanelWindow(int id){index=id;}
 public PanelWindow(int id,IntPtr host,Rectangle r,float factor):this(id){
  scale=factor;width=r.Width;height=r.Height;Point p=r.Location;
  var cp=new CreateParams{Parent=IntPtr.Zero,Caption="DesktopShelf "+id,Style=unchecked((int)0x80000000),ExStyle=0x08080080,X=p.X,Y=p.Y,Width=width,Height=height};
  CreateHandle(cp);Draw();SetWindowPos(Handle,new IntPtr(1),p.X,p.Y,width,height,0x50);EnsureDesktop(host);
 }
 [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int cmd);
 [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr h,uint cmd);
 // A separate top-level tool window, kept behind ordinary programs. Never parent it
 // to the 24H2 desktop, which may not composite layered child windows.
 public void EnsureDesktop(IntPtr desktop){
  if(!Alive||desktop==IntPtr.Zero)return;
  if(IsIconic(Handle)||!IsWindowVisible(Handle)){
   ShowWindow(Handle,4);
   SetWindowPos(Handle,new IntPtr(1),0,0,0,0,0x13);
  }
  var below=GetWindow(Handle,2);
  for(int i=0;i<512&&below!=IntPtr.Zero;i++,below=GetWindow(below,2)){
   if(below==desktop)return;
  }
  // Show Desktop sometimes raises the shell above all the tools.
  var above=GetWindow(desktop,3);
  if(above!=Handle)SetWindowPos(Handle,above,0,0,0,0,0x13);
 }
 public void ClosePanel(){generation++;StopWatching();if(Alive)DestroyHandle();}
 public void Draw(){
  if(!Alive)return;
  using(var b=Render()){
   var screen=IntPtr.Zero;var dc=CreateCompatibleDC(screen);var bitmap=b.GetHbitmap(Color.FromArgb(0));
   var prev=SelectObject(dc,bitmap);
   try{
    Point pt=Point.Empty;Size s=b.Size;Blend blend=new Blend{alpha=255,format=1};
    if(!UpdateLayeredWindow(Handle,screen,IntPtr.Zero,ref s,dc,ref pt,0,ref blend,2))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
   }finally{SelectObject(dc,prev);DeleteObject(bitmap);DeleteDC(dc);}
  }
 }
 static GraphicsPath Round(RectangleF r,float rad){
  float d=rad*2;var path=new GraphicsPath();
  path.AddArc(r.Left,r.Top,d,d,180,90);path.AddArc(r.Right-d,r.Top,d,d,270,90);
  path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.Left,r.Bottom-d,d,d,90,90);path.CloseFigure();return path;
 }
 static void Box(Graphics g,RectangleF rect,Color c,float radius){using(var p=Round(rect,radius))using(var b=new SolidBrush(c))g.FillPath(b,p);}
 static void TextAt(Graphics g,string str,Font f,Color c,RectangleF r,bool left){
  using(var sf=new StringFormat{LineAlignment=StringAlignment.Center,Alignment=left?StringAlignment.Near:StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap})
  using(var b=new SolidBrush(c))g.DrawString(str,f,b,r,sf);
 }
 Rectangle Cell(int i){
  if(index==0)return new Rectangle(13+182*(i%2),60+54*(i/2),178,49);
  return new Rectangle(9+74*(i%5),55+86*(i/5),74,82);
 }
 public Bitmap Render(){
  Page=Math.Max(0,Math.Min(Pages-1,Page));
  if(IsBrowser)return RenderFolder();
  var b=new Bitmap(width,height,PixelFormat.Format32bppPArgb);
  using(var g=Graphics.FromImage(b)){
   g.ScaleTransform(scale,scale);g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
   var rect=new RectangleF(1,1,385,235);
   using(var path=Round(rect,20))
   using(var fill=new LinearGradientBrush(rect,Color.FromArgb(210,28,43,54),Color.FromArgb(214,16,26,31),75f))
   using(var pen=new Pen(Color.FromArgb(65,255,255,255),1)){
    g.FillPath(fill,path);g.DrawPath(pen,path);
   }
   var accent=Group.Accent;
   Box(g,new RectangleF(20,20,4,17),accent,2);
   TextAt(g,Group.Name,Shelf.title,hot==20?accent:Color.White,new Rectangle(32,8,114,39),true);
   int nx=index==0?124:140;
   Box(g,new RectangleF(nx,17,32,22),Color.FromArgb(28,accent),9);
   TextAt(g,Group.Items.Count.ToString(),Shelf.small,accent,new Rectangle(nx,16,32,22),false);
   using(var pen=new Pen(Color.FromArgb(36,255,255,255)))g.DrawLine(pen,18,52,369,52);
   var soft=Color.FromArgb(212,226,234);
   if(index==0){
    Box(g,new RectangleF(162,13,59,29),Color.FromArgb(hot==25?75:36,accent),8);
    TextAt(g,"原桌面",Shelf.small,accent,new Rectangle(162,12,59,30),false);
   }
   if(hot>=21&&hot<=23)Box(g,new RectangleF(hot==21?223:hot==22?264:343,11,32,32),Color.FromArgb(38,Color.White),10);
   using(var p=new Pen(hot==21?accent:soft,1.7f)){
    g.DrawEllipse(p,232,20,11,11);g.DrawLine(p,242,30,247,35);
   }
   using(var pen=new Pen(hot==22?accent:soft,1.7f))g.DrawLines(pen,new Point[]{new Point(283,22),new Point(278,27),new Point(283,32)});
   using(var pen=new Pen(hot==23?accent:soft,1.7f))g.DrawLines(pen,new Point[]{new Point(356,22),new Point(361,27),new Point(356,32)});
   TextAt(g,(Page+1)+" / "+Pages,Shelf.small,soft,new Rectangle(294,9,52,36),false);
   for(int i=0;i<Per && Page*Per+i<Group.Items.Count;i++){
    var e=Group.Items[Page*Per+i];var r=Cell(i);bool hover=hot==i;
    if(selection.Contains(e.Full))Box(g,r,Color.FromArgb(78,111,182,237),12);else if(hover)Box(g,r,Color.FromArgb(40,Color.White),12);
    if(index==0){
     int x=r.X+8,y=r.Y+12;
     Box(g,new RectangleF(x,y,16,9),Color.FromArgb(239,174,66),2);
     Box(g,new RectangleF(x,y+4,30,19),Color.FromArgb(248,187,78),3);
     Box(g,new RectangleF(x+2,y+6,26,8),Color.FromArgb(255,244,214),2);
     Box(g,new RectangleF(x,y+8,30,16),Color.FromArgb(255,213,112),3);
     TextAt(g,e.Label,Shelf.small,Color.White,new Rectangle(r.X+45,r.Y,131,r.Height),true);
    }else{
     Bitmap icon=Shelf.GetIcon(e);int sz=hover?36:32;
     g.DrawImage(icon,new Rectangle(r.X+37-sz/2,r.Y+31-sz/2,sz,sz));
     TextAt(g,e.Label,Shelf.label,e.Broken?Color.Salmon:Color.White,new Rectangle(r.X,r.Y+49,r.Width,25),false);
    }
   }
  }
  return b;
 }
 int Hit(Point p){
  int x=(int)(p.X/scale),y=(int)(p.Y/scale);
  if(IsBrowser)return BrowserHit(x,y);
  if(index==0 && y<52 && x>=160&&x<222)return 25;
  if(y<52)return x<220?20:x<260?21:x<300?22:x<339?24:23;
  for(int i=0;i<Per&&Page*Per+i<Group.Items.Count;i++)if(Cell(i).Contains(x,y))return i;
  return -1;
 }
 public void Hover(){
  if(!Alive)return;
  Point p=Cursor.Position;int next=-1;
  if(WindowFromPoint(p)==Handle){ScreenToClient(Handle,ref p);next=Hit(p);}
  if(next!=hot){hot=next;Draw();}
 }
 void Flip(int n){ClearSelection();Page=(Page+n+Pages)%Pages;Draw();}

 void Click(int n){
  if(n==25){Shelf.Stop();return;}
  if(n==30){Up();return;}
  if(n==31){Shelf.CloseBrowser();return;}
  if(n==33){Ancestors();return;}
  if(n==34){Clipboard.SetText(folderPath);Feedback.ShowNote("已复制完整文件夹路径","",null,1900);return;}
  if(n==35){RefreshFolder();return;}
  if(n==32||n==36){Shelf.OpenExplorer(folderPath,false);return;}
  if(n==20&&index==0){Shelf.OpenFolder(Shelf.Desk);return;}
  if(n==21||n==24||n==20){Shelf.Search(false);return;}
  if(n==22||n==23){Flip(n==22?-1:1);return;}
  var e=At(n);if(e==null){ClearSelection();Draw();return;}
  bool ctrl=(Control.ModifierKeys&Keys.Control)!=0,shift=(Control.ModifierKeys&Keys.Shift)!=0;
  if(!IsBrowser && (ctrl||shift)){
   if(shift && anchor>=0){
    if(!ctrl)selection.Clear();
    for(int i=Math.Min(anchor,n);i<=Math.Max(anchor,n);i++)if(At(i)!=null)selection.Add(At(i).Full);
   }else{if(!selection.Add(e.Full))selection.Remove(e.Full);anchor=n;}
   lastFile="";Draw();return;
  }
  var pos=Cursor.Position;
  bool twice=lastFile==e.Full && unchecked((uint)(Environment.TickCount-lastTime))<=SystemInformation.DoubleClickTime
    && Math.Abs(pos.X-lastPoint.X)<=SystemInformation.DoubleClickSize.Width && Math.Abs(pos.Y-lastPoint.Y)<=SystemInformation.DoubleClickSize.Height;
  ClearSelection();selection.Add(e.Full);anchor=n;
  lastFile=e.Full;lastTime=Environment.TickCount;lastPoint=pos;Draw();
  if(e.Folder){
   lastFile="";
   if(IsBrowser)Navigate(e.Full);else Shelf.OpenFolder(e.Full);
  }else if(twice){lastFile="";e.Run();}
 }
 static void Add(ContextMenuStrip menu,string text,Action act){
  menu.Items.Add(text,null,delegate{Shelf.Guard(act);});
 }
 ContextMenuStrip BuildMenu(int n){
  var menu=new ContextMenuStrip{Font=Shelf.small,ShowImageMargin=false,Padding=new Padding(4)};
  var item=At(n);lastFile="";
  if(item!=null){
   if(!selection.Contains(item.Full)){selection.Clear();selection.Add(item.Full);}
   var chosen=Items.Where(i=>selection.Contains(i.Full)).ToArray();
   if(chosen.Length==1){
    var header=menu.Items.Add(item.Name.Replace("&","&&"));header.Enabled=false;
    if(item.Folder){
     Add(menu,"展开文件夹",delegate{Shelf.OpenFolder(item.Full);});
     Add(menu,"用资源管理器打开",delegate{Shelf.OpenExplorer(item.Full,false);});
    }else Add(menu,"打开",item.Run);
    Add(menu,"在资源管理器中定位",delegate{Shelf.OpenExplorer(item.Full,true);});
   }
   if(!IsBrowser){
    menu.Items.Add(new ToolStripSeparator());
    Add(menu,"从分类区移出"+(chosen.Length>1?" "+chosen.Length+" 项":"")+"（保留原件）",delegate{Cleanup.Remove(chosen);});
   }
   if(chosen.Length==1){
    var location=Cursor.Position;
    menu.Items.Add(new ToolStripSeparator());
    Add(menu,"Windows 右键菜单…（操作原件）",delegate{
      if(ShellActions.Show(item.Full,Handle,location,false)<1)Shelf.OpenExplorer(item.Full,true);
      Shelf.RefreshView();
    });
   }
   menu.Items.Add(new ToolStripSeparator());
  }else{ClearSelection();}
  Cleanup.AddActions(menu);
  if(item==null){
   Add(menu,"打开桌面目录",Shelf.Browse);
   Add(menu,"查找文件夹",delegate{Shelf.Search(true);});
   Add(menu,"搜索全部桌面项目",delegate{Shelf.Search(false);});
   Add(menu,"编辑软件分类",delegate{Process.Start("notepad.exe","\""+Path.Combine(Shelf.Home,"分类.txt")+"\"");});
  }
  Add(menu,"刷新分类区",Shelf.RefreshView);
  menu.Items.Add(new ToolStripSeparator());
  Add(menu,"切回 Windows 原桌面",Shelf.Stop);
  return menu;
 }
 void Menu(int n){
  var menu=BuildMenu(n);Draw();
  menu.Closed+=delegate{var delay=new Timer{Interval=500};delay.Tick+=delegate{delay.Stop();delay.Dispose();menu.Dispose();};delay.Start();};
  menu.Show(Cursor.Position);
 }
 protected override void WndProc(ref Message m){
  if(ShellActions.Handle(ref m))return;
  int xy=(int)m.LParam.ToInt64();var p=new Point((short)xy,(short)(xy>>16));
  switch(m.Msg){
   case 0x10:Shelf.Stop();return;
   case 0x21:m.Result=(IntPtr)3;return;
   case 0x201:down=Hit(p);return;
   case 0x202:int n=Hit(p);if(down==n)Shelf.Guard(delegate{Click(n);});down=-1;return;
   case 0x205:Shelf.Guard(delegate{Menu(Hit(p));});return;
   case 0x20a:Flip((short)(m.WParam.ToInt64()>>16)>0?-1:1);return;
   case 0x14:m.Result=(IntPtr)1;return;
   case 0x20:Cursor.Current=Cursors.Hand;m.Result=(IntPtr)1;return;
  }
  base.WndProc(ref m);
 }
}




static class DesktopMode {
 [DllImport("ole32.dll")] static extern int CoCreateInstance(ref Guid cls,IntPtr outer,uint ctx,ref Guid iid,out IntPtr obj);
 [DllImport("ole32.dll")] static extern int OleInitialize(IntPtr reserved);
 [DllImport("ole32.dll")] static extern void OleUninitialize();
 delegate int Find(IntPtr obj,ref Variant location,ref Variant root,int kind,out int hwnd,int options,out IntPtr disp);
 [StructLayout(LayoutKind.Explicit, Size=24)]struct Variant{[FieldOffset(0)]public ushort type;}
 delegate int Service(IntPtr obj,ref Guid service,ref Guid type,out IntPtr browser);
 delegate int View(IntPtr browser,out IntPtr view);
 delegate int Flags(IntPtr view,out uint state);
 delegate int SetFlags(IntPtr view,uint mask,uint state);
 public static T Fn<T>(IntPtr ptr,int slot) where T:class {
  if(ptr==IntPtr.Zero) throw new InvalidOperationException("桌面服务暂不可用");
  return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(ptr),slot*IntPtr.Size),typeof(T));
 }
 public static void Ok(int hr){Marshal.ThrowExceptionForHR(hr);}
 static IntPtr QI(IntPtr obj,string id){
  Guid g=new Guid(id);IntPtr result;Ok(Marshal.QueryInterface(obj,ref g,out result));return result;
 }
 static bool RecoverLegacyIcons(){
  Ok(OleInitialize(IntPtr.Zero));
  var refs=new Stack<IntPtr>();
  try{
   Guid cid=new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"),sw=new Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85");
   IntPtr shell,desk,browser,v;int hwnd;
   Ok(CoCreateInstance(ref cid,IntPtr.Zero,4,ref sw,out shell));refs.Push(shell);
   var loc=new Variant{type=3};var root=new Variant();
   Ok(Fn<Find>(shell,15)(shell,ref loc,ref root,8,out hwnd,1,out desk));refs.Push(desk);
   if(desk==IntPtr.Zero)throw new Exception("未找到资源管理器桌面");
   var svc=QI(desk,"6D5140C1-7436-11CE-8034-00AA006009FA");refs.Push(svc);
   Guid sid=new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837"),bid=new Guid("000214E2-0000-0000-C000-000000000046");
   Ok(Fn<Service>(svc,3)(svc,ref sid,ref bid,out browser));refs.Push(browser);
   Ok(Fn<View>(browser,15)(browser,out v));refs.Push(v);
   var folder=QI(v,"1AF3A467-214F-4298-908E-06B03E0B39F9");refs.Push(folder);
   uint f;var read=Fn<Flags>(folder,25);Ok(read(folder,out f));
   if((f&4096)!=0){
    Ok(Fn<SetFlags>(folder,24)(folder,4096,0u));Ok(read(folder,out f));
   }
   return (f&4096)==0;
  }finally{foreach(var obj in refs)if(obj!=IntPtr.Zero)Marshal.Release(obj);OleUninitialize();}
 }
 const string Key=@"Local\DesktopShelf.OriginalDesktop.3";
 static EventWaitHandle leave;
 static bool changed,ending;
 static int missing;
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr child,string cls,string name);
 [DllImport("user32.dll")]static extern bool ShowWindowAsync(IntPtr window,int cmd);
 [DllImport("user32.dll")]static extern int GetWindowLongW(IntPtr window,int index);
 [DllImport("kernel32.dll")]static extern bool SetProcessShutdownParameters(uint priority,uint flags);
 // Only touch Explorer's desktop list, never a folder window. Do not set FWF_NOICONS:
 // that property survives sign-out even when all our processes are gone.
 static IntPtr ListView(IntPtr desktop){
  if(desktop==IntPtr.Zero)return IntPtr.Zero;
  var view=FindWindowEx(desktop,IntPtr.Zero,"SHELLDLL_DefView",null);
  return view==IntPtr.Zero?IntPtr.Zero:FindWindowEx(view,IntPtr.Zero,"SysListView32",null);
 }
 static bool Shown(IntPtr list){return (GetWindowLongW(list,-16)&0x10000000)!=0;}
 static bool ShowList(bool show){
  var list=ListView(PanelWindow.FindDesktop());
  if(list==IntPtr.Zero)return false;
  // Always enqueue restoration, even if an earlier hide is still in the queue.
  if(show||Shown(list))ShowWindowAsync(list,show?8:0);
  for(int i=0;i<20 && Shown(list)!=show;i++)Thread.Sleep(20);
  return Shown(list)==show && list==ListView(PanelWindow.FindDesktop());
 }
 static bool UserHidden(){
  return Object.Equals(Microsoft.Win32.Registry.GetValue(
   @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","HideIcons",0),1);
 }
 static bool Restore(){return UserHidden()||ShowList(true);}
 public static void Maintain(IntPtr desktop){
  if(!changed||ending)return;
  var list=ListView(desktop);
  if(list!=IntPtr.Zero&&!Shown(list)){missing=0;return;}
  if(++missing>10){leave.Set();return;}
  if(list!=IntPtr.Zero)ShowWindowAsync(list,0);
 }
 // Receive normal logoff and shutdown before the dock or Explorer go away.
 // If shutdown is cancelled we intentionally stay on the usable Windows desktop.
 sealed class SessionWindow:NativeWindow {
  public SessionWindow(){CreateHandle(new CreateParams{Caption="DesktopShelf.Session",Style=0,ExStyle=0x80});}
  protected override void WndProc(ref Message m){
   if(m.Msg==0x11 || (m.Msg==0x16 && m.WParam!=IntPtr.Zero)){
    if(!ending){
     ending=true;
     leave.Set();
     End();
     try{Glass.Stop(false);}catch{}
    }
    m.Result=m.Msg==0x11?new IntPtr(1):IntPtr.Zero;return;
   }
   base.WndProc(ref m);
  }
 }
 static SessionWindow session;
 public static void Listen(){
  SetProcessShutdownParameters(0x380,0);
  session=new SessionWindow();
  if(session.Handle==IntPtr.Zero)throw new Exception("无法建立注销恢复窗口。");
 }
 // The request channel must exist before scanning shortcuts or starting PixelPerch.
 public static bool Prepare(bool toggle){
  bool first;
  leave=new EventWaitHandle(false,EventResetMode.ManualReset,Key,out first);
  if(first)return true;
  using(leave){
   if(toggle)leave.Set();
   else{
    EventWaitHandle wake;
    if(EventWaitHandle.TryOpenExisting(@"Local\DesktopShelf.Refresh.1",out wake))using(wake)wake.Set();
   }
  }
  return false;
 }
 public static void RequestStop(){
  bool first;
  using(var ev=new EventWaitHandle(false,EventResetMode.ManualReset,Key,out first)){
   ev.Set();
   // A concurrently launched process may still be initialising the CLR.
   if(first){
    if(UserHidden())RecoverLegacyIcons();
    ShowList(true);
    Thread.Sleep(650);
    Glass.RecoverLeftover();
   }
  }
 }
 public static void Cancel(){leave.Set();Feedback.ShowNote("正在返回 Windows 原桌面…","",null,0);}
 public static bool Exiting(){return leave!=null && leave.WaitOne(0);}
 public static bool Cancelled(){Application.DoEvents();return Exiting();}
 public static void Begin(){
  if(UserHidden())return; // Respect a deliberately hidden Windows desktop.
  string ready=Key+"."+Guid.NewGuid().ToString("N");
  using(var ok=new EventWaitHandle(false,EventResetMode.AutoReset,ready)){
   using(var p=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--guard "+Process.GetCurrentProcess().Id+" "+ready){UseShellExecute=false,CreateNoWindow=true})){
    if(!ok.WaitOne(6000)||p.HasExited)throw new Exception("未能建立退出恢复保护，已保留 Windows 原桌面");
   }
  }
  if(Exiting())return;
  changed=true;
  if(!ShowList(false))throw new Exception("无法切换桌面图标");
 }
 public static int Watch(string[] args){
  using(var p=Process.GetProcessById(int.Parse(args[1]))){
   if(p.MainModule.FileName!=Application.ExecutablePath || !args[2].StartsWith(Key+"."))return 1;
   using(var ok=EventWaitHandle.OpenExisting(args[2]))ok.Set();
   p.WaitForExit();
   // A newer instance owns the desktop if the user restarted straight away.
   for(int i=0;i<8;i++){
    try{
     using(var m=new Mutex(false,@"Local\DesktopShelf.Categories.1")){
      bool mine=false;try{mine=m.WaitOne(0);}catch(AbandonedMutexException){mine=true;}
      if(!mine)return 0;
      try{Glass.Stop(true);if(Restore())return 0; }finally{m.ReleaseMutex();}
     }
    }catch{}
    Thread.Sleep(350);
   }
  }
  return 1;
 }
 public static void End(){if(changed){changed=false;try{Restore();}catch{}} // Keep the event until process exit so repeated requests during teardown coalesce.
 }
}
static class Cleanup {
 public static string Storage=Path.Combine(Shelf.Home,"已移出.txt");
 public static List<string> Removed=new List<string>();
 static readonly StringComparer cmp=StringComparer.OrdinalIgnoreCase;
 static List<string[]> history=new List<string[]>();
 static Dictionary<string,string> ids=new Dictionary<string,string>(cmp);
 static HashSet<string> known=new HashSet<string>(cmp);
 [StructLayout(LayoutKind.Sequential)]struct FileData {
  public uint attrs,ctimeLo,ctimeHi,atimeLo,atimeHi,mtimeLo,mtimeHi,serial,sizeHi,sizeLo,links,indexHi,indexLo;
 }
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint mode,uint flags,IntPtr template);
 [DllImport("kernel32.dll",SetLastError=true)]
 static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file,out FileData info);
 // Open metadata only, including for directories and reparse points. Never follow a shortcut.
 static string Identity(string path){
  try{
   using(var file=CreateFile(path,0,7,IntPtr.Zero,3,0x02200000,IntPtr.Zero)){
    FileData data;
    if(!file.IsInvalid && GetFileInformationByHandle(file,out data) && (data.indexHi|data.indexLo)!=0 && data.links<=1)
     return data.serial.ToString("X8")+data.indexHi.ToString("X8")+data.indexLo.ToString("X8");
   }
  }catch{}
  return "";
 }
 static void Update(List<string> paths,Dictionary<string,string> keys){
  Removed=paths;ids=keys;known=new HashSet<string>(ids.Values.Where(v=>v.Length>0),cmp);
  var keep=new HashSet<string>(Removed,cmp);
  history=history.Select(batch=>batch.Where(keep.Contains).ToArray()).Where(batch=>batch.Length>0).ToList();
 }
 public static void Read(){
  var paths=new List<string>();var keys=new Dictionary<string,string>(cmp);
  if(File.Exists(Storage))foreach(var line in File.ReadAllLines(Storage,Encoding.UTF8)){
   var fields=line.Split('\t');var p=fields[0];if(p.Length==0||keys.ContainsKey(p))continue;
   string key=fields.Length>1?fields[1]:"";
   // Old records contain paths only. Bind once, when an existing entry can be identified.
   if(fields.Length==1&&!ids.TryGetValue(p,out key))key=Identity(p);
   keys.Add(p,key);paths.Add(p);
  }
  Update(paths,keys);
 }
 public static bool Hidden(Entry e){
  if(Removed.Count==0)return false;
  string original;
  if(ids.TryGetValue(e.Full,out original)&&original.Length==0)return true;
  if(known.Count==0)return false;
  var id=Identity(e.Full);
  return id.Length>0?known.Contains(id):original!=null;
 }
 public static void Save(IEnumerable<string> list){
  var items=list.Distinct(cmp).ToList();
  var keys=items.ToDictionary(p=>p,p=>ids.ContainsKey(p)?ids[p]:Identity(p),cmp);
  var tmp=Storage+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{
   File.WriteAllLines(tmp,items.Select(p=>p+"\t"+keys[p]),Encoding.UTF8);
   if(File.Exists(Storage))File.Replace(tmp,Storage,null);else File.Move(tmp,Storage);
  }finally{try{if(File.Exists(tmp))File.Delete(tmp);}catch{}}
  Update(items,keys);
 }
 static bool Commit(IEnumerable<string> next){
  try{Save(next);return true;}
  catch(Exception ex){
   if(!(ex is UnauthorizedAccessException||ex is IOException))throw;
   Feedback.ShowNote("记录未保存，原件未改动。请检查写入权限后重试。","",null,7000);
   return false;
  }
 }
 public static void Remove(IEnumerable<Entry> list){
  var removed=list.Select(e=>e.Full).Distinct(cmp).ToArray();
  if(removed.Length==0)return;
  // Remap an old hidden record when its original object has been renamed.
  var prior=new Dictionary<string,string>(ids,cmp);
  var remap=new Dictionary<string,string>(cmp);
  foreach(var path in removed){
   string key;
   if(ids.TryGetValue(path,out key)&&key.Length!=0&&Identity(path)!=key){
    string moved=null;
    try{moved=Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(path))
      .FirstOrDefault(x=>!prior.ContainsKey(x)&&Identity(x)==key);}catch{}
    if(moved==null){
     Feedback.ShowNote("请先恢复同名的旧记录，再移出新项目。","",null);return;
    }
    remap[path]=moved;
   }
  }
  var batches=history.Select(batch=>batch.Select(x=>remap.ContainsKey(x)?remap[x]:x).ToArray()).ToList();
  foreach(var pair in remap){ids[pair.Value]=ids[pair.Key];ids.Remove(pair.Key);}
  if(!Commit(Removed.Select(x=>remap.ContainsKey(x)?remap[x]:x).Concat(removed))){ids=prior;return;}
  history=batches;
  history.Add(removed);Shelf.RefreshCategories();
  Feedback.ShowNote("已从分类区移出 "+removed.Length+" 项，原件仍在","撤销",delegate{if(history.Count>0)Restore(history.Last());});
 }
 public static void Restore(IEnumerable<string> paths){
  if(!Commit(Removed.Except(paths,cmp)))return;
  Feedback.Dismiss();Shelf.RefreshCategories();
 }
 public static void AddActions(ContextMenuStrip menu){
  if(Removed.Count==0)return;
  if(history.Count>0)menu.Items.Add("撤销上次移除",null,delegate{if(history.Count>0)Restore(history.Last());});
  var restore=new ToolStripMenuItem("恢复已移出项目  ("+Removed.Count+")");
  restore.DropDownItems.Add("全部恢复",null,delegate{Restore(Removed.ToArray());});
  restore.DropDownItems.Add(new ToolStripSeparator());
  foreach(var original in Removed){
   var f=original;var title=Path.GetFileName(f).Replace("&","&&");
   if(ids[f].Length==0)title+="  · 按路径";
   var entry=restore.DropDownItems.Add(title,null,delegate{Restore(new[]{f});});entry.ToolTipText=f;
  }
  menu.Items.Add(restore);
 }
}

static class Glass {
 const string Overlay="PixelPerchOverlay";
 static string AppPath=Path.GetFullPath(Path.Combine(Shelf.Home,@"..\PixelPerch-check\portable\PixelPerch\pixelperch.exe"));
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string name,string title);
 [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
 [DllImport("user32.dll")]static extern bool PostMessage(IntPtr w,int msg,IntPtr wp,IntPtr lp);
 static bool owned=false;
 public static bool IsUp(){return FindWindow(Overlay,null)!=IntPtr.Zero;}
 static bool Ours(IntPtr h){
  int id;GetWindowThreadProcessId(h,out id);
  if(id==0)return false;
  try{using(var proc=Process.GetProcessById(id))return String.Equals(proc.MainModule.FileName,AppPath,StringComparison.OrdinalIgnoreCase);}catch{return false;}
 }
 public static void Start(){
  if(!File.Exists(AppPath))throw new IOException("未找到 PixelPerch 便携版。");
  var h=FindWindow(Overlay,null);
  if(h!=IntPtr.Zero&&!Ours(h))throw new Exception("其他目录的 PixelPerch 正在运行，未更改它。");
  if(h==IntPtr.Zero){
   using(var p=Process.Start(new ProcessStartInfo(AppPath){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(AppPath)})){
    for(int i=0;i<140&&(!IsUp()||FindWindow("PixelPerchBar",null)==IntPtr.Zero)&&!p.HasExited;i++){Application.DoEvents();Thread.Sleep(60);}
   }
  }
  owned=Ours(FindWindow(Overlay,null));
  if(!owned||FindWindow("PixelPerchBar",null)==IntPtr.Zero)throw new Exception("玻璃程序坞未启用，请先检查 PixelPerch 的任务栏设置。");
 }
 // Explicit --original also works after a shutdown interrupted the dock cleanup.
 public static void RecoverLeftover(){
  var dir=Path.GetDirectoryName(AppPath);
  if(!File.Exists(AppPath)||!File.Exists(Path.Combine(dir,"data","taskbar-hidden.txt"))||IsUp())return;
  if(Process.GetProcessesByName("pixelperch").Length!=0)return;
  using(var p=Process.Start(new ProcessStartInfo(AppPath,"--watchdog "+Process.GetCurrentProcess().Id){
   UseShellExecute=false,WorkingDirectory=dir,CreateNoWindow=true})){}
 }
 public static void Stop(bool forceCheck){
  if(!owned&&!forceCheck)return;
  IntPtr h=FindWindow(Overlay,null);
  if(h!=IntPtr.Zero&&Ours(h)){
   PostMessage(h,0x8000+11,IntPtr.Zero,IntPtr.Zero);
   for(int i=0;i<35&&FindWindow(Overlay,null)==h;i++)Thread.Sleep(80);
  }
 }
}
static class ShellActions {
 [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern int SHParseDisplayName(string path,IntPtr ctx,out IntPtr pidl,uint flags,IntPtr attrs);
 [DllImport("shell32.dll")] static extern int SHBindToParent(IntPtr pidl,ref Guid iid,out IntPtr parent,out IntPtr child);
 [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
 [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
 [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr menu);
 [DllImport("user32.dll")] static extern uint TrackPopupMenuEx(IntPtr menu,uint flags,int x,int y,IntPtr hwnd,IntPtr param);
 [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
 delegate int GetUI(IntPtr self,IntPtr owner,uint count,ref IntPtr child,ref Guid iid,IntPtr reserved,out IntPtr result);
 delegate int Query(IntPtr self,IntPtr menu,uint pos,uint first,uint last,uint flags);
 delegate int Invoke(IntPtr self,ref InvokeInfo info);
 delegate int Forward(IntPtr obj,int msg,IntPtr wparam,IntPtr lparam,out IntPtr result);
 [StructLayout(LayoutKind.Sequential)]
 struct InvokeInfo{public int Size,Mask;public IntPtr Owner,Verb,Params,Dir;public int Show,Key;public IntPtr Icon;}
 static IntPtr extra;
 public static bool Handle(ref Message msg){
  if(extra==IntPtr.Zero || !(msg.Msg==0x117||msg.Msg==0x2b||msg.Msg==0x2c||msg.Msg==0x120))return false;
  IntPtr result;if(DesktopMode.Fn<Forward>(extra,7)(extra,msg.Msg,msg.WParam,msg.LParam,out result)!=0)return false;
  msg.Result=result;return true;
 }
 public static int Show(string path,IntPtr owner,Point pos,bool checkOnly){
  IntPtr pidl=IntPtr.Zero,parent=IntPtr.Zero,cm=IntPtr.Zero,menu=IntPtr.Zero,child;
  try{
   Guid sf=new Guid("000214E6-0000-0000-C000-000000000046"),ctx=new Guid("000214E4-0000-0000-C000-000000000046"),ctx3=new Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719");
   DesktopMode.Ok(SHParseDisplayName(path,IntPtr.Zero,out pidl,0,IntPtr.Zero));
   DesktopMode.Ok(SHBindToParent(pidl,ref sf,out parent,out child));
   DesktopMode.Ok(DesktopMode.Fn<GetUI>(parent,10)(parent,owner,1,ref child,ref ctx,IntPtr.Zero,out cm));
   menu=CreatePopupMenu();
   DesktopMode.Ok(DesktopMode.Fn<Query>(cm,3)(cm,menu,0,1,0x6fff,0));
   int count=GetMenuItemCount(menu);
   if(checkOnly)return count;
   Marshal.QueryInterface(cm,ref ctx3,out extra);
   SetForegroundWindow(owner);
   uint cmd=TrackPopupMenuEx(menu,0x102,pos.X,pos.Y,owner,IntPtr.Zero);
   if(cmd>0&&cmd<=0x6fff){
    var args=new InvokeInfo{Size=Marshal.SizeOf(typeof(InvokeInfo)),Owner=owner,Verb=(IntPtr)(cmd-1),Show=1};
    DesktopMode.Ok(DesktopMode.Fn<Invoke>(cm,4)(cm,ref args));
   }
   return count;
  }finally{
   if(menu!=IntPtr.Zero)DestroyMenu(menu);
   if(extra!=IntPtr.Zero){Marshal.Release(extra);extra=IntPtr.Zero;}
   if(cm!=IntPtr.Zero)Marshal.Release(cm);
   if(parent!=IntPtr.Zero)Marshal.Release(parent);
   if(pidl!=IntPtr.Zero)Marshal.FreeCoTaskMem(pidl);
  }
 }
}

sealed class Feedback:Form {
 static Feedback active;
 readonly Timer expiry=new Timer();
 protected override bool ShowWithoutActivation{get{return true;}}
 protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x08000080;return p;}}
 public static void Dismiss(){var a=active;active=null;if(a!=null)a.Dispose();}
 protected override void Dispose(bool disposing){if(disposing)expiry.Dispose();base.Dispose(disposing);}
 public static void ShowNote(string text,string action,Action invoke,int duration=5200){
  Dismiss();
  // Embedding the assembly (for example in a QA host) must not overlay the host desktop.
  if(System.Reflection.Assembly.GetEntryAssembly()!=typeof(Shelf).Assembly)return;
  var a=active=new Feedback();
  a.FormBorderStyle=FormBorderStyle.None;a.ShowInTaskbar=false;a.TopMost=true;
  a.StartPosition=FormStartPosition.Manual;a.ClientSize=new Size(384,54);
  var r=Screen.PrimaryScreen.WorkingArea;
  a.Location=new Point(r.Left+(r.Width-a.Width)/2,r.Top+62);
  a.BackColor=Color.FromArgb(24,36,47);a.Opacity=.97;
  using(var path=new GraphicsPath()){
   path.AddArc(0,0,28,28,180,90);path.AddArc(356,0,28,28,270,90);
   path.AddArc(356,26,28,28,0,90);path.AddArc(0,26,28,28,90,90);path.CloseFigure();a.Region=new Region(path);
  }
  var caption=new Label{Text=text,UseMnemonic=false,Font=Shelf.small,ForeColor=Color.White,TextAlign=ContentAlignment.MiddleLeft};
  caption.SetBounds(19,0,invoke==null?350:274,54);a.Controls.Add(caption);
  if(invoke!=null){
   var button=new Button{Text=action,Cursor=Cursors.Hand,TabStop=false,FlatStyle=FlatStyle.Flat,Font=Shelf.small,TextAlign=ContentAlignment.MiddleCenter,BackColor=Color.FromArgb(60,70,75),ForeColor=Color.FromArgb(255,212,124)};
   button.FlatAppearance.BorderSize=0;button.SetBounds(298,11,70,32);button.Click+=delegate{Dismiss();Shelf.Guard(invoke);};a.Controls.Add(button);
  }
  if(duration>0){a.expiry.Interval=duration;a.expiry.Tick+=delegate{if(active==a)Dismiss();};a.expiry.Start();}
  a.Show();a.Update();
 }
}

