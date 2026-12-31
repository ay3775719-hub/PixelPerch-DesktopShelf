using System;
using System.IO;
using System.IO.Compression;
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
 public bool Folder,Broken,Document,PinnedFolder,Linked;
 public string Caption { get {return (Document && Label!=Path.GetFileNameWithoutExtension(Name)?Label+"  ·  "+Name:Name)+(Broken?"   ·  目标未找到":"");} }
 public bool Match(string s){return (Name+" "+Label+" "+Section).IndexOf(s,StringComparison.OrdinalIgnoreCase)>=0;}
 public void Run(){
  try {
   if(Linked){
    if(!File.Exists(Full))throw new IOException("文件已移动或删除，请刷新分类区。");
    if(DocumentPins.Accepts(Full))Shelf.Launch(Full);else Shelf.OpenExplorer(Full,true);
    return;
   }
   if(PinnedFolder){
    if(DocumentPins.EnsureTarget(Full))Shelf.OpenFolder(Full);
    return;
   }
   if(Document){
    if(!DocumentPins.EnsureTarget(Full))return;
    var path=DocumentPins.Resolve(Full);
    if(path!=null)Shelf.Launch(path);
    else if(MessageBox.Show("文件可能已改名、移动或暂时离线。要重新定位原件吗？",Name,MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes)DocumentPins.Locate(Full);
    return;
   }
   if(Broken && Shelf.MissingTarget(Full)) throw new IOException("这个快捷方式指向的位置已不存在，请检查原快捷方式。");
   if(Folder)Shelf.OpenFolder(Full);else Shelf.Launch(Full);
  }catch(Exception e){ MessageBox.Show(e.Message,Name,MessageBoxButtons.OK,MessageBoxIcon.Information); }
 }
}
class Section {
 public string Name,Original;
 public Color Accent;
 public List<Entry> Items=new List<Entry>();
 public Section(string s,string color){Name=s;Accent=ColorTranslator.FromHtml(color);}
}
// Per-user references only. The portable package never includes this file.
[ComVisible(true),Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IRecycleSink {
 void StartOperations();void FinishOperations(int result);
 void PreRenameItem(uint flags,IntPtr item,IntPtr name);
 void PostRenameItem(uint flags,IntPtr item,IntPtr name,int hr,IntPtr created);
 void PreMoveItem(uint flags,IntPtr item,IntPtr dir,IntPtr name);
 void PostMoveItem(uint flags,IntPtr item,IntPtr dir,IntPtr name,int hr,IntPtr created);
 void PreCopyItem(uint flags,IntPtr item,IntPtr dir,IntPtr name);
 void PostCopyItem(uint flags,IntPtr item,IntPtr dir,IntPtr name,int hr,IntPtr created);
 [PreserveSig]int PreDeleteItem(uint flags,IntPtr item);
 void PostDeleteItem(uint flags,IntPtr item,int hr,IntPtr created);
 void PreNewItem(uint flags,IntPtr dir,IntPtr name);
 void PostNewItem(uint flags,IntPtr dir,IntPtr name,IntPtr template,uint attrs,int hr,IntPtr created);
 void UpdateProgress(uint total,uint done);void ResetTimer();void PauseTimer();void ResumeTimer();
}
[ComVisible(true),ClassInterface(ClassInterfaceType.None)]
public sealed class RecycleGuard:IRecycleSink {
 readonly string path,key;
 public bool Completed;
 public RecycleGuard(string path,string key){this.path=path;this.key=key;}
 public void StartOperations(){} public void FinishOperations(int result){}
 public void PreRenameItem(uint flags,IntPtr item,IntPtr name){}
 public void PostRenameItem(uint flags,IntPtr item,IntPtr name,int hr,IntPtr created){}
 public void PreMoveItem(uint flags,IntPtr item,IntPtr dir,IntPtr name){}
 public void PostMoveItem(uint flags,IntPtr item,IntPtr dir,IntPtr name,int hr,IntPtr created){}
 public void PreCopyItem(uint flags,IntPtr item,IntPtr dir,IntPtr name){}
 public void PostCopyItem(uint flags,IntPtr item,IntPtr dir,IntPtr name,int hr,IntPtr created){}
 public int PreDeleteItem(uint flags,IntPtr item){
  // TSF_DELETE_RECYCLE_IF_POSSIBLE. Veto any non-recycling transfer.
  return (flags&0x80)!=0&&!String.IsNullOrEmpty(key)&&Cleanup.Identity(path)==key?0:unchecked((int)0x80004004);
 }
 public void PostDeleteItem(uint flags,IntPtr item,int hr,IntPtr created){Completed=hr>=0&&created!=IntPtr.Zero;}
 public void PreNewItem(uint flags,IntPtr dir,IntPtr name){}
 public void PostNewItem(uint flags,IntPtr dir,IntPtr name,IntPtr template,uint attrs,int hr,IntPtr created){}
 public void UpdateProgress(uint total,uint done){} public void ResetTimer(){} public void PauseTimer(){} public void ResumeTimer(){}
}
static class OriginalDocument {
 [ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface FileOperation {
  void Advise(IntPtr sink,out uint cookie);void Unadvise(uint cookie);void SetOperationFlags(uint flags);
  void SetProgressMessage(IntPtr s);void SetProgressDialog(IntPtr dialog);void SetProperties(IntPtr props);void SetOwnerWindow(IntPtr hwnd);
  void ApplyPropertiesToItem(IntPtr item);void ApplyPropertiesToItems(IntPtr items);
  void RenameItem(IntPtr item,IntPtr name,IntPtr sink);void RenameItems(IntPtr items,IntPtr name);
  void MoveItem(IntPtr item,IntPtr dest,IntPtr name,IntPtr sink);void MoveItems(IntPtr items,IntPtr dest);
  void CopyItem(IntPtr item,IntPtr dest,IntPtr name,IntPtr sink);void CopyItems(IntPtr items,IntPtr dest);
  void DeleteItem(IntPtr item,[MarshalAs(UnmanagedType.Interface)]IRecycleSink sink);void DeleteItems(IntPtr items);
  void NewItem(IntPtr dir,uint attrs,IntPtr name,IntPtr template,IntPtr sink);
  void PerformOperations();void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)]out bool aborted);
 }
 [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
 static extern void SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,out IntPtr item);
 public const string DragFormat="DesktopShelf.RecycleDocument.v2";
 public static string Check(string path){
  if(!DocumentPins.Editable(path)||path.StartsWith(@"\\")||Path.GetFullPath(path)!=path||path.IndexOf(':',2)>=0||
    path.Split('\\').Any(q=>String.Equals(q,"$Recycle.Bin",StringComparison.OrdinalIgnoreCase)||q.EndsWith(" ")||q.EndsWith("."))||
    !File.Exists(path)||new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed||
    (File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.System|FileAttributes.Directory))!=0)
   throw new IOException("无法确认本地原件。请重新定位文档，或用资源管理器操作。");
  for(var dir=Directory.GetParent(path);dir!=null;dir=dir.Parent)
   if((dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("链接目录请用资源管理器操作。");
  var id=Cleanup.Identity(path);
  if(!DocumentPins.Matches(path,id))throw new IOException("此入口关联的原件已变化，请先重新定位。");
  if(id.Length==0)throw new IOException("无法确认文件身份，请在资源管理器中操作。");
  return id;
 }
 public static void Verify(string path,string key){
  if(Check(path)!=key)throw new IOException("文件已经变化，已取消操作。请刷新后重试。");
 }
 public static bool Recycle(string path,string key,Func<string,bool> confirm){
  Verify(path,key);
  if(!confirm(path))return false;
  Verify(path,key);
  var op=(FileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09")));
  var sink=new RecycleGuard(path,key);
  IntPtr item=IntPtr.Zero;
  try{
   Guid iid=new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
   SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out item);
   // RECYCLEONDELETE, ADDUNDORECORD, ALLOWUNDO, NOERRORUI, NOCONFIRMATION, SILENT.
   op.SetOperationFlags(0x80000|0x20000000|0x40|0x400|0x10|4);
   op.DeleteItem(item,sink);op.PerformOperations();
   bool cancelled;op.GetAnyOperationsAborted(out cancelled);
   if(cancelled||!sink.Completed||File.Exists(path))throw new IOException("未确认文件进入回收站，请检查原位置和回收站。");
  }finally{
   if(item!=IntPtr.Zero)Marshal.Release(item);
   Marshal.ReleaseComObject(op);
  }
  try{DocumentPins.Unpin(path);}finally{Shelf.RefreshView();}
  return true;
 }
 public static void Ask(string path,string key){
  if(Recycle(path,key,p=>MessageBox.Show("将以下原文件移到 Windows 回收站？\r\n\r\n"+p+"\r\n\r\n这会删除磁盘原件。只想隐藏入口，请取消并选择「从分类区移出」。","删除原文件",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes))
   Feedback.ShowNote("已移到回收站，可从中还原","查看回收站",delegate{Process.Start("explorer.exe","shell:RecycleBinFolder");},5500);
 }
 public static string Rename(string path,string key,string name){
  Verify(path,key);
  string ext=Path.GetExtension(path);
  if(name.EndsWith(ext,StringComparison.OrdinalIgnoreCase))name=name.Substring(0,name.Length-ext.Length);
  if(String.IsNullOrWhiteSpace(name)||name.EndsWith(".")||name.EndsWith(" ")||name.StartsWith("~$")||
     name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
     System.Text.RegularExpressions.Regex.IsMatch(name.Split('.')[0].TrimEnd().ToUpperInvariant(),@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³])$"))
   throw new ArgumentException("请输入有效文件名，不要包含路径、保留名或特殊符号。");
  string dest=Path.Combine(Path.GetDirectoryName(path),name+ext);
  if(dest==path)return path;
  if(name.Length+ext.Length>255||dest.Length>=260)throw new IOException("名称或路径太长，请缩短。");
  if(Directory.Exists(dest)||(File.Exists(dest)&&Cleanup.Identity(dest)!=key))throw new IOException("已存在同名项目，请换个名称。");
  DocumentPins.RenameFile(path,dest,key);
  return dest;
 }
 public static void Edit(string path,string key){
  Verify(path,key);
  LabelEditor.Edit("重命名原文件 · "+Path.GetFileName(path),"将修改磁盘上的文件名，自动保留 "+Path.GetExtension(path)+" 扩展名。",Path.GetFileNameWithoutExtension(path),255,delegate(string name){
   Rename(path,key,name);
   if(Shelf.Browser!=null&&Shelf.Browser.Alive)Shelf.Browser.RefreshFolder();
  });
 }
}



static class DocumentPins {
 public static void Unpin(string path){
  var s=Read();
  if(s.Pins.RemoveAll(p=>cmp.Equals(path,p.Path))>0)Save(s);
 }
 public static void RenameFile(string path,string dest,string key){
  var s=Read();
  var pin=s.Pins.FirstOrDefault(p=>cmp.Equals(path,p.Path));
  if(s.Pins.Any(p=>p!=pin&&cmp.Equals(p.Path,dest)))throw new IOException("此名称已有文档入口，请换一个。");
  OriginalDocument.Verify(path,key);
  File.Move(path,dest);
  if(pin==null)return;
  s.Renamed(pin,dest);pin.Id=key;
  try{Save(s);}
  catch{
   if(!File.Exists(path)&&Cleanup.Identity(dest)==key)File.Move(dest,path);
   throw;
  }
 }

 public static string Storage=Path.Combine(Shelf.Home,"分类自定义.txt");
 public const string Office="*.doc;*.docx;*.docm;*.dot;*.dotx;*.xls;*.xlsx;*.xlsm;*.xlsb;*.ppt;*.pptx;*.pptm;*.pdf;*.wps;*.et;*.dps;*.csv;*.txt;*.rtf;*.md;*.odt;*.ods;*.odp;*.tsv";
 public const string Filters=Office+
  ";*.jpg;*.jpeg;*.png;*.gif;*.webp;*.heic;*.tif;*.tiff;*.svg;*.bmp;*.avif;*.ico;*.dng;*.raw;*.psd;*.psb;*.ai;*.eps;*.indd;*.fig;*.sketch;*.xd;*.cdr;*.afdesign;*.blend;*.obj;*.fbx;*.glb"+
  ";*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v;*.mpeg;*.wmv;*.mp3;*.wav;*.flac;*.m4a;*.aac;*.ogg;*.srt;*.ass;*.prproj;*.aep;*.drp;*.dra;*.fcpxml;*.zip;*.7z;*.rar;*.tar;*.gz;*.json;*.xml;*.yaml;*.yml;*.log;*.epub";
 static readonly StringComparer cmp=StringComparer.OrdinalIgnoreCase;
 static readonly HashSet<string> types=new HashSet<string>(Filters.Split(';').Select(s=>s.Substring(1)),cmp);
 static readonly HashSet<string> docs=new HashSet<string>(Office.Split(';').Select(s=>s.Substring(1)),cmp);
 public static bool Editable(string path){return Accepts(path)&&docs.Contains(Path.GetExtension(path))&&!Directory.Exists(path);}
 public static bool CanPin(string path){
  if(String.IsNullOrWhiteSpace(path)||!Path.IsPathRooted(path)||path.IndexOfAny(new[]{'\t','\n','\r'})>=0)return false;
  return Accepts(path)||(Directory.Exists(path)&&Path.GetFileName(path).Length>0);
 }
 public static bool Accepts(string path){
  try{return !String.IsNullOrWhiteSpace(path)&&Path.IsPathRooted(path)&&!Path.GetFileName(path).StartsWith("~$")&&types.Contains(Path.GetExtension(path));}
  catch{return false;}
 }
 sealed class Pin {
  public int Group;
  public string Path,Label,Id;
  public bool Folder;
 }
 sealed class Settings {
  public string[] Names=new string[6];
  public string[] Sources=new string[6];
  public string[] SaveDirs=new string[6];
  public long[] Since=new long[6];
  public Dictionary<string,int> Apps=new Dictionary<string,int>(cmp);
  public List<Pin> Pins=new List<Pin>();
  public List<string>[] Order=Enumerable.Range(0,6).Select(i=>new List<string>()).ToArray();
  public void Renamed(Pin p,string next){
   for(int i=0;i<Order.Length;i++)
    for(int j=0;j<Order[i].Count;j++)if(cmp.Equals(Order[i][j],p.Path))Order[i][j]=next;
   p.Path=next;
  }
 }
 static Settings Read(){
  var s=new Settings();
  if(!File.Exists(Storage))return s;
  foreach(var line in File.ReadAllLines(Storage,Encoding.UTF8)){
   var a=line.Split('\t');int i;
   if(a.Length<3||!Int32.TryParse(a[1],out i)||i<0||i>=6)continue;
   if(a[0]=="G"&&a[2].Trim().Length>0)s.Names[i]=a[2];
   if(a[0]=="A"&&a[2].Length>0)s.Apps[a[2]]=i;
   if(a[0]=="S"&&Path.IsPathRooted(a[2]))s.SaveDirs[i]=a[2];
   if(a[0]=="W"&&Path.IsPathRooted(a[2])){
    s.Sources[i]=a[2];
    if(a.Length>3)Int64.TryParse(a[3],out s.Since[i]);
   }
   if(a[0]=="O"&&!s.Order[i].Contains(a[2],cmp))s.Order[i].Add(a[2]);
   if(((a[0]=="D"&&Accepts(a[2]))||(a[0]=="F"&&Path.IsPathRooted(a[2])))&&!s.Pins.Any(p=>cmp.Equals(p.Path,a[2])))
    s.Pins.Add(new Pin{Folder=a[0]=="F",Group=i,Path=a[2],Label=a.Length>3?a[3]:"",Id=a.Length>4?a[4]:""});
  }
  return s;
 }
 static void Save(Settings s){
  var lines=new List<string>();
  for(int i=0;i<6;i++)if(!String.IsNullOrEmpty(s.Names[i]))lines.Add("G\t"+i+"\t"+s.Names[i]);
  for(int i=0;i<6;i++)if(s.Sources[i]!=null)lines.Add("W\t"+i+"\t"+s.Sources[i]+"\t"+s.Since[i]);
  for(int i=0;i<6;i++)if(s.SaveDirs[i]!=null)lines.Add("S\t"+i+"\t"+s.SaveDirs[i]);
  lines.AddRange(s.Apps.Select(a=>"A\t"+a.Value+"\t"+a.Key));
  for(int i=0;i<6;i++)foreach(var path in s.Order[i])lines.Add("O\t"+i+"\t"+path);
  lines.AddRange(s.Pins.Select(p=>(p.Folder?"F":"D")+"\t"+p.Group+"\t"+p.Path+"\t"+p.Label+"\t"+p.Id));
  string tmp=Storage+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{
   File.WriteAllLines(tmp,lines,Encoding.UTF8);
   if(File.Exists(Storage))File.Replace(tmp,Storage,null);else File.Move(tmp,Storage);
  }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 // Never match on similar file names. Look in the original folder only.
 static string LocalId(string path){
  try{
   if(!path.StartsWith(@"\\")&&new DriveInfo(Path.GetPathRoot(path)).DriveType==DriveType.Fixed)
    return Cleanup.Identity(path);
  }catch{}
  return "";
 }
 static bool RefreshPath(Settings s,Pin p){
  string current=LocalId(p.Path);
  if(p.Id==current)return false;
  if(String.IsNullOrEmpty(p.Id)){
   if(current.Length==0)return false;
   p.Id=current;return true;
  }
  if(p.Path.StartsWith(@"\\"))return false;
  try{
   var dir=Path.GetDirectoryName(p.Path);
   if(new DriveInfo(Path.GetPathRoot(dir)).DriveType!=DriveType.Fixed)return false;
   var candidates=p.Folder?Directory.EnumerateDirectories(dir):Directory.EnumerateFiles(dir).Where(Accepts);
   foreach(var file in candidates.Take(2000)){
    if((!p.Folder&&!cmp.Equals(Path.GetExtension(file),Path.GetExtension(p.Path)))||LocalId(file)!=p.Id)continue;
    if(s.Pins.Any(q=>q!=p&&cmp.Equals(q.Path,file)))return false;
    s.Renamed(p,file);return true;
   }
  }catch(IOException){}catch(UnauthorizedAccessException){}
  // A replacement at the same path might be an Office save OR a different document.
  // Never silently adopt its identity, including on a background refresh.
  return false;
 }
 static bool Matches(Pin pin,string id){
  return pin==null||String.IsNullOrEmpty(pin.Id)||pin.Id==id;
 }
 public static bool Matches(string path,string id){
  return Matches(Read().Pins.FirstOrDefault(p=>cmp.Equals(path,p.Path)),id);
 }
 public static bool EnsureTarget(string path){
  var s=Read();var p=s.Pins.FirstOrDefault(x=>cmp.Equals(path,x.Path));
  if(p==null)return true;
  if(RefreshPath(s,p)){Save(s);Shelf.RefreshCategories();}
  if(!cmp.Equals(path,p.Path)){Feedback.ShowNote("原件已改名，请从更新后的入口打开","",null);return false;}
  if(p.Folder&&!Directory.Exists(path)){Feedback.ShowNote("文件夹已移动，请从新位置重新添加","",null);return false;}
  var id=LocalId(path);
  if(Matches(p,id)||(!p.Folder&&!File.Exists(path)))return true;
  if(id.Length==0)throw new IOException("当前无法确认原件，请检查文件位置。");
  if(MessageBox.Show("原件的文件标识已变化，可能是另存替换，也可能是同名的新文件。\r\n\r\n"+path+
    "\r\n\r\n确认将此入口关联到现在的项目并打开吗？不确定请选否，右键重新定位。","核对原件",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return false;
  if(LocalId(path)!=id)throw new IOException("确认期间文件已变化，操作取消。");
  p.Id=id;Save(s);Shelf.RefreshCategories();return true;
 }
 public static string Resolve(string path){
  var s=Read();var p=s.Pins.FirstOrDefault(x=>cmp.Equals(path,x.Path));
  if(p==null)return null;
  if(RefreshPath(s,p)){Save(s);Shelf.RefreshCategories();}
  return File.Exists(p.Path)&&Matches(p,LocalId(p.Path))?p.Path:null;
 }
 public static void Relink(string path,string next){
  var s=Read();var p=s.Pins.FirstOrDefault(x=>cmp.Equals(path,x.Path));
  if(p==null||p.Folder||!Accepts(next)||!File.Exists(next))throw new IOException("请选择存在的文档。");
  if(s.Pins.Any(x=>x!=p&&cmp.Equals(x.Path,next)))throw new IOException("该文档已在分类区。");
  s.Renamed(p,next);p.Id=LocalId(next);Save(s);
 }
 public static void Locate(string path){
  using(var dialog=new OpenFileDialog{Title="重新定位文档 · "+Path.GetFileName(path),Filter="支持的文档|"+Filters,CheckFileExists=true,DereferenceLinks=false,RestoreDirectory=true}){
   if(dialog.ShowDialog()!=DialogResult.OK)return;
   Relink(path,dialog.FileName);Shelf.RefreshCategories();
   Feedback.ShowNote("已重新关联，双击文档打开","",null,2700);
  }
 }
 public static void Associate(int index,string path,bool onlyNew){SetSource(index,path,onlyNew,false);}
 public static string ReadDestination(int index){return Read().SaveDirs[index];}
 public static void SaveDirectory(int index,string path){SetSource(index,path,false,true);}
 static void SetSource(int index,string path,bool onlyNew,bool saveDir){
  var s=Read();
  if(path!=null){
   path=new DirectoryInfo(path).FullName.TrimEnd('\\');
   if(path.Length<=2)throw new IOException("不能关联磁盘根目录。");
   if(!Directory.Exists(path)||path.StartsWith(@"\\")||new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed||
      Directory.GetParent(path)==null||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
    throw new IOException("请选择本地普通文件夹，不能关联整个磁盘、链接或网络目录。");
   if(s.Sources.Where((p,i)=>saveDir||i!=index).Concat(s.SaveDirs.Where((p,i)=>!saveDir||i!=index)).Any(p=>cmp.Equals(p,path)))
    throw new IOException("该目录已经关联，请换一个目录或先取消原关联。");
  }
  if(saveDir){s.SaveDirs[index]=path;Save(s);return;}
  s.Sources[index]=path;s.Since[index]=onlyNew?DateTime.UtcNow.Ticks:0;Save(s);
 }
 public static void Apply(List<Section> groups){
  var s=Read();
  bool updated=false;
  foreach(var pin in s.Pins)updated|=RefreshPath(s,pin);
  if(updated)try{Save(s);}catch(IOException){}catch(UnauthorizedAccessException){}
  var pinned=new HashSet<string>(s.Pins.Select(p=>p.Path),cmp);
  foreach(var g in groups)g.Items.RemoveAll(e=>pinned.Contains(e.Full));
  var apps=groups.SelectMany(g=>g.Items).Where(e=>!e.Folder&&s.Apps.ContainsKey(e.Full)).ToArray();
  foreach(var group in groups)group.Items.RemoveAll(e=>!e.Folder&&s.Apps.ContainsKey(e.Full));
  foreach(var e in apps)groups[s.Apps[e.Full]].Items.Insert(0,e);
  for(int i=0;i<groups.Count;i++){
   var g=groups[i];g.Original=g.Name;
   if(s.Names[i]!=null)g.Name=s.Names[i];
   foreach(var e in g.Items)e.Section=g.Name;
   var pins=s.Pins.Where(p=>p.Group==i).Select(p=>new Entry{
    Full=p.Path,Name=Path.GetFileName(p.Path),Label=String.IsNullOrEmpty(p.Label)?(p.Folder?Path.GetFileName(p.Path):Path.GetFileNameWithoutExtension(p.Path)):p.Label,
    Section=g.Name,Document=!p.Folder,Folder=p.Folder,PinnedFolder=p.Folder,
    Broken=!Matches(p,LocalId(p.Path))}).ToList();
   g.Items.InsertRange(0,pins);
   var linked=LinkedFiles.Snapshot(i+6,s.SaveDirs[i],-1).Concat(LinkedFiles.Snapshot(i,s.Sources[i],s.Since[i]))
    .Distinct(cmp).Where(path=>!pinned.Contains(path)&&!g.Items.Any(item=>cmp.Equals(path,item.Full)))
    .Select(path=>new Entry{Full=path,Name=Path.GetFileName(path),Label=Path.GetFileName(path),Document=true,Linked=true,Section=g.Name});
   g.Items.InsertRange(pins.Count,linked);
   if(s.Order[i].Count>0){
    var rank=new Dictionary<string,int>(cmp);
    foreach(string path in s.Order[i])rank[path]=rank.Count;
    g.Items=g.Items.OrderBy(e=>rank.ContainsKey(e.Full)?rank[e.Full]:int.MaxValue).ToList();
   }
  }
  var shown=new HashSet<string>(groups.SelectMany(g=>g.Items).Where(e=>e.Document&&!Cleanup.Hidden(e)).Select(e=>e.Full),cmp);
  Shelf.Others.RemoveAll(o=>shown.Contains(o.Full));
 }
 static string Validate(string value,int max){
  string name=(value??"").Trim();
  if(name.Length==0||name.Length>max||name.Any(Char.IsControl))throw new ArgumentException("请输入 1 到 "+max+" 个字符，不要包含换行或制表符。");
  return name;
 }
 public static void NameGroup(int index,string value){
  var s=Read();
  var name=Validate(value??Shelf.Groups[index].Original,24);
  if(Shelf.Groups.Where((g,i)=>i!=index).Any(g=>cmp.Equals(g.Name,name)))throw new ArgumentException("已有同名分类，请换一个名称。");
  s.Names[index]=name==Shelf.Groups[index].Original?null:name;
  Save(s);
 }
 public static void NameDocument(string path,string value){
  var s=Read();var pin=s.Pins.FirstOrDefault(p=>cmp.Equals(path,p.Path));
  if(pin==null)throw new IOException("此文档已移出，请刷新分类区。");
  pin.Label=value==null?"":Validate(value,60);Save(s);
 }
 public static string[] Add(int index,IEnumerable<string> paths){
  return Arrange(index,paths.Where(CanPin).Where(x=>Directory.Exists(x)||File.Exists(x)),null,false);
 }
 // Keep shortcut mappings, folder pins and documents in one transaction. No file moves.
 public static string[] Arrange(int index,IEnumerable<string> paths,string before,bool internalMove){
  if(index<0||index>=6)throw new ArgumentOutOfRangeException("index");
  var items=paths.Select(p=>Path.GetFullPath(p)).Distinct(cmp).ToArray();
  if(items.Length==0)throw new ArgumentException("请选择现有文件夹、文档、图片、影音或项目文件。");
  var s=Read();var batch=new List<Pin>();
  var moved=new HashSet<string>(items,cmp);
  if(before!=null&&moved.Contains(before))return items;
  var original=Shelf.Groups[index].Items.Where(e=>!e.Linked||moved.Contains(e.Full)).Select(e=>e.Full).ToList();
  var order=original.Where(p=>!moved.Contains(p)).ToList();
  int at=before==null?0:order.FindIndex(p=>cmp.Equals(p,before));
  if(at<0)at=order.Count;
  // Dropping a single item on a later cell takes that cell's original position.
  if(before!=null&&items.Length==1&&original.Contains(items[0],cmp)){
   int cell=original.FindIndex(x=>cmp.Equals(x,before));
   if(cell>=0)at=cell;
  }
  order.InsertRange(at,items);
  foreach(var path in items){
   var entry=Shelf.Groups.SelectMany(g=>g.Items).FirstOrDefault(e=>cmp.Equals(e.Full,path));
   if(entry!=null&&!entry.Document&&!entry.Folder){
    if(!internalMove||!File.Exists(path))throw new IOException("请从原分类框移动软件。");
    s.Apps[path]=index;continue;
   }
   bool folder=Directory.Exists(path);
   if(!folder&&(!Accepts(path)||!File.Exists(path)))throw new IOException("项目已移动或格式不支持。");
   var id=LocalId(path);
   var p=s.Pins.FirstOrDefault(v=>cmp.Equals(v.Path,path));
   if(p==null&&id.Length!=0)p=s.Pins.FirstOrDefault(v=>v.Id==id&&!File.Exists(v.Path)&&!Directory.Exists(v.Path));
   if(p!=null){
    if(!Matches(p,id)||p.Folder!=folder)throw new IOException("同名入口的原件已变化，请先核对并重新定位。");
    s.Pins.Remove(p);s.Renamed(p,path);
   }else p=new Pin{Path=path,Label="",Folder=folder};
   p.Group=index;p.Id=id;batch.Add(p);
  }
  s.Pins.InsertRange(0,batch);
  foreach(var list in s.Order)list.RemoveAll(moved.Contains);
  s.Order[index]=order.Distinct(cmp).ToList();
  Save(s);
  Cleanup.RestoreAdded(items);
  return items;
 }
}

// One explicitly chosen directory per card. No recursive scans or file imports.
static class LinkedFiles {
 [DllImport("shell32.dll")]static extern int SHGetKnownFolderPath(ref Guid id,uint flags,IntPtr user,out IntPtr path);
 public static string Downloads(){
  Guid id=new Guid("374DE290-123F-4565-9164-39C4925E467B");IntPtr ptr;
  int hr=SHGetKnownFolderPath(ref id,0,IntPtr.Zero,out ptr);
  try{Marshal.ThrowExceptionForHR(hr);return Marshal.PtrToStringUni(ptr);}
  finally{Marshal.FreeCoTaskMem(ptr);}
 }
 static string[] sources=new string[12];
 static long[] since=new long[12];
 static string[][] lists=Enumerable.Range(0,12).Select(i=>new string[0]).ToArray();
 static bool busy;
 public static string Source(int index){return sources[index];}
 public static bool NewOnly(int index){return since[index]>0;}
 public static string[] Snapshot(int index,string path,long start){
  if(sources[index]!=path||since[index]!=start){since[index]=start;sources[index]=path;lists[index]=new string[0];}
  return lists[index];
 }
 static readonly HashSet<string> partial=new HashSet<string>(new[]{".crdownload",".part",".partial",".download",".tmp",".temp",".filepart",".opdownload",".td",".aria2",".bc!",".xltd",".qdownload"},StringComparer.OrdinalIgnoreCase);
 public static string[] Scan(string path,long start){
  if(path==null||!Directory.Exists(path)||path.StartsWith(@"\\")||Directory.GetParent(path)==null||
     new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed||
     (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return new string[0];
  var skip=FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System|FileAttributes.Temporary;
  var files=new DirectoryInfo(path).EnumerateFiles().Where(f=>(f.Attributes&skip)==0&&
   !partial.Contains(f.Extension)&&!f.Name.StartsWith("~$")&&!f.Name.StartsWith(".")&&
   (start<0?true:start>0?f.CreationTimeUtc.Ticks>=start:DocumentPins.Accepts(f.FullName)));
  if(start>0)return files.OrderByDescending(f=>f.CreationTimeUtc).ThenBy(f=>f.Name).Select(f=>f.FullName).ToArray();
  return files.OrderByDescending(f=>start<0&&f.CreationTimeUtc>f.LastWriteTimeUtc?f.CreationTimeUtc:f.LastWriteTimeUtc).ThenBy(f=>f.Name).Take(100).Select(f=>f.FullName).ToArray();
 }
 public static void Poll(){
  if(busy||sources.All(x=>x==null))return;
  busy=true;
  var paths=(string[])sources.Clone();var dates=(long[])since.Clone();
  var results=new string[12][];
  var worker=new System.ComponentModel.BackgroundWorker();
  worker.DoWork+=delegate{
   for(int i=0;i<12;i++)if(paths[i]!=null){
    try{results[i]=Scan(paths[i],dates[i]);}catch(IOException){}catch(UnauthorizedAccessException){}
   }
  };
  worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
   worker.Dispose();busy=false;
   if(e.Error!=null)return;
   // Defer only while our own panels are being used, not clicks in other programs.
   if(PanelWindow.BusyWithMouse())return;
   bool changed=false;
   for(int i=0;i<12;i++){
    if(results[i]==null||dates[i]!=since[i]||paths[i]!=sources[i]||lists[i].SequenceEqual(results[i]))continue;
    lists[i]=results[i];changed=true;
   }
   if(changed)Shelf.UpdateContents(true);
  };
  worker.RunWorkerAsync();
 }
}

sealed class LabelEditor:Form {
 public static void Edit(string title,string hint,string text,int limit,Action<string> apply){
  using(var dialog=new LabelEditor()){
   dialog.Text=title;dialog.Font=Shelf.small;dialog.FormBorderStyle=FormBorderStyle.FixedDialog;
   dialog.AutoScaleMode=AutoScaleMode.Dpi;dialog.AutoScaleDimensions=new SizeF(96,96);
   dialog.ClientSize=new Size(426,184);dialog.StartPosition=FormStartPosition.CenterScreen;
   dialog.MinimizeBox=dialog.MaximizeBox=dialog.ShowInTaskbar=false;
   dialog.BackColor=ShelfTheme.Surface;dialog.ForeColor=Color.White;
   var prompt=new Label{Text=hint,UseMnemonic=false,ForeColor=Color.FromArgb(209,227,239)};
   prompt.SetBounds(18,17,396,24);
   var input=new TextBox{Text=text,AccessibleName=title,MaxLength=limit,Font=new Font("Microsoft YaHei UI",11f)};
   input.SetBounds(20,48,386,32);ShelfTheme.Field(dialog,input);
   var error=new Label{ForeColor=Color.LightSalmon,UseMnemonic=false};
   error.SetBounds(18,88,388,40);
   var cancel=new ShelfButton{Text="取消",DialogResult=DialogResult.Cancel,FlatStyle=FlatStyle.Flat,BackColor=ShelfTheme.Control};
   var ok=new ShelfButton{Text="保存",FlatStyle=FlatStyle.Flat,BackColor=ShelfTheme.Text,ForeColor=dialog.BackColor};
   cancel.SetBounds(210,131,92,34);ok.SetBounds(314,131,92,34);cancel.FlatAppearance.BorderSize=ok.FlatAppearance.BorderSize=0;
   dialog.Controls.AddRange(new Control[]{input,prompt,error,ok,cancel});dialog.AcceptButton=ok;dialog.CancelButton=cancel;
   dialog.Shown+=delegate{dialog.Activate();input.Focus();input.SelectAll();};
   input.TextChanged+=delegate{error.Text="";};
   ok.Click+=delegate{
    try{apply(input.Text);dialog.DialogResult=DialogResult.OK;}
    catch(Exception e){error.Text=e.Message;input.Focus();}
   };
   if(dialog.ShowDialog()==DialogResult.OK)Shelf.RefreshCategories();
  }
 }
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
  var sig=File.GetLastWriteTimeUtc(DocumentPins.Storage).Ticks+"|"+File.GetLastWriteTimeUtc(config).Ticks+"|"+string.Join("|",desktop.Concat(links).Select(i=>i.FullName+i.LastWriteTimeUtc.Ticks));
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
  DocumentPins.Apply(groups);
  foreach(var group in groups)group.Items.RemoveAll(e=>Cleanup.Hidden(e)||(!e.Folder && e.Name=="桌面模式切换"));
  Groups=groups;stamp=sig;
  return true;
 }
 static bool Visible(FileSystemInfo i){return (i.Attributes & (FileAttributes.Hidden|FileAttributes.System))==0;}
 public static bool IsLink(string path){return new[]{".lnk",".url",".appref-ms"}.Contains(Path.GetExtension(path).ToLowerInvariant());}
 static bool Link(FileInfo f){return IsLink(f.Name);}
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
   if(e.Folder)SHGetFileInfo("folder",16,ref si,(uint)Marshal.SizeOf(si),0x110);
   else if(e.Document)SHGetFileInfo("document"+Path.GetExtension(key),128,ref si,(uint)Marshal.SizeOf(si),0x110);
   else if(e.Name.StartsWith("LAVdata")||e.Broken||!e.Full.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))
    SHGetFileInfo("software.exe",128,ref si,(uint)Marshal.SizeOf(si),0x110);
   else SHGetFileInfo(key,0,ref si,(uint)Marshal.SizeOf(si),0x100);
   if(si.icon!=IntPtr.Zero){using(Icon ic=Icon.FromHandle(si.icon))b=ic.ToBitmap();}
  }catch{}finally{if(si.icon!=IntPtr.Zero)DestroyIcon(si.icon);}
  if(b==null)b=SystemIcons.Application.ToBitmap();
  icons[key]=b;return b;
 }
 public static void Launch(string path){
  var th=new Thread(delegate(){ try{Process.Start(new ProcessStartInfo(path){UseShellExecute=true});Recent.Record(path,false);}catch(Exception e){MessageBox.Show(e.Message,"无法打开");}});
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
 public static void OpenFolder(string path,string focus=null,bool loose=false){
  if(Browser==null||!Browser.Alive){
   Browser=new PanelWindow(6,PanelWindow.FindDesktop(),browserRect,zoom);
  }
  Browser.Loose=loose;
  Browser.Navigate(path,false,focus);
 }
 public static void CloseBrowser(){
  if(Browser!=null){Browser.ClosePanel();Browser=null;}
 }
 public static void UpdateContents(bool force){
  try{
   if(!Load(force))return;
   foreach(var panel in Panels)if(panel!=null)panel.Draw();
   if(Browser!=null&&Browser.Loose)Browser.RefreshFolder();
   if(finder!=null&&finder.Visible)finder.Filter();
  }catch(IOException){}catch(UnauthorizedAccessException){}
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
 // Native icons are a temporary view, never a persistent Explorer preference.
 static Form iconBar;
 public static bool ShowingIcons {get{return iconBar!=null;}}
 public static void BackToGroups(){
  if(iconBar==null)return;
  var bar=iconBar;iconBar=null;
  try{
   DesktopMode.Native(false);
   foreach(var p in Panels){p.ClearSelection();p.EnsureDesktop(PanelWindow.FindDesktop());}
   RefreshCategories();
  }catch{Stop();throw;}
  finally{bar.Dispose();}
 }
 public static void SwitchIcons(){
  if(ShowingIcons||quitting||DesktopMode.Exiting())return;
  FileFinder.Dismiss();if(finder!=null)finder.Hide();
  var bar=new Form{Text="DesktopShelf.Native",FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,
   StartPosition=FormStartPosition.Manual,ClientSize=new Size(212,39),BackColor=ShelfTheme.Surface,KeyPreview=true};
  var back=new ShelfButton{Text="返回分类区",Font=small,ForeColor=ShelfTheme.Surface,BackColor=ShelfTheme.Text,FlatStyle=FlatStyle.Flat};
  var exit=new ShelfButton{Text="原桌面",Font=small,ForeColor=Color.White,BackColor=ShelfTheme.Control,FlatStyle=FlatStyle.Flat};
  back.FlatAppearance.BorderSize=exit.FlatAppearance.BorderSize=0;
  back.SetBounds(3,3,122,33);exit.SetBounds(128,3,81,33);
  bar.Controls.Add(back);bar.Controls.Add(exit);
  back.Click+=delegate{Guard(BackToGroups);};exit.Click+=delegate{Stop();};
  bar.FormClosing+=delegate(object sender,FormClosingEventArgs e){
   if(e.CloseReason==CloseReason.UserClosing&&ShowingIcons){e.Cancel=true;bar.BeginInvoke(new Action(delegate{Guard(BackToGroups);}));}
  };
  bar.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Escape)Guard(BackToGroups);};
  try{
   CloseBrowser();
   var work=Work();bar.Location=new Point(work.Left+(work.Width-bar.Width)/2,work.Bottom-bar.Height-6);
   iconBar=bar;
   DesktopMode.Native(true);
   foreach(var p in Panels)p.HidePanel();
   bar.Show();PanelWindow.AnchorWindow(bar.Handle,PanelWindow.FindDesktop());
  }catch{
   iconBar=null;bar.Dispose();
   try{DesktopMode.Native(false);}catch{Stop();}
   throw;
  }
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
     SaveTargets.Tick();
     if(!ShowingIcons&&Browser!=null)Browser.Hover();
     if(!ShowingIcons)foreach(var p in Panels)p.Hover();
     if(DesktopMode.Exiting()){Stop();return;}
     if(++ticks%4!=0)return;
     if(!Glass.IsUp()){if(++gone>5){Stop();return;}}else gone=0;
     if(refresh.WaitOne(0)) {if(ShowingIcons)Guard(BackToGroups);else{Setup();Reload();}}
     var desk=PanelWindow.FindDesktop();
     DesktopMode.Maintain(desk);
     if(ShowingIcons){
      if(iconBar.IsDisposed||Work()!=old)Guard(BackToGroups);
      else PanelWindow.AnchorWindow(iconBar.Handle,desk);
      return;
     }
     foreach(var panel in Panels)panel.EnsureDesktop(desk);
     if(Browser!=null)Browser.EnsureDesktop(desk);
     if(ticks%16!=0)return;
     if(Panels.Any(p=>!p.Alive)){Setup();return;}
     if(Work()!=old){old=Work();Setup();}
      LinkedFiles.Poll();UpdateContents(false);
    };
    timer.Start();Application.Run();timer.Dispose();refresh.Dispose();
    }finally{
     SaveTargets.Dismiss();Feedback.Dismiss();DesktopMode.End();Glass.Stop(false);CloseBrowser();foreach(var p in Panels)if(p!=null)p.ClosePanel();
    }
   }
   return 0;
  } catch(Exception e){File.WriteAllText(Path.Combine(Home,"error.txt"),e.ToString());if(args.Length==0||args.Contains("--toggle"))MessageBox.Show(e.Message,"桌面模式");return 1;}
 }
}

// Empty OOXML packages with a document part or a workbook and one worksheet.
static class BlankOffice {
 public static byte[] Slides(){
  using(var stream=typeof(BlankOffice).Assembly.GetManifestResourceStream("DesktopShelf.Blank.pptx"))
  using(var output=new MemoryStream()){
   if(stream==null)throw new IOException("缺少空白演示文稿模板，请检查安装包。");
   stream.CopyTo(output);return output.ToArray();
  }
 }
 const string office="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
 static void Part(ZipArchive zip,string path,string xml){
  using(var writer=new StreamWriter(zip.CreateEntry(path).Open(),new UTF8Encoding(false)))
   writer.Write("<?xml version='1.0' encoding='UTF-8' standalone='yes'?>"+xml);
 }
 static string Relation(string type,string dest){
  return "<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='rId1' Type='"+office+"/"+type+"' Target='"+dest+"'/></Relationships>";
 }
 public static byte[] Make(bool word){
  string main=word?"word/document.xml":"xl/workbook.xml";
  const string mime="application/vnd.openxmlformats-officedocument.";
  const string sheet="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
  using(var data=new MemoryStream()){
   using(var zip=new ZipArchive(data,ZipArchiveMode.Create,true)){
    Part(zip,"[Content_Types].xml","<Types xmlns='http://schemas.openxmlformats.org/package/2006/content-types'>"+
     "<Default Extension='rels' ContentType='application/vnd.openxmlformats-package.relationships+xml'/>"+
     "<Default Extension='xml' ContentType='application/xml'/>"+
     "<Override PartName='/"+main+"' ContentType='"+mime+(word?"wordprocessingml.document":"spreadsheetml.sheet")+".main+xml'/>"+
     (word?"":"<Override PartName='/xl/worksheets/sheet1.xml' ContentType='"+mime+"spreadsheetml.worksheet+xml'/>")+"</Types>");
    Part(zip,"_rels/.rels",Relation("officeDocument",main));
    if(word)Part(zip,main,"<w:document xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main'><w:body><w:p/><w:sectPr/></w:body></w:document>");
    else{
     Part(zip,main,"<workbook xmlns='"+sheet+"' xmlns:r='"+office+"'><sheets><sheet name='Sheet1' sheetId='1' r:id='rId1'/></sheets></workbook>");
     Part(zip,"xl/_rels/workbook.xml.rels",Relation("worksheet","worksheets/sheet1.xml"));
     Part(zip,"xl/worksheets/sheet1.xml","<worksheet xmlns='"+sheet+"'><sheetData/></worksheet>");
    }
   }
   return data.ToArray();
  }
 }
}

sealed class NewFolderDialog:Form {
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern bool CreateDirectoryW(string path,IntPtr security);
 readonly TextBox nameBox=new TextBox();
 readonly Label message=new Label();
 readonly string parent;
 public string CreatedPath{get;private set;}
 public static string Suggest(string dir){return SuggestName(dir,"新建文件夹","");}
 static string SuggestName(string dir,string basic,string ext){
  for(int i=1;i<=100;i++){
   var name=i==1?basic:basic+" ("+i+")";
   var path=Path.Combine(dir,name+ext);
   if(!File.Exists(path)&&!Directory.Exists(path))return name;
  }
  return basic+" "+DateTime.Now.ToString("yyyyMMdd-HHmmss");
 }
 public static string CreateOne(string dir,string name){return CreateItem(dir,name,"");}
 public static string CreateItem(string dir,string name,string ext){
  if(ext!=""){
   if(ext!=".docx"&&ext!=".xlsx"&&ext!=".pptx"&&ext!=".txt")throw new ArgumentException("不支持此格式。");
   if(name.EndsWith(ext,StringComparison.OrdinalIgnoreCase))name=name.Substring(0,name.Length-ext.Length);
  }
  if(String.IsNullOrWhiteSpace(name)||name=="."||name=="..")throw new ArgumentException("请输入有效名称。");
  if(name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)throw new ArgumentException("名称不能包含路径或以下字符  \\ / : * ? \" < > |");
  if(name.EndsWith(" ",StringComparison.Ordinal)||name.EndsWith(".",StringComparison.Ordinal))throw new ArgumentException("名称末尾不能有空格或英文句点。");
  string stem=name.Split('.')[0].TrimEnd().ToUpperInvariant();
  if(new[]{"CON","PRN","AUX","NUL","CONIN$","CONOUT$"}.Contains(stem)||
     (stem.Length==4&&(stem.StartsWith("COM")||stem.StartsWith("LPT"))&&"123456789¹²³".Contains(stem[3])))
   throw new ArgumentException("这是 Windows 保留名称，请换一个。");
  if(String.IsNullOrEmpty(dir)||!Path.IsPathRooted(dir))throw new IOException("请重新打开目标目录。");
  var path=Path.Combine(dir,name+ext);
  if(name.Length+ext.Length>255 || path.Length>=248)throw new PathTooLongException("路径太长，请缩短名称或选择更浅的目录。");
  if(ext!=""){
   var bytes=ext==".txt"?new byte[0]:ext==".pptx"?BlankOffice.Slides():BlankOffice.Make(ext==".docx");
   if(File.Exists(path)||Directory.Exists(path))throw new IOException("已有同名文件或文件夹，请换一个名称。");
   using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))f.Write(bytes,0,bytes.Length);
   return path;
  }
  // A single native create avoids merging with an existing entry or recreating a missing parent.
  if(!CreateDirectoryW(path,IntPtr.Zero)){
   int code=Marshal.GetLastWin32Error();
   if(code==183||code==80)throw new IOException("已有同名文件或文件夹，请换一个名称。");
   if(code==3||code==2)throw new DirectoryNotFoundException("目标位置已不存在。请取消后重新选择。");
   if(code==5)throw new UnauthorizedAccessException("无法在此位置新建，请检查写入权限。");
   throw new IOException(new System.ComponentModel.Win32Exception(code).Message);
  }
  return path;
 }
 public NewFolderDialog(string dir):this(dir,""){}
 public NewFolderDialog(string dir,string ext){
  var kind=ext==""?"文件夹":ext==".txt"?"文本文档":ext==".docx"?"Word 文档":ext==".pptx"?"PPT 演示文稿":"Excel 工作簿";
  parent=dir;
  Font=Shelf.small;Text="新建"+kind+ (ext==""?"":" ("+ext+")");FormBorderStyle=FormBorderStyle.FixedDialog;
  AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
  ClientSize=new Size(458,209);StartPosition=FormStartPosition.CenterScreen;
  MinimizeBox=MaximizeBox=false;ShowInTaskbar=false;
  BackColor=ShelfTheme.Surface;ForeColor=Color.White;
  var title=new Label{Text="保存位置",ForeColor=ShelfTheme.Text,AutoSize=true};
  title.Location=new Point(20,15);
  var path=new TextBox{Text=dir,ReadOnly=true,TabStop=false,BorderStyle=BorderStyle.None,
    BackColor=BackColor,ForeColor=ShelfTheme.Muted,AccessibleName="保存位置"};
  path.SetBounds(21,39,416,23);path.Select(path.TextLength,0);path.ScrollToCaret();
  nameBox.Font=new Font("Microsoft YaHei UI",11f);nameBox.AccessibleName=kind+"名称";
  nameBox.SetBounds(20,70,418,32);nameBox.TabIndex=0;ShelfTheme.Field(this,nameBox);
  nameBox.Text=SuggestName(dir,"新建"+kind,ext);
  message.SetBounds(18,107,420,41);message.ForeColor=ShelfTheme.Danger;message.UseMnemonic=false;
  var cancel=new ShelfButton{Text="取消",DialogResult=DialogResult.Cancel,FlatStyle=FlatStyle.Flat,TabIndex=2};
  var ok=new ShelfButton{Text="创建",FlatStyle=FlatStyle.Flat,BackColor=ShelfTheme.Text,ForeColor=BackColor,TabIndex=1};
  cancel.FlatAppearance.BorderSize=ok.FlatAppearance.BorderSize=0;
  cancel.BackColor=ShelfTheme.Control;
  cancel.SetBounds(242,154,92,34);ok.SetBounds(346,154,92,34);
  AcceptButton=ok;CancelButton=cancel;
  Controls.AddRange(new Control[]{title,path,nameBox,message,cancel,ok});
  nameBox.TextChanged+=delegate{message.Text="";};
  ok.Click+=delegate{
   try{CreatedPath=CreateItem(parent,nameBox.Text,ext);DialogResult=DialogResult.OK;}
   catch(Exception e){message.Text=e.Message;nameBox.Focus();nameBox.SelectAll();}
  };
  Shown+=delegate{path.SelectionStart=dir.Length;path.ScrollToCaret();Activate();nameBox.Focus();nameBox.SelectAll();};
 }
}



// Shared dark surface, control and selection colors for the native shelf.
static class ShelfTheme {
 public static readonly Color Surface=Color.FromArgb(26,29,35),Control=Color.FromArgb(39,43,51),
  Hover=Color.FromArgb(54,60,70),Border=Color.FromArgb(65,70,80),
  Text=Color.FromArgb(244,246,249),Muted=Color.FromArgb(181,190,204),Danger=Color.FromArgb(255,154,148);
 public static readonly Font Emphasis=new Font("Microsoft YaHei UI",9.5f,FontStyle.Bold);
 [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr h,int key,ref int value,int size);
 public static void Field(Form parent,TextBox field){
  parent.HandleCreated+=delegate{
   if(SystemInformation.HighContrast)return;
   int dark=1;
   if(DwmSetWindowAttribute(parent.Handle,20,ref dark,4)!=0)DwmSetWindowAttribute(parent.Handle,19,ref dark,4);
  };
  field.ForeColor=Text;field.BackColor=Control;field.BorderStyle=BorderStyle.None;
  field.SetBounds(field.Left+10,field.Top+2,field.Width-20,field.Height);
  parent.Paint+=delegate(object sender,PaintEventArgs e){
   var r=field.Bounds;r.Inflate(10,7);
   e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
   Tile(e.Graphics,r,Control,field.Focused?Muted:Border,8);
  };
  field.GotFocus+=delegate{parent.Invalidate();};field.LostFocus+=delegate{parent.Invalidate();};
 }
 public static void Tile(Graphics g,RectangleF r,Color fill,Color edge,float radius){
  using(var path=PanelWindow.Round(r,radius))
  using(var pen=new Pen(edge))
  using(var brush=new SolidBrush(fill)){
   g.FillPath(brush,path);g.DrawPath(pen,path);
  }
 }
}

sealed class ShelfButton:Button {
 bool hover;
 public ShelfButton(){Cursor=Cursors.Hand;SetStyle(ControlStyles.OptimizedDoubleBuffer,true);}
 protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
 protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
 protected override void OnPaint(PaintEventArgs e){
  var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
  g.Clear(Parent.BackColor);
  bool primary=BackColor==ShelfTheme.Text;
  var fill=hover?(primary?Color.FromArgb(220,225,233):ShelfTheme.Hover):BackColor;
  ShelfTheme.Tile(g,new RectangleF(1,1,Width-3,Height-3),fill,Focused?ShelfTheme.Muted:primary?fill:ShelfTheme.Border,8);
  TextRenderer.DrawText(g,Text,Font,ClientRectangle,Enabled?ForeColor:ShelfTheme.Muted,
   TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
 }
}

// A non-focusable group of six choices. The Save As edit must retain keyboard focus.
sealed class SaveChoice:Button {
 public Color Accent;
 public bool Selected,CloseButton;
 bool hover;
 public SaveChoice(){
  SetStyle(ControlStyles.Selectable,false);
  SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
  TabStop=false;Cursor=Cursors.Hand;FlatStyle=FlatStyle.Flat;
 }
 protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
 protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
 protected override void OnPaint(PaintEventArgs e){
  var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
  g.Clear(ShelfTheme.Surface);
  if(CloseButton){
   if(hover)ShelfTheme.Tile(g,new RectangleF(1,1,Width-3,Height-3),ShelfTheme.Hover,ShelfTheme.Hover,6);
   using(var p=new Pen(ShelfTheme.Muted,1.5f)){
    int x=Width/2,y=Height/2;g.DrawLine(p,x-4,y-4,x+4,y+4);g.DrawLine(p,x+4,y-4,x-4,y+4);
   }
   return;
  }
  var fill=Selected?ShelfTheme.Text:hover?ShelfTheme.Hover:ShelfTheme.Control;
  var text=Selected?ShelfTheme.Surface:ShelfTheme.Text;
  ShelfTheme.Tile(g,new RectangleF(1,1,Width-3,Height-3),fill,Selected?fill:hover?ShelfTheme.Muted:ShelfTheme.Border,8);
  int mid=Height/2;
  if(Selected){
   using(var p=new Pen(text,1.8f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
    g.DrawLines(p,new Point[]{new Point(11,mid),new Point(15,mid+4),new Point(21,mid-4)});
  }else using(var dot=new SolidBrush(Accent))g.FillEllipse(dot,12,mid-4,8,8);
  TextRenderer.DrawText(g,Text,Font,new Rectangle(25,0,Width-31,Height),text,
   TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);
 }
}

sealed class ShelfMenu:ToolStripProfessionalRenderer {
 static readonly Color bg=ShelfTheme.Surface,fg=ShelfTheme.Text,edge=ShelfTheme.Border;
 static readonly ShelfMenu renderer=new ShelfMenu(){RoundedEdges=false};
 public static ContextMenuStrip Style(ContextMenuStrip menu){
  if(!SystemInformation.HighContrast)Apply(menu);
  return menu;
 }
 static void Apply(ToolStripDropDown menu){
  menu.Renderer=renderer;menu.BackColor=bg;menu.ForeColor=fg;
  menu.Padding=new Padding(4,5,4,5);
  bool spacious=menu.Items.Count<19||Screen.FromPoint(Cursor.Position).WorkingArea.Height>=Math.Max(900,menu.Font.Height*51);
  var list=menu as ToolStripDropDownMenu;
  if(list!=null){list.ShowImageMargin=false;list.ShowCheckMargin=false;}
  foreach(ToolStripItem item in menu.Items){
   var m=item as ToolStripMenuItem;
   if(m==null)continue;
   m.Padding=spacious?new Padding(5,4,5,4):new Padding(5,1,5,1);
   m.ForeColor=m.Text.StartsWith("删除原")?ShelfTheme.Danger:fg;
   if(m.HasDropDownItems)Apply(m.DropDown);
  }
 }
 protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){e.Graphics.Clear(bg);}
 protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
  using(var p=new Pen(edge))e.Graphics.DrawRectangle(p,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
 }
 protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
  if(!e.Item.Selected||!e.Item.Enabled)return;
  e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
  ShelfTheme.Tile(e.Graphics,new RectangleF(1,1,e.Item.Width-3,e.Item.Height-3),ShelfTheme.Hover,ShelfTheme.Hover,6);
 }
 protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
  e.TextColor=e.Item.Enabled?e.Item.ForeColor:ShelfTheme.Muted;
  if(e.Item.Enabled)base.OnRenderItemText(e);
  else TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,e.TextRectangle,e.TextColor,e.TextFormat);
 }
 protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e){e.ArrowColor=fg;base.OnRenderArrow(e);}
 protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){
  using(var p=new Pen(edge))e.Graphics.DrawLine(p,8,e.Item.Height/2,e.Item.Width-8,e.Item.Height/2);
 }
}

// Session history is restricted to the shelf. It never reads or writes Windows recent items.
static class Recent {
 static readonly List<string> paths=new List<string>();
 static readonly Dictionary<string,string> identities=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
 public static bool StillSame(string path){
  string expected;
  lock(paths)if(!identities.TryGetValue(path,out expected))return false;
  return expected.Length==0||expected==Cleanup.Identity(path);
 }
 public static void Record(string path,bool folder){
  if(String.IsNullOrEmpty(path)||(!folder&&!DocumentPins.Accepts(path)))return;
  string id=Cleanup.Identity(path);
  lock(paths){
   identities[path]=id;
   paths.RemoveAll(x=>String.Equals(x,path,StringComparison.OrdinalIgnoreCase));
   paths.Insert(0,path);if(paths.Count>40){identities.Remove(paths[40]);paths.RemoveAt(40);}
  }
 }
 public static string[] ListPaths(){lock(paths)return paths.ToArray();}
 public static void Clear(){lock(paths){paths.Clear();identities.Clear();}}
}

sealed class FileFinder:Form {
 sealed class Match {
  public string Path,Id;
  public bool Folder;
  public override string ToString(){return System.IO.Path.GetFileName(Path);}
 }
 sealed class Results {
  public readonly List<Match> Rows=new List<Match>();
  public int Skipped;public bool Limited;
  public void Add(string path,bool folder){Rows.Add(new Match{Path=path,Folder=folder,Id=Cleanup.Identity(path)});}
 }
 static readonly FileAttributes skip=FileAttributes.System|FileAttributes.Hidden|FileAttributes.ReparsePoint;
 static Results FindPaths(string root,string query,bool deep,CancellationToken cancel){
  var result=new Results();query=query.Trim();
  if(root==null){
   foreach(var file in Recent.ListPaths()){
    cancel.ThrowIfCancellationRequested();
    if(Path.GetFileName(file).IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)continue;
    if(!Recent.StillSame(file))continue;
    if(Directory.Exists(file))result.Add(file,true);
    else if(File.Exists(file)&&DocumentPins.Accepts(file))result.Add(file,false);
   }
   return result;
  }
  if(query.Length==0)return result;
  int seen=0;
  var queue=new Queue<string>();queue.Enqueue(root);
  while(queue.Count>0){
   cancel.ThrowIfCancellationRequested();
   var dir=queue.Dequeue();
   try{
    if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0){result.Skipped++;continue;}
    foreach(var file in Directory.EnumerateFileSystemEntries(dir)){
     cancel.ThrowIfCancellationRequested();
     if(++seen>50000){result.Limited=true;return result;}
     FileAttributes attr;
     try{attr=File.GetAttributes(file);}
     catch(IOException){result.Skipped++;continue;}
     catch(UnauthorizedAccessException){result.Skipped++;continue;}
     if((attr&skip)!=0)continue;
     bool folder=(attr&FileAttributes.Directory)!=0;
     if(folder&&deep)queue.Enqueue(file);
     if(Path.GetFileName(file).IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)continue;
     result.Add(file,folder);
     if(result.Rows.Count>=500){result.Limited=true;return result;}
    }
   }catch(IOException){result.Skipped++;}catch(UnauthorizedAccessException){result.Skipped++;}
  }
  return result;
 }

 static FileFinder current;
 readonly string root;
 readonly TextBox input=new TextBox();
 readonly ListBox list=new ListBox();
 readonly Label status=new Label();
 readonly CheckBox deep=new CheckBox();
 readonly Timer delay=new Timer{Interval=240};
 CancellationTokenSource running;
 bool pending;
 static readonly Color muted=ShelfTheme.Muted,panel=ShelfTheme.Control;
 public static void Dismiss(){if(current!=null&&!current.IsDisposed)current.Close();}
 public static void Open(string path){
  if(current!=null&&!current.IsDisposed)current.Close();
  current=new FileFinder(path);current.Show();current.Activate();current.input.Focus();
 }
 Button ActionButton(string title,int x,Action action){
  var b=new ShelfButton{Text=title,BackColor=panel,ForeColor=Color.White,FlatStyle=FlatStyle.Flat};
  b.FlatAppearance.BorderSize=0;b.SetBounds(x,411,106,34);
  b.Click+=delegate{Shelf.Guard(action);};Controls.Add(b);return b;
 }
 FileFinder(string path){
  root=path;Text=root==null?"最近打开  ·  本次会话":"搜索文件和文件夹";
  Font=Shelf.small;BackColor=ShelfTheme.Surface;ForeColor=Color.White;
  StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedDialog;
  MaximizeBox=false;MinimizeBox=false;KeyPreview=true;
  ClientSize=new Size(612,462);
  var label=new Label{Text=root??"仅显示本次通过分类区打开的文件和文件夹，退出后清空",AutoEllipsis=true,ForeColor=muted,UseMnemonic=false};
  label.SetBounds(16,13,580,23);Controls.Add(label);
  input.SetBounds(18,43,root==null?576:461,28);Controls.Add(input);ShelfTheme.Field(this,input);
  deep.Text="含子文件夹";deep.Checked=true;deep.Visible=root!=null;deep.SetBounds(490,40,114,28);Controls.Add(deep);
  list.SetBounds(18,82,576,312);list.DrawMode=DrawMode.OwnerDrawFixed;list.ItemHeight=51;
  list.IntegralHeight=false;list.BorderStyle=BorderStyle.None;list.BackColor=panel;list.ForeColor=Color.White;
  list.DrawItem+=DrawRow;Controls.Add(list);
  status.SetBounds(16,410,348,40);status.ForeColor=muted;status.TextAlign=ContentAlignment.MiddleLeft;Controls.Add(status);
  ActionButton("定位原件",372,delegate{Choose(true);});
  var open=ActionButton("打开",488,delegate{Choose(false);});open.BackColor=ShelfTheme.Text;open.ForeColor=ShelfTheme.Surface;
  if(root==null){status.Width=231;ActionButton("清空记录",256,delegate{Recent.Clear();Restart();});}
  input.TextChanged+=delegate{Restart();};deep.CheckedChanged+=delegate{Restart();};
  delay.Tick+=delegate{delay.Stop();BeginSearch();};
  Shown+=delegate{input.Focus();Restart();};
  FormClosed+=delegate{delay.Dispose();pending=false;if(running!=null)running.Cancel();if(current==this)current=null;};
  list.DoubleClick+=delegate{Shelf.Guard(delegate{Choose(false);});};
  KeyDown+=delegate(object sender,KeyEventArgs e){
   if(e.KeyCode==Keys.Escape){e.SuppressKeyPress=true;Close();}
   else if(e.KeyCode==Keys.Enter&&(input.Focused||list.Focused)){e.SuppressKeyPress=true;Shelf.Guard(delegate{Choose(false);});}
   else if(e.KeyCode==Keys.Down&&input.Focused&&list.Items.Count>0){e.SuppressKeyPress=true;list.Focus();list.SelectedIndex=0;}
  };
 }
 void DrawRow(object sender,DrawItemEventArgs e){
  if(e.Index<0||e.Index>=list.Items.Count)return;
  var row=(Match)list.Items[e.Index];var bounds=e.Bounds;
  using(var b=new SolidBrush((e.State&DrawItemState.Selected)!=0?Color.FromArgb(43,85,120):panel))e.Graphics.FillRectangle(b,bounds);
  var flags=TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter;
  var rect=new Rectangle(12,bounds.Top+3,bounds.Width-24,23);
  TextRenderer.DrawText(e.Graphics,(row.Folder?"[文件夹]  ":"")+row,Shelf.small,rect,Color.White,flags|TextFormatFlags.EndEllipsis);
  rect.Y+=21;TextRenderer.DrawText(e.Graphics,row.Path,Shelf.small,rect,muted,flags|TextFormatFlags.PathEllipsis);
 }
 void Restart(){
  delay.Stop();pending=false;if(running!=null)running.Cancel();list.Items.Clear();
  if(root!=null&&String.IsNullOrWhiteSpace(input.Text)){status.Text="输入名称或扩展名，例如 .pdf";return;}
  status.Text="正在查找…";delay.Start();
 }
 void BeginSearch(){
  if(running!=null){pending=true;return;}
  var cts=running=new CancellationTokenSource();var token=cts.Token;
  var q=input.Text;bool sub=deep.Checked;
  var worker=new System.ComponentModel.BackgroundWorker();
  worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs e){e.Result=FindPaths(root,q,sub,token);};
  worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
   running=null;worker.Dispose();cts.Dispose();
   if(IsDisposed||Disposing)return;
   if(pending){pending=false;BeginSearch();return;}
   if(token.IsCancellationRequested)return;
   if(e.Error!=null){status.Text="读取失败，请检查目录和访问权限";return;}
   var data=(Results)e.Result;
   list.Items.AddRange(data.Rows.ToArray());
   if(list.Items.Count>0)list.SelectedIndex=0;
   status.Text=(data.Rows.Count==0?(root==null&&q==""?"暂无记录":"没有找到匹配项"):data.Rows.Count+" 项")+
    (data.Limited?" · 已达上限，请缩小范围":"")+(data.Skipped>0?" · 跳过 "+data.Skipped+" 项":"");
  };
  worker.RunWorkerAsync();
 }
 void Choose(bool locate){
  var row=list.SelectedItem as Match;if(row==null)return;
  if(!(row.Folder?Directory.Exists(row.Path):File.Exists(row.Path))||
     (!String.IsNullOrEmpty(row.Id)&&Cleanup.Identity(row.Path)!=row.Id)){
   list.Items.Remove(row);status.Text="项目已移动、替换或删除，请重新搜索";return;
  }
  if(locate)Shelf.OpenExplorer(row.Path,true);
  else if(row.Folder)Shelf.OpenFolder(row.Path);
  else if(DocumentPins.Accepts(row.Path))Shelf.Launch(row.Path);
  else {Shelf.OpenExplorer(row.Path,true);status.Text="此类型仅在资源管理器中定位";return;}
  Close();
 }
}

class SearchForm:Form{
 TextBox query=new TextBox();ListBox list=new ListBox();CheckBox dirs=new CheckBox();Label count=new Label();
 public SearchForm(){
  Text="桌面速查";Size=new Size(620,530);MinimumSize=Size; MaximumSize=Size;FormBorderStyle=FormBorderStyle.FixedDialog;
  StartPosition=FormStartPosition.CenterScreen;ShowInTaskbar=false;MinimizeBox=MaximizeBox=false;KeyPreview=true;
  BackColor=ShelfTheme.Surface;ForeColor=Color.White;
  Font=new Font("Microsoft YaHei UI",10);
  var prompt=new Label(){Text="搜索桌面文件夹、软件和文件",Location=new Point(20,16),Size=new Size(332,26)};
  dirs.Text="只看文件夹";dirs.SetBounds(465,13,120,28);
  query.SetBounds(20,50,560,32);query.Font=new Font("Microsoft YaHei UI",12);ShelfTheme.Field(this,query);
  list.SetBounds(20,94,560,345);list.BackColor=BackColor;list.ForeColor=ForeColor;list.BorderStyle=BorderStyle.None;list.ItemHeight=34;
  list.DrawMode=DrawMode.OwnerDrawFixed;list.IntegralHeight=false;
  list.DrawItem+=delegate(object s,DrawItemEventArgs ev){
   if(ev.Index<0)return;
   var item=(Entry)list.Items[ev.Index];var r=ev.Bounds;
   using(var b=new SolidBrush((ev.State&DrawItemState.Selected)!=0?ShelfTheme.Hover:BackColor))ev.Graphics.FillRectangle(b,r);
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


 // Drag and drop uses the shell's link effect. No source file is moved or copied.
 [ComVisible(true),Guid("00000122-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 public interface IDocumentDrop {
  [PreserveSig]int DragEnter([MarshalAs(UnmanagedType.Interface)]System.Runtime.InteropServices.ComTypes.IDataObject data,int keys,long point,ref int effect);
  [PreserveSig]int DragOver(int keys,long point,ref int effect);
  [PreserveSig]int DragLeave();
  [PreserveSig]int Drop([MarshalAs(UnmanagedType.Interface)]System.Runtime.InteropServices.ComTypes.IDataObject data,int keys,long point,ref int effect);
 }

class PanelWindow:NativeWindow{
 [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
 public sealed class DocumentDrop:IDocumentDrop {
  readonly PanelWindow target;
  public DocumentDrop(PanelWindow panel){target=panel;}
  bool Allowed(System.Runtime.InteropServices.ComTypes.IDataObject data){
   if(dragItem!=null)return new DataObject(data).GetDataPresent(dragKey,false);
   return Files(data).Any(DocumentPins.CanPin);
  }
  static string[] Files(System.Runtime.InteropServices.ComTypes.IDataObject data){
   if(data==null)return new string[0];
   var files=new DataObject(data).GetData(DataFormats.FileDrop,false) as string[];
   return files??new string[0];
  }
  void Highlight(bool active,long point=0){
   var p=new Point(unchecked((int)point),unchecked((int)(point>>32)));
   int cell=-1;
   if(active&&target.Alive){
    ScreenToClient(target.Handle,ref p);cell=target.Hit(p);
    if(cell>=target.Per)cell=-1;
   }
   if(target.dropHover==active&&target.dropCell==cell)return;
   target.dropHover=active;target.dropCell=cell;
   if(target.Alive)target.Draw();
  }
  public int DragEnter(System.Runtime.InteropServices.ComTypes.IDataObject data,int keys,long point,ref int effect){
   try{effect=(effect&4)!=0&&Allowed(data)?4:0;Highlight(effect==4,point);}
   catch{target.dropHover=false;effect=0;}return 0;
  }
  public int DragOver(int keys,long point,ref int effect){effect=target.dropHover?effect&4:0;Highlight(effect==4,point);return 0;}
  public int DragLeave(){try{Highlight(false);}catch{}return 0;}
  public int Drop(System.Runtime.InteropServices.ComTypes.IDataObject data,int keys,long point,ref int effect){
   bool add=target.dropHover&&(effect&4)!=0;effect=0;
   try{
    Highlight(add,point);var slot=target.At(target.dropCell);
    Highlight(false);
    if(add&&Allowed(data)){
     if(dragItem==null)target.AddDocuments(Files(data));
     else{
      var entries=dragSource.Batch(dragItem);
      string before=slot!=null?slot.Full:dragSource==target?"":null;
      target.Transfer(entries,dragSource.IsBrowser,before);
     }
     effect=4;
    }
   }catch(Exception ex){Feedback.ShowNote(ex.Message,"",null,3800);}
   return 0;
  }
 }
 [DllImport("ole32.dll")]static extern int RegisterDragDrop(IntPtr hwnd,[MarshalAs(UnmanagedType.Interface)]IDocumentDrop target);
 [DllImport("ole32.dll")]static extern int RevokeDragDrop(IntPtr hwnd);
 static readonly string dragKey="DesktopShelf.Internal."+Guid.NewGuid().ToString("N");
 static Entry dragItem;
 static PanelWindow dragSource;
 public static bool BusyWithMouse(){
  return dragItem!=null||(Control.MouseButtons!=MouseButtons.None&&Shelf.Panels.Concat(new[]{Shelf.Browser}).Any(p=>p!=null&&p.Alive&&(p.selecting||p.down>=0)));
 }
 // A chat client can receive real CF_HDROP files. Never offer MOVE to a shell target.
 public static DataObject DragData(Entry[] entries,bool browser,out string key){
  var data=new DataObject();
  data.SetData(dragKey,false,new byte[]{1});
  key="";
  if(entries.Length==0||entries.Any(e=>e.Folder||(!browser&&!e.Document)||!DocumentPins.Accepts(e.Full)))return data;
  var files=new System.Collections.Specialized.StringCollection();
  foreach(var e in entries){
   if(!File.Exists(e.Full)||(e.Document&&!DocumentPins.Matches(e.Full,Cleanup.Identity(e.Full))))
    throw new IOException("文件已移动或替换，请先重新定位原件。");
   files.Add(e.Full);
  }
  data.SetFileDropList(files);
  ShellActions.AddDragFormats(data,files.Cast<string>().ToArray());
  data.SetData("Preferred DropEffect",false,new MemoryStream(BitConverter.GetBytes((int)DragDropEffects.Copy)));
  if(entries.Length==1&&DocumentPins.Editable(entries[0].Full)){
   try{key=OriginalDocument.Check(entries[0].Full);}catch(IOException){}catch(UnauthorizedAccessException){}
   if(key.Length!=0)data.SetData(OriginalDocument.DragFormat,false,new byte[]{1});
  }
  return data;
 }
 public static DragDropEffects Effects(DataObject data){
  return data.ContainsFileDropList()?DragDropEffects.Copy|DragDropEffects.Link:DragDropEffects.Link;
 }
 public static bool ConfirmBin(DragDropEffects result,string key,bool dock){
  return result==DragDropEffects.Link&&key.Length!=0&&dock;
 }
 Point press;
 void StartDrag(Point pos){
  var entry=At(down);
  if(entry==null||(IsBrowser&&!entry.Folder&&!DocumentPins.Accepts(entry.Full))||dragItem!=null||Control.ModifierKeys!=Keys.None)return;
  var size=SystemInformation.DragSize;
  if(Math.Abs(pos.X-press.X)<size.Width&&Math.Abs(pos.Y-press.Y)<size.Height)return;
  down=-1;lastFile="";if(GetCapture()==Handle)ReleaseCapture();dragSource=this;dragItem=entry;
  try{
   string key;
   var data=DragData(Batch(entry),IsBrowser,out key);
   bool dock=false;
   DragDropEffects result;
   using(var source=new Control()){
    source.QueryContinueDrag+=delegate(object sender,QueryContinueDragEventArgs e){
     if(key.Length!=0&&!e.EscapePressed&&(e.KeyState&1)==0)
      dock=Glass.IsDock(WindowFromPoint(Cursor.Position));
    };
    result=source.DoDragDrop(data,Effects(data));
   }
   if(ConfirmBin(result,key,dock))OriginalDocument.Ask(entry.Full,key);
  }finally{dragItem=null;dragSource=null;}
 }
 DocumentDrop drop;
 bool dropHover;
 int dropCell=-1;
 Entry[] Batch(Entry item){
  return selection.Contains(item.Full)?Items.Where(e=>selection.Contains(e.Full)).ToArray():new[]{item};
 }
 void AllowDocuments(){
  if(IsBrowser||Application.OleRequired()!=ApartmentState.STA)return;
  drop=new DocumentDrop(this);
  if(RegisterDragDrop(Handle,drop)!=0)drop=null;
 }
 void Transfer(Entry[] entries,bool fromFolder,string before){
  if(entries.Length==0)return;
  if(fromFolder){AddDocuments(entries.Select(e=>e.Full).ToArray());return;}
  var added=DocumentPins.Arrange(index,entries.Select(e=>e.Full),before,true);
  FinishTransfer(added,0);
 }
 void AddDocuments(string[] paths){
  var added=DocumentPins.Add(index,paths);
  FinishTransfer(added,paths.Length-added.Length);
 }
 void FinishTransfer(string[] added,int skipped){
  Shelf.RefreshView();ClearSelection();
  foreach(var p in added)if(Group.Items.Any(e=>String.Equals(e.Full,p,StringComparison.OrdinalIgnoreCase)))selection.Add(p);
  if(selection.Count!=added.Length)throw new IOException("部分入口未能显示，请检查已移出记录并刷新。");
  int pos=Group.Items.FindIndex(e=>selection.Contains(e.Full));
  selection.Clear();selection.Add(Group.Items[pos].Full);
  Page=pos/Per;anchor=pos;Draw();
  Feedback.ShowNote("已放入「"+Group.Name+"」 "+added.Length+" 项"+(skipped>0?"，跳过重复或不支持的 "+skipped+" 项":""),"",null,2600);
 }
 void ChooseDocuments(){
  using(var open=new OpenFileDialog()){
   open.Title="添加文件到「"+Group.Name+"」";
   open.Multiselect=true;open.CheckFileExists=true;open.DereferenceLinks=false;open.RestoreDirectory=true;
   open.Filter="常用文档、图片、影音和项目文件|"+DocumentPins.Filters+"|Word 与 WPS 文字|*.doc;*.docx;*.docm;*.wps|Excel 与 WPS 表格|*.xls;*.xlsx;*.xlsm;*.xlsb;*.et;*.csv|演示文稿|*.ppt;*.pptx;*.dps|PDF|*.pdf";
   if(open.ShowDialog()==DialogResult.OK)AddDocuments(open.FileNames);
  }
 }
 void Bind(string path,bool newOnly=false){
  if(path!=null&&MessageBox.Show("在「"+Group.Name+(newOnly?"」只显示从现在起新保存到此目录的文件？":"」显示此目录最近修改的 100 个支持文件？")+"\r\n\r\n"+path+
    "\r\n\r\n仅此层，不移动文件。会替换此框之前的关联，文件名将在桌面可见。","关联保存目录",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
  DocumentPins.Associate(index,path,newOnly);Page=0;Shelf.RefreshView();LinkedFiles.Poll();
  Feedback.ShowNote(path==null?"已取消关联，原件未变":newOnly?"已开启，只显示今后新保存的文件":"已关联，将自动显示此目录的常用文件","",null);
 }
 static void CopySavePath(string dir){
  if(!Directory.Exists(dir))throw new IOException("保存目录已移动或无法访问，请重新选择。");
  Clipboard.SetText(dir);
  Feedback.ShowNote("路径已复制 · 在另存为窗口按 Alt+D、Ctrl+V、回车","",null,6500);
 }
 void SetDestination(string dir){
  if(dir!=null&&MessageBox.Show("将此目录顶层最近修改的 100 个文件显示到「"+Group.Name+"」？\r\n\r\n"+dir+
   "\r\n\r\n已有文件名也会显示。确认后复制路径，不修改微信或 Knock 设置，不影响下载关联。","另存为到此框",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
  DocumentPins.SaveDirectory(index,dir);Page=0;Shelf.RefreshView();LinkedFiles.Poll();
  if(dir!=null)CopySavePath(dir);else Feedback.ShowNote("已取消保存目录，原件保留","",null);
 }
 void CategoryActions(ContextMenuStrip menu){
  if(IsBrowser)return;
  Add(menu,"添加文件…",ChooseDocuments);
  Add(menu,"固定文件夹…",delegate{
   using(var dlg=new FolderBrowserDialog{Description="选择要固定的文件夹，不移动原件",ShowNewFolderButton=false}){
    if(dlg.ShowDialog()==DialogResult.OK)AddDocuments(new[]{dlg.SelectedPath});
   }
  });
  var save=new ToolStripMenuItem("另存为到此框（微信 / Knock 等）");
  var destination=LinkedFiles.Source(index+6);
  if(destination!=null){
   save.DropDownItems.Add("复制保存路径",null,delegate{Shelf.Guard(delegate{CopySavePath(destination);});});
   save.DropDownItems.Add("打开保存目录",null,delegate{Shelf.Guard(delegate{Shelf.OpenExplorer(destination,false);});}).ToolTipText=destination;
   save.DropDownItems.Add("取消保存目录（保留原件）",null,delegate{Shelf.Guard(delegate{SetDestination(null);});});
   save.DropDownItems.Add(new ToolStripSeparator());
  }
  save.DropDownItems.Add(destination==null?"选择或新建保存目录…":"更换保存目录…",null,delegate{Shelf.Guard(delegate{
   using(var dlg=new FolderBrowserDialog{Description="选择微信、Knock 等软件另存为的文件夹，可新建独立文件夹。保留原来的下载关联。",ShowNewFolderButton=true}){
    if(dlg.ShowDialog()==DialogResult.OK)SetDestination(dlg.SelectedPath);
   }
  });});
  menu.Items.Add(save);
  var linked=new ToolStripMenuItem("自动显示下载 / 保存的文件");
  var source=LinkedFiles.Source(index);
  if(source!=null){
   var info=linked.DropDownItems.Add(source.Replace("&","&&"),null,delegate{Shelf.OpenFolder(source);});
   info.ToolTipText=source;
   linked.DropDownItems.Add("取消关联（保留文件）",null,delegate{Shelf.Guard(delegate{Bind(null);});});
  }
  linked.DropDownItems.Add("只显示新下载（Windows 下载目录）…",null,delegate{Shelf.Guard(delegate{Bind(LinkedFiles.Downloads(),true);});});
  linked.DropDownItems.Add("只显示新文件（自选目录）…",null,delegate{Shelf.Guard(delegate{
   using(var dialog=new FolderBrowserDialog{Description="选择微信或浏览器实际保存到的文件夹，仅显示之后的新文件",ShowNewFolderButton=false}){
    if(dialog.ShowDialog()==DialogResult.OK)Bind(dialog.SelectedPath,true);
   }
  });});
  linked.DropDownItems.Add(new ToolStripSeparator());
  linked.DropDownItems.Add("最近 100 个常用文件（含旧文件）…",null,delegate{Shelf.Guard(delegate{
   using(var dialog=new FolderBrowserDialog{Description="选择浏览器或微信保存文件的目录",ShowNewFolderButton=false}){
    if(dialog.ShowDialog()==DialogResult.OK)Bind(dialog.SelectedPath);
   }
  });});
  menu.Items.Add(linked);
  Add(menu,"重命名分类…",delegate{
   LabelEditor.Edit("重命名分类","只改这个框的标题，里面的项目和文件位置不变。",Group.Name,24,delegate(string name){DocumentPins.NameGroup(index,name);});
  });
  if(Group.Name!=Group.Original)Add(menu,"恢复分类原名",delegate{DocumentPins.NameGroup(index,null);Shelf.RefreshCategories();});
  menu.Items.Add(new ToolStripSeparator());
 }
 void PinActions(ContextMenuStrip menu,Entry item){
  if((item.Linked||IsBrowser)&&!item.Folder&&!DocumentPins.Accepts(item.Full))return;
  if(item.Document&&!item.Linked){
   Add(menu,"重新定位文档…",delegate{DocumentPins.Locate(item.Full);});
   Add(menu,"修改文档显示名…",delegate{
    LabelEditor.Edit("修改文档显示名","只改分类区里的显示名，磁盘上的文件名不变。",item.Label,60,delegate(string name){DocumentPins.NameDocument(item.Full,name);});
   });
   if(item.Label!=Path.GetFileNameWithoutExtension(item.Full))
    Add(menu,"恢复文档原名",delegate{DocumentPins.NameDocument(item.Full,null);Shelf.RefreshCategories();});
  }
  MoveMenu(menu,new[]{item});
 }
 void MoveMenu(ContextMenuStrip menu,Entry[] items){
  var list=new ToolStripMenuItem((IsBrowser?"放入分类区":"移动到其他分类")+(items.Length>1?" ("+items.Length+")":""));
  for(int i=0;i<Shelf.Groups.Count;i++){
   if(index==i)continue;
   int to=i;
   list.DropDownItems.Add(Shelf.Groups[i].Name.Replace("&","&&"),null,delegate{
    Shelf.Guard(delegate{Shelf.Panels[to].Transfer(items,IsBrowser,null);});
   });
  }
  menu.Items.Add(list);
 }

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
 public bool Loose;
 string folderPath="",notice="";
 int generation;
 static string baseFolder=Path.GetFullPath(Shelf.Desk);
 HashSet<string> selection=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
 string lastFile="";
 int lastTime=0,anchor=-1;
 Point lastPoint;
 Entry At(int n){int k=Page*Per+n;return n>=0&&n<Per&&k<Items.Count?Items[k]:null;}
 public void ClearSelection(){selection.Clear();anchor=-1;lastFile="";down=-1;selecting=false;}
 [DllImport("user32.dll")]static extern IntPtr SetCapture(IntPtr h);
 [DllImport("user32.dll")]static extern bool ReleaseCapture();
 [DllImport("user32.dll")]static extern IntPtr GetCapture();
 bool selecting;
 Rectangle marquee;
 void UpdateSelection(Point pos){
  int x=(int)(press.X/scale),y=(int)(press.Y/scale),right=(int)(pos.X/scale),bottom=(int)(pos.Y/scale);
  marquee=Rectangle.FromLTRB(Math.Min(x,right),Math.Min(y,bottom),Math.Max(x,right),Math.Max(y,bottom));
  selection.Clear();
  for(int i=0;i<Per;i++){
   var entry=At(i);
   if(entry!=null&&marquee.IntersectsWith(IsBrowser?BrowserCell(i):Cell(i)))selection.Add(entry.Full);
  }
  Draw();
 }
 void DrawSelection(Graphics g){
  if(!selecting||marquee.Width<1||marquee.Height<1)return;
  using(var fill=new SolidBrush(Color.FromArgb(42,123,194,255)))g.FillRectangle(fill,marquee);
  using(var stroke=new Pen(Color.LightSkyBlue))g.DrawRectangle(stroke,marquee);
 }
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
 public void Navigate(string path,bool reload=false,string focus=null){
  if(!IsBrowser)return;
  string target=Path.GetFullPath(path);
  string origin=focus??returnTo;returnTo=null;
  bool same=String.Equals(target,folderPath,StringComparison.OrdinalIgnoreCase);
  if(!same&&!String.Equals(target,baseFolder,StringComparison.OrdinalIgnoreCase))Loose=false;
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
  bool loose=Loose;
  var classified=loose?new HashSet<string>(Shelf.Groups.SelectMany(g=>g.Items).Select(x=>x.Full),StringComparer.OrdinalIgnoreCase):null;
  bg.DoWork+=delegate(object s,System.ComponentModel.DoWorkEventArgs e){
   var files=Scan(target);
   if(loose)files.RemoveAll(x=>x.Folder||classified.Contains(x.Full)||Shelf.IsLink(x.Full));
   e.Result=files;
  };
  bg.RunWorkerCompleted+=delegate(object s,System.ComponentModel.RunWorkerCompletedEventArgs e){
   bg.Dispose();
   if(expected!=generation || !Alive)return;
   loading=false;
   if(e.Error==null){
    var next=(List<Entry>)e.Result;
    if(!reload&&!loose&&target!=baseFolder)Recent.Record(target,true);
    if(reload && origin==null && notice.Length==0 && contents.Count==next.Count &&
     contents.Zip(next,(x,y)=>x.Full==y.Full&&x.Folder==y.Folder).All(equal=>equal))return;
    int saved;
    if(!reload&&origin!=null&&positions.TryGetValue(target,out saved))Page=saved;
    contents.Clear();contents.AddRange(next);
    selection.RemoveWhere(p=>!contents.Any(x=>x.Full==p));
    if(!String.IsNullOrEmpty(origin)){
     int pos=contents.FindIndex(x=>String.Equals(x.Full,origin,StringComparison.OrdinalIgnoreCase));
     if(pos>=0){Page=pos/Per;selection.Clear();selection.Add(contents[pos].Full);}
    }
    notice=contents.Count==0?(Loose?"没有未分类的桌面文件":"文件夹是空的"):"";
   }else{contents.Clear();notice="无法读取这个目录。请返回上一级或用资源管理器打开。";}
   down=-1;lastFile="";Draw();
  };
  bg.RunWorkerAsync();
 }
 void Up(){
  if(Loose){Loose=false;Navigate(baseFolder);return;}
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
  return ShelfMenu.Style(menu);
 }
 void Ancestors(){
  ShowMenu(PathMenu());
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
    Color accent=ShelfTheme.Text,sub=Color.FromArgb(196,212,225);
    Box(g,new RectangleF(1,1,540,754),Color.FromArgb(244,ShelfTheme.Surface),21);
    Box(g,new RectangleF(16,15,76,32),Color.FromArgb(26,Color.White),10);
    TextAt(g,"‹  返回",smallBold,accent,new Rectangle(16,13,76,34),false);
    var here=Loose?"未分类文件":folderPath==baseFolder?"全部桌面项目":Path.GetFileName(folderPath);
    TextAt(g,here,Shelf.title,Color.White,new Rectangle(103,12,108,36),true);
    Box(g,new RectangleF(215,14,54,32),Color.FromArgb(hot==44?62:25,accent),9);
    TextAt(g,"搜索",Shelf.small,accent,new Rectangle(215,13,54,34),false);
    NewButton(g,275,14,70,accent);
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
    TextAt(g,selection.Count>1?"已选 "+selection.Count+" 项 · 右键批量整理":Items.Count+" 项    单击进入文件夹 · 双击打开文件",Shelf.small,sub,new Rectangle(18,699,313,44),true);
    TextAt(g,"‹",Shelf.title,Color.White,new Rectangle(337,697,44,44),false);
    TextAt(g,(Page+1)+" / "+Pages,Shelf.small,sub,new Rectangle(383,699,91,44),false);
    TextAt(g,"›",Shelf.title,Color.White,new Rectangle(481,697,44,44),false);
    DrawSelection(g);
   }
   return b;
  }
 }
 int BrowserHit(int x,int y){
  if(y>=10&&y<48&&x>=214&&x<272)return 44;
  if(y>=10&&y<48&&x>=272&&x<347)return 37;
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
  var cp=new CreateParams{Parent=IntPtr.Zero,Caption="DesktopShelf "+id,Style=unchecked((int)0x80000000),ExStyle=0x00080080,X=p.X,Y=p.Y,Width=width,Height=height};
  CreateHandle(cp);AllowDocuments();Draw();SetWindowPos(Handle,new IntPtr(1),p.X,p.Y,width,height,0x50);EnsureDesktop(host);
 }
 [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int cmd);
 [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr h,uint cmd);
 // A separate top-level tool window, kept behind ordinary programs. Never parent it
 // to the 24H2 desktop, which may not composite layered child windows.
 public void EnsureDesktop(IntPtr desktop){
  if(Alive)AnchorWindow(Handle,desktop);
 }
 public void HidePanel(){if(Alive)ShowWindow(Handle,0);}
 public static void AnchorWindow(IntPtr Handle,IntPtr desktop){
  if(Handle==IntPtr.Zero||desktop==IntPtr.Zero)return;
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
 public void ClosePanel(){generation++;StopWatching();if(Alive){if(drop!=null){RevokeDragDrop(Handle);drop=null;}DestroyHandle();}}
 public void Draw(){
  if(!Alive)return;
  if(selection.Count>0){
   var visible=new HashSet<string>(Items.Select(item=>item.Full),StringComparer.OrdinalIgnoreCase);
   selection.RemoveWhere(p=>!visible.Contains(p));
  }
  using(var b=Render()){
   var screen=IntPtr.Zero;var dc=CreateCompatibleDC(screen);var bitmap=b.GetHbitmap(Color.FromArgb(0));
   var prev=SelectObject(dc,bitmap);
   try{
    Point pt=Point.Empty;Size s=b.Size;Blend blend=new Blend{alpha=255,format=1};
    if(!UpdateLayeredWindow(Handle,screen,IntPtr.Zero,ref s,dc,ref pt,0,ref blend,2))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
   }finally{SelectObject(dc,prev);DeleteObject(bitmap);DeleteDC(dc);}
  }
 }
 public static GraphicsPath Round(RectangleF r,float rad){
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
  if(index==0)return new Rectangle(13+182*(i%2),54+47*(i/2),178,44);
  return new Rectangle(9+74*(i%5),55+86*(i/5),74,82);
 }
 void NewButton(Graphics g,int left,int top,int w,Color accent,string label="新建"){
  bool raised=hot==37||hot==38;
  accent=raised?ShelfTheme.Surface:ShelfTheme.Text;
  ShelfTheme.Tile(g,new RectangleF(left,top,w,29),raised?ShelfTheme.Text:Color.FromArgb(22,Color.White),Color.FromArgb(43,Color.White),8);
  using(var pen=new Pen(accent,1.6f)){
   float x=left+(w-29)/2f;
   g.DrawLine(pen,x-4,top+14,x+4,top+14);g.DrawLine(pen,x,top+10,x,top+18);
  }
  TextAt(g,label,Shelf.small,accent,new Rectangle(left+14,top-1,w-14,30),false);
 }
 public Bitmap Render(){
  Page=Math.Max(0,Math.Min(Pages-1,Page));
  if(IsBrowser)return RenderFolder();
  var b=new Bitmap(width,height,PixelFormat.Format32bppPArgb);
  using(var g=Graphics.FromImage(b)){
   g.ScaleTransform(scale,scale);g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
   var rect=new RectangleF(1,1,385,235);
   using(var path=Round(rect,20))
   using(var fill=new LinearGradientBrush(rect,Color.FromArgb(222,34,39,47),Color.FromArgb(227,19,23,29),75f))
   using(var pen=new Pen(Color.FromArgb(65,255,255,255),1)){
    g.FillPath(fill,path);g.DrawPath(pen,path);
   }
   var accent=Group.Accent;
   using(var dot=new SolidBrush(accent))g.FillEllipse(dot,17,23,8,8);
   TextAt(g,Group.Name,Shelf.title,hot==20?accent:Color.White,new Rectangle(index==0?29:32,8,index==0?94:114,39),true);
   int nx=index==0?111:134;
   Box(g,new RectangleF(nx,17,32,22),Color.FromArgb(22,Color.White),7);
   TextAt(g,selection.Count>1?"✓"+selection.Count:Group.Items.Count.ToString(),Shelf.small,ShelfTheme.Text,new Rectangle(nx,16,32,22),false);
   using(var pen=new Pen(Color.FromArgb(36,255,255,255)))g.DrawLine(pen,18,52,369,52);
   var soft=Color.FromArgb(207,214,224);
   if(index==0){
    Box(g,new RectangleF(147,13,57,29),Color.FromArgb(hot==25?50:19,Color.White),8);
    TextAt(g,"原桌面",Shelf.small,ShelfTheme.Text,new Rectangle(147,12,57,30),false);
    NewButton(g,208,13,55,accent);
    Box(g,new RectangleF(13,196,362,32),Color.FromArgb(18,Color.White),9);
    for(int j=0;j<5;j++){
     int x=15+j*72;
     if(hot==(j>=3?42+j:40+j))Box(g,new RectangleF(x,198,68,28),Color.FromArgb(35,Color.White),7);
     if(j>0)using(var divider=new Pen(Color.FromArgb(38,Color.White)))g.DrawLine(divider,x-2,205,x-2,219);
     TextAt(g,j==0?"全部项目":j==1?"未分类":j==2?"下载":j==3?"最近打开":"原生图标",Shelf.small,ShelfTheme.Text,new Rectangle(x,197,68,30),false);
    }
   }
   else NewButton(g,173,13,58,accent,"添加");
   int search=index==0?277:251,prev=index==0?301:280,next=index==0?367:358;
   if(hot>=21&&hot<=23)Box(g,new RectangleF((hot==21?search:hot==22?prev:next)-12,12,24,30),Color.FromArgb(38,Color.White),9);
   using(var p=new Pen(hot==21?accent:soft,1.7f)){
    g.DrawEllipse(p,search-7,20,11,11);g.DrawLine(p,search+3,30,search+8,35);
   }
   using(var pen=new Pen(hot==22?accent:soft,1.7f))g.DrawLines(pen,new Point[]{new Point(prev+3,22),new Point(prev-2,27),new Point(prev+3,32)});
   using(var pen=new Pen(hot==23?accent:soft,1.7f))g.DrawLines(pen,new Point[]{new Point(next-2,22),new Point(next+3,27),new Point(next-2,32)});
   TextAt(g,(Page+1)+(index==0?"/":" / ")+Pages,Shelf.small,soft,new Rectangle(prev+7,9,next-prev-14,36),false);
   if(Group.Items.Count==0 && index!=0){
    Box(g,new RectangleF(21,69,346,149),Color.FromArgb(hot==38?22:10,Color.White),12);
    bool inbox=(LinkedFiles.Source(index+6)??LinkedFiles.Source(index))!=null;
    TextAt(g,inbox?"已关联保存目录":"＋  添加文件",Shelf.title,accent,new Rectangle(29,87,330,37),false);
    TextAt(g,inbox?Path.GetFileName(LinkedFiles.Source(index+6)??LinkedFiles.Source(index)):"文档、图片、视频、项目文件，可多选",Shelf.small,soft,new Rectangle(35,124,318,28),false);
    Box(g,new RectangleF(92,158,205,32),Color.FromArgb(24,Color.White),8);
    TextAt(g,inbox?(LinkedFiles.Source(index+6)==null&&LinkedFiles.NewOnly(index)?"等待新文件 · 打开目录":"打开关联目录"):"只显示新下载  ›",Shelf.small,ShelfTheme.Text,new Rectangle(92,158,205,32),false);
   }
   for(int i=0;i<Per && Page*Per+i<Group.Items.Count;i++){
    var e=Group.Items[Page*Per+i];var r=Cell(i);bool hover=hot==i;
    if(selection.Contains(e.Full))Box(g,r,Color.FromArgb(78,111,182,237),12);else if(hover)Box(g,r,Color.FromArgb(40,Color.White),12);
    if(index==0&&!e.Folder){
     g.DrawImage(Shelf.GetIcon(e),new Rectangle(r.X+7,r.Y+8,32,32));
     TextAt(g,e.Label,Shelf.small,Color.White,new Rectangle(r.X+45,r.Y,131,r.Height),true);
    }else if(index==0){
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
   DrawSelection(g);
   if(dropHover&&dragItem!=null&&dropCell>=0){
    using(var stroke=new Pen(accent,2.5f)){
     var slot=Cell(dropCell);using(var outline=Round(slot,10))g.DrawPath(stroke,outline);
    }
   }else if(dropHover){
    Box(g,new RectangleF(10,57,367,168),Color.FromArgb(247,34,53,68),15);
    TextAt(g,"松开放入「"+Group.Name+"」",Shelf.title,accent,new Rectangle(18,97,350,44),false);
    TextAt(g,dragItem==null?"仅添加入口，原件留在原处":"仅调整分类，原件留在原处",Shelf.small,soft,new Rectangle(18,141,350,34),false);
   }
  }
  return b;
 }
 int Hit(Point p){
  int x=(int)(p.X/scale),y=(int)(p.Y/scale);
  if(IsBrowser)return BrowserHit(x,y);
  if(index==0&&y>=198&&y<227&&x>=15&&x<371)return x<85?40:x<157?41:x<229?42:x<301?45:46;
  if(index==0 && y<52)return x<145?20:x<206?25:x<265?37:x<290?21:x<314?22:x<354?24:23;
  if(y<52)return x<170?20:x<235?38:x<267?21:x<300?22:x<339?24:23;
  if(index!=0&&Group.Items.Count==0&&new Rectangle(92,158,205,32).Contains(x,y))return 43;
  if(index!=0&&Group.Items.Count==0&&new Rectangle(29,75,330,125).Contains(x,y))return 38;
  for(int i=0;i<Per&&Page*Per+i<Group.Items.Count;i++)if(Cell(i).Contains(x,y))return i;
  return -1;
 }
 public void Hover(){
  if(!Alive)return;
  Point p=Cursor.Position;int next=-1;
  if(WindowFromPoint(p)==Handle){ScreenToClient(Handle,ref p);next=Hit(p);}
  if(next!=hot){hot=next;Draw();}
 }
 void Flip(int n){down=-1;lastFile="";Page=(Page+n+Pages)%Pages;Draw();}

 void NewDocument(string parent,string ext){
  if(String.IsNullOrEmpty(parent))return;
  using(var dialog=new NewFolderDialog(parent,ext)){
   if(dialog.ShowDialog()==DialogResult.OK)ShowDocument(parent,dialog.CreatedPath);
  }
 }
 void ShowDocument(string parent,string path){
  if(IsBrowser){ClearSelection();Navigate(parent,true,path);}
  else{
   try{AddDocuments(new[]{path});}
   catch(Exception e){Shelf.OpenExplorer(path,true);MessageBox.Show("文件已创建，添加入口失败。"+e.Message);return;}
   if(Shelf.Browser!=null&&Shelf.Browser.Alive&&Shelf.Browser.folderPath==parent)Shelf.Browser.RefreshFolder();
  }
  Feedback.ShowNote("已创建 "+Path.GetFileName(path),"打开",delegate{Shelf.Launch(path);},4500);
 }
 void OfficeActions(ContextMenuStrip menu){
  string parent=IsBrowser?folderPath:Shelf.Desk;
  string where=IsBrowser?"在当前目录新建":"在桌面新建";
  Add(menu,where+" Word 文档…",delegate{NewDocument(parent,".docx");});
  Add(menu,where+" Excel 工作簿…",delegate{NewDocument(parent,".xlsx");});
  Add(menu,where+" PPT 演示文稿…",delegate{NewDocument(parent,".pptx");});
  Add(menu,where+" 文本文档…",delegate{NewDocument(parent,".txt");});
 }
 ContextMenuStrip NewMenu(){
  var menu=new ContextMenuStrip{Font=Shelf.small,ShowImageMargin=false};
  Add(menu,"新建文件夹…",delegate{NewFolder(IsBrowser?folderPath:Shelf.Desk);});
  OfficeActions(menu);
  return ShelfMenu.Style(menu);
 }
 void NewFolder(string parent){
  if(String.IsNullOrEmpty(parent))return;
  string created;
  using(var dialog=new NewFolderDialog(parent)){
   if(dialog.ShowDialog()!=DialogResult.OK)return;
   created=dialog.CreatedPath;
  }
  ShowCreated(parent,created);
 }
 void ShowCreated(string parent,string created){
  bool root=String.Equals(parent,baseFolder,StringComparison.OrdinalIgnoreCase);
  if(root){
   if(IsBrowser)Loose=false;
   Shelf.RefreshCategories();
   var panel=Shelf.Panels[0];
   int pos=Shelf.Groups[0].Items.FindIndex(e=>String.Equals(e.Full,created,StringComparison.OrdinalIgnoreCase));
   if(panel!=null && pos>=0){
    panel.ClearSelection();panel.Page=pos/panel.Per;panel.selection.Add(created);panel.Draw();
   }
   if(pos<0)Shelf.OpenFolder(parent,created);
  }
  var browser=Shelf.Browser;
  if(browser!=null && browser.Alive && String.Equals(browser.folderPath,parent,StringComparison.OrdinalIgnoreCase)){
   browser.ClearSelection();browser.Navigate(parent,true,created);
  }else if(!root)Shelf.OpenFolder(parent,created);
  Feedback.ShowNote("已创建  "+Path.GetFileName(created),"打开",delegate{Shelf.OpenFolder(created);},3600);
 }
 void Click(int n){
  if(n==44&&IsBrowser){FileFinder.Open(folderPath);return;}
  if(n==46&&index==0){Shelf.SwitchIcons();return;}
  if(n==45){FileFinder.Open(null);return;}
  if(n==42){Shelf.OpenFolder(LinkedFiles.Downloads());return;}
  if(n==43){
   var path=LinkedFiles.Source(index+6)??LinkedFiles.Source(index);
   if(path==null)Bind(LinkedFiles.Downloads(),true);else Shelf.OpenFolder(path);
   return;
  }
  if(n==40||n==41){Shelf.RefreshCategories();Shelf.OpenFolder(Shelf.Desk,null,n==41);return;}
  if(n==38&&!IsBrowser){ChooseDocuments();return;}
  if(n==37&&(IsBrowser||index==0)){ShowMenu(NewMenu());return;}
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
  if(ctrl||shift){
   int absolute=Page*Per+n;
   if(shift && anchor>=0){
    if(!ctrl)selection.Clear();
    for(int i=Math.Min(anchor,absolute);i<=Math.Max(anchor,absolute)&&i<Items.Count;i++)selection.Add(Items[i].Full);
   }else{if(!selection.Add(e.Full))selection.Remove(e.Full);anchor=absolute;}
   lastFile="";Draw();return;
  }
  var pos=Cursor.Position;
  bool twice=lastFile==e.Full && unchecked((uint)(Environment.TickCount-lastTime))<=SystemInformation.DoubleClickTime
    && Math.Abs(pos.X-lastPoint.X)<=SystemInformation.DoubleClickSize.Width && Math.Abs(pos.Y-lastPoint.Y)<=SystemInformation.DoubleClickSize.Height;
  ClearSelection();selection.Add(e.Full);anchor=Page*Per+n;
  lastFile=e.Full;lastTime=Environment.TickCount;lastPoint=pos;Draw();
  if(e.Folder){
   lastFile="";
   if(IsBrowser)Navigate(e.Full);else e.Run();
  }else if(twice){lastFile="";e.Run();}
 }
 static void Add(ContextMenuStrip menu,string text,Action act){
  menu.Items.Add(text,null,delegate{Shelf.Guard(act);});
 }
 void WindowsMenu(Entry item,Point where){
  string path=item==null?(IsBrowser?folderPath:Shelf.Desk):item.Full;
  if(item!=null&&(item.Document||item.PinnedFolder)&&!DocumentPins.EnsureTarget(path))return;
  if(!File.Exists(path)&&!Directory.Exists(path))throw new IOException("项目已移动或删除，请先刷新。");
  try{
   int count=item==null?ShellActions.Background(path,Handle,where,false):ShellActions.Show(path,Handle,where,false);
   if(count<1){
    Shelf.OpenExplorer(path,item!=null);
    Feedback.ShowNote("已在资源管理器定位，请按 Shift+F10 查看系统菜单","",null,4200);
   }
  }catch(COMException){Shelf.OpenExplorer(path,item!=null);}
  finally{Shelf.RefreshView();}
 }
 void Properties(Entry item){
  if((item.Document||item.PinnedFolder)&&!DocumentPins.EnsureTarget(item.Full))return;
  ShellActions.Properties(Handle,item.Full);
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
     Add(menu,"展开文件夹",item.Run);
     Add(menu,"在此文件夹内新建子文件夹…",delegate{NewFolder(item.Full);});
     Add(menu,"用资源管理器打开",delegate{Shelf.OpenExplorer(item.Full,false);});
    }else Add(menu,item.Linked&&!DocumentPins.Accepts(item.Full)?"在资源管理器中查看":"打开",item.Run);
    Add(menu,"在资源管理器中定位",delegate{Shelf.OpenExplorer(item.Full,true);});
    if(!item.Folder&&DocumentPins.Editable(item.Full)&&(item.Document||IsBrowser)){
     var key=Cleanup.Identity(item.Full);
     Add(menu,"重命名原文件…",delegate{OriginalDocument.Edit(item.Full,key);});
    }
    PinActions(menu,item);
   }
   if(chosen.Length>1)MoveMenu(menu,chosen);
   if(!IsBrowser&&chosen.All(e=>!e.Linked||DocumentPins.Accepts(e.Full)))Add(menu,"移到本分类最前",delegate{Transfer(chosen,false,null);});
   Add(menu,"复制  Ctrl+C",delegate{CopyEntries(chosen);});
   if(!IsBrowser){
    menu.Items.Add(new ToolStripSeparator());
    Add(menu,"从分类区移出"+(chosen.Length>1?" "+chosen.Length+" 项":"")+"（保留原件）",delegate{Cleanup.Remove(chosen);});
   }
   if(chosen.Length==1){
    if(!item.Folder&&DocumentPins.Editable(item.Full)&&(item.Document||IsBrowser)){
     var key=Cleanup.Identity(item.Full);
     Add(menu,"删除原文件（移到回收站）…",delegate{OriginalDocument.Ask(item.Full,key);});
    }
    var location=Cursor.Position;
    menu.Items.Add(new ToolStripSeparator());
    Add(menu,ShellActions.NeedsExplorer(item.Full)?"Windows 右键菜单…（转到资源管理器）":"Windows 右键菜单…（操作原件）",delegate{WindowsMenu(item,location);});
    Add(menu,"属性  Alt+Enter",delegate{Properties(item);});
   }
   menu.Items.Add(new ToolStripSeparator());
  }else{
   ClearSelection();var location=Cursor.Position;
   Add(menu,IsBrowser?"Windows 当前目录菜单…":"Windows 桌面目录菜单…",delegate{WindowsMenu(null,location);});
  }
  Add(menu,IsBrowser?"粘贴文件副本…  Ctrl+V":"粘贴为分类入口  Ctrl+V",Paste);
  if(index==0||IsBrowser){
   var parent=IsBrowser?folderPath:Shelf.Desk;
   Add(menu,IsBrowser?"在当前目录新建文件夹…":"在桌面新建文件夹…",delegate{NewFolder(parent);});
   menu.Items.Add(new ToolStripSeparator());
  }
  OfficeActions(menu);
  CategoryActions(menu);
  Cleanup.AddActions(menu);
  if(item==null){
   Add(menu,"打开桌面目录",Shelf.Browse);
   Add(menu,"查找文件夹",delegate{Shelf.Search(true);});
   Add(menu,"搜索全部桌面项目",delegate{Shelf.Search(false);});
   Add(menu,"编辑软件分类",delegate{Process.Start("notepad.exe","\""+Path.Combine(Shelf.Home,"分类.txt")+"\"");});
  }
  Add(menu,"刷新分类区",Shelf.RefreshView);
  menu.Items.Add(new ToolStripSeparator());
  Add(menu,"显示原生图标（保留程序坞）",Shelf.SwitchIcons);
  Add(menu,"切回 Windows 原桌面",Shelf.Stop);
  return ShelfMenu.Style(menu);
 }
 void Menu(int n){
  if((Control.ModifierKeys&Keys.Shift)!=0){WindowsMenu(At(n),Cursor.Position);return;}
  ShowMenu(BuildMenu(n));
 }
 static ContextMenuStrip activeMenu;
 [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
 [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
 static bool Inside(ToolStripDropDown popup,Point p){
  if(!popup.Visible)return false;
  if(popup.Bounds.Contains(p))return true;
  foreach(var item in popup.Items.OfType<ToolStripDropDownItem>())
   if(item.HasDropDownItems&&Inside(item.DropDown,p))return true;
  return false;
 }
 static bool Outside(ToolStripDropDown menu,Point p,bool click,bool escape){
  return escape||(click&&!Inside(menu,p));
 }
 void ShowMenu(ContextMenuStrip menu){
  Draw();
  if(activeMenu!=null)activeMenu.Close();
  activeMenu=menu;
  // No-activate desktop panels do not always receive a focus-loss message.
  var dismiss=new Timer{Interval=25};
  IntPtr foreground=IntPtr.Zero;
  dismiss.Tick+=delegate{
   var current=GetForegroundWindow();
   bool pressed=GetAsyncKeyState(1)<0||GetAsyncKeyState(2)<0||GetAsyncKeyState(4)<0;
   if(Outside(menu,Cursor.Position,pressed,GetAsyncKeyState(27)<0)||
      (current!=IntPtr.Zero&&foreground!=current&&current!=menu.Handle&&!Inside(menu,Cursor.Position)))menu.Close();
  };
  menu.Closed+=delegate{dismiss.Stop();dismiss.Dispose();if(activeMenu==menu)activeMenu=null;};
  menu.Closed+=delegate{var delay=new Timer{Interval=500};delay.Tick+=delegate{delay.Stop();delay.Dispose();menu.Dispose();};delay.Start();};
  menu.Show(Cursor.Position);
  foreground=GetForegroundWindow();if(menu.Visible)dismiss.Start();
 }
 static void CopyEntries(Entry[] entries){
  if(entries.Length==0)return;
  var paths=new System.Collections.Specialized.StringCollection();
  foreach(var e in entries){
   if((e.Document||e.PinnedFolder)&&!DocumentPins.Matches(e.Full,Cleanup.Identity(e.Full)))
    throw new IOException("原件已变化，请核对后再复制。");
   if(!File.Exists(e.Full)&&!Directory.Exists(e.Full))throw new IOException("项目已移动，请先刷新。");
   paths.Add(e.Full);
  }
  Clipboard.SetFileDropList(paths);
  Feedback.ShowNote("已复制 "+paths.Count+" 项 · 在分类框粘贴只固定入口","",null,2700);
 }
 public static string[] CopyPlan(string parent,string[] sources){
  if(!Directory.Exists(parent))throw new DirectoryNotFoundException("目标目录不存在。");
  var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  var plan=new List<string>();
  foreach(string p in sources){
   if(!DocumentPins.Accepts(p)||!File.Exists(p)||(File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
    throw new IOException("只复制常用文件。文件夹、链接或其他格式请用资源管理器。");
   string dest=Path.Combine(parent,Path.GetFileName(p));
   if(!names.Add(dest)||File.Exists(dest)||Directory.Exists(dest))
    throw new IOException("存在同名项目，未开始复制。请改名后再试。");
   plan.Add(dest);
  }
  return plan.ToArray();
 }
 public static void CopyFiles(string parent,string[] sources,Func<string,bool> confirm){
  var plan=CopyPlan(parent,sources);
  if(plan.Length==0||!confirm(parent))return;
  int count=0;
  try{
   for(;count<plan.Length;count++)File.Copy(sources[count],plan[count],false);
  }catch(Exception ex){throw new IOException("复制中断，已完成 "+count+" 项。"+ex.Message,ex);}
 }
 void Paste(){
  var paths=Clipboard.GetFileDropList().Cast<string>().ToArray();
  if(paths.Length==0)throw new IOException("请先复制文件或文件夹。");
  if(!IsBrowser){AddDocuments(paths);return;}
  string parent=folderPath;
  if(CopyPlan(parent,paths).Length==0||MessageBox.Show("复制 "+paths.Length+" 个文件到以下目录？原件保持不变，已有文件不会被覆盖。\r\n\r\n"+parent,"粘贴文件副本",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
  var task=new System.ComponentModel.BackgroundWorker();
  task.DoWork+=delegate{CopyFiles(parent,paths,p=>true);};
  task.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e){
   task.Dispose();Shelf.RefreshView();
   Feedback.ShowNote(e.Error==null?"已复制 "+paths.Length+" 个文件到 "+parent:e.Error.Message,"",null,4500);
  };
  task.RunWorkerAsync();
 }
 void KeyAction(Keys keys){
  if(keys==(Keys.Control|Keys.F)){if(IsBrowser)FileFinder.Open(folderPath);else Shelf.Search(false);return;}
  if(keys==(Keys.Control|Keys.H)){FileFinder.Open(null);return;}
  var selected=Items.Where(e=>selection.Contains(e.Full)).ToArray();
  if(keys==Keys.F5){Shelf.RefreshView();return;}
  if(keys==(Keys.Control|Keys.Shift|Keys.C)&&selected.Length>0){
   Clipboard.SetText(String.Join(Environment.NewLine,selected.Select(e=>"\""+e.Full+"\"")));
   Feedback.ShowNote("已复制 "+selected.Length+" 个路径","",null,1900);return;
  }
  if(keys==(Keys.Alt|Keys.Enter)&&selected.Length==1){Properties(selected[0]);return;}
  if(keys==(Keys.Shift|Keys.F10)||keys==Keys.Apps){
   if(selected.Length>1){Feedback.ShowNote("多个项目请在原生图标模式中操作","",null);return;}
   WindowsMenu(selected.FirstOrDefault(),Cursor.Position);return;
  }
  if(keys==Keys.Escape){if(selection.Count==0&&IsBrowser)Shelf.CloseBrowser();else{ClearSelection();Draw();}}
  else if(keys==Keys.PageDown||keys==Keys.PageUp)Flip(keys==Keys.PageDown?1:-1);
  else if(keys==Keys.Back&&IsBrowser)Up();
  else if(keys==(Keys.Control|Keys.A)){
   selection.Clear();foreach(var e in Items)selection.Add(e.Full);anchor=0;Draw();
   Feedback.ShowNote("已选择 "+selection.Count+" 项（含其他页）","",null,2000);
  }
  else if(keys==(Keys.Control|Keys.C))CopyEntries(selected);
  else if(keys==(Keys.Control|Keys.V))Paste();
  else if(keys==(Keys.Control|Keys.Shift|Keys.N))NewFolder(IsBrowser?folderPath:Shelf.Desk);
  else if(keys==Keys.Enter&&selected.Length==1){
   if(IsBrowser&&selected[0].Folder)Navigate(selected[0].Full);else selected[0].Run();
  }
  else if(keys==Keys.F2){
   if(selected.Length==1&&!selected[0].Folder&&DocumentPins.Editable(selected[0].Full))
    OriginalDocument.Edit(selected[0].Full,Cleanup.Identity(selected[0].Full));
   else Feedback.ShowNote("F2 适用于单个本地文档，其他项目请用 Windows 右键菜单","",null,3200);
  }
 }
 protected override void WndProc(ref Message m){
  if(ShellActions.Handle(ref m))return;
  int xy=(int)m.LParam.ToInt64();var p=new Point((short)xy,(short)(xy>>16));
  switch(m.Msg){
   case 0x10:Shelf.Stop();return;
   // Take keyboard focus only on an explicit mouse click. No global shortcuts.
   case 0x21:m.Result=(IntPtr)1;return;
   case 0x104:
    if(m.WParam.ToInt32()!=(int)Keys.Enter&&m.WParam.ToInt32()!=(int)Keys.F10)break;
    goto case 0x100;
   case 0x100:
    if(GetForegroundWindow()==Handle&&activeMenu==null&&((m.LParam.ToInt64()>>30)&1)==0){
     Keys keys=(Keys)m.WParam.ToInt32()|Control.ModifierKeys;
     Shelf.Guard(delegate{KeyAction(keys);});
    }
    return;
   case 0x201:
    press=p;down=Hit(p);
    selecting=down<0&&p.Y>=(IsBrowser?90:52)*scale;
    if(selecting){marquee=Rectangle.Empty;anchor=-1;lastFile="";}
    if(selecting||At(down)!=null)SetCapture(Handle);
    return;
   case 0x200:
    if((m.WParam.ToInt64()&1)!=0){
     if(selecting)UpdateSelection(p);
     else if(down>=0)Shelf.Guard(delegate{StartDrag(p);});
    }
    return;
   case 0x202:
    int n=Hit(p);bool click=!selecting&&down==n;
    if(selecting){UpdateSelection(p);selecting=false;Draw();}
    down=-1;
    if(GetCapture()==Handle)ReleaseCapture();
    if(click)Shelf.Guard(delegate{Click(n);});
    return;
   case 0x215:
    down=-1;if(selecting){selecting=false;Draw();}
    break;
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
 public static void Native(bool show){
  if(!changed||ending||UserHidden()){
   if(show)throw new IOException("请先在 Windows 桌面右键 → 查看 → 显示桌面图标。");
   return;
  }
  missing=0;
  if(!ShowList(show))throw new IOException("桌面图标暂时不可用，请稍后重试。");
 }
 public static void Maintain(IntPtr desktop){
  if(!changed||ending)return;
  if(Shelf.ShowingIcons){
   var icons=ListView(desktop);
   if(icons!=IntPtr.Zero&&Shown(icons)){missing=0;return;}
   if(++missing>4)Shelf.Guard(Shelf.BackToGroups);
   return;
  }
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
 public static string Identity(string path){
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
 public static void RestoreAdded(string[] added){
  if(Removed.Count==0)return;
  var keys=new HashSet<string>(added.Select(Identity).Where(id=>id.Length>0),cmp);
  var clear=Removed.Where(p=>keys.Contains(ids[p])||(String.IsNullOrEmpty(ids[p])&&added.Contains(p,cmp))).ToArray();
  if(clear.Length>0)Save(Removed.Except(clear,cmp).ToArray());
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
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr h,StringBuilder name,int size);
 public static bool IsDock(IntPtr h){
  var name=new StringBuilder(64);
  return h!=IntPtr.Zero&&GetClassName(h,name,name.Capacity)>0&&name.ToString()=="PixelPerchBar"&&Ours(h);
 }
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
 [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
 static extern bool SHObjectProperties(IntPtr owner,uint kind,string path,string page);
 [DllImport("shell32.dll")]static extern uint ILGetSize(IntPtr pidl);
 // Offer the Explorer CIDA alongside CF_HDROP. An empty parent PIDL means desktop.
 public static void AddDragFormats(DataObject data,string[] paths){
  if(paths.Length==0||paths.Length>256)return;
  var parts=new List<byte[]>{new byte[2]};
  foreach(string path in paths){
   IntPtr item;
   if(SHParseDisplayName(path,IntPtr.Zero,out item,0,IntPtr.Zero)<0||item==IntPtr.Zero)return;
   try{
    uint size=ILGetSize(item);if(size<2||size>65536)return;
    var bytes=new byte[size];Marshal.Copy(item,bytes,0,bytes.Length);parts.Add(bytes);
   }finally{Marshal.FreeCoTaskMem(item);}
  }
  using(var output=new MemoryStream())
  using(var writer=new BinaryWriter(output)){
   writer.Write(paths.Length);
   int start=4*(parts.Count+1);
   foreach(var part in parts){writer.Write(start);start+=part.Length;}
   foreach(var part in parts)writer.Write(part);
   data.SetData("Shell IDList Array",false,new MemoryStream(output.ToArray()));
  }
 }
 // This extension crashed the native test host on teardown (0xc0000409).
 // Leave the registration untouched and delegate affected file verbs to Explorer.
 public static bool NeedsExplorer(string path){
  if(Directory.Exists(path)&&Directory.GetParent(path)!=null)return false;
  try{
   using(var handler=Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"CLSID\{ADEA1FEC-5832-4B19-9B1D-C6EF361BD85D}\InprocServer32")){
    return handler!=null&&Convert.ToString(handler.GetValue("")).IndexOf("context_menu_ext.dll",StringComparison.OrdinalIgnoreCase)>=0;
   }
  }catch(System.Security.SecurityException){return true;}
  catch(UnauthorizedAccessException){return true;}
 }
 public static void Properties(IntPtr owner,string path){
  if(NeedsExplorer(path)){
   Shelf.OpenExplorer(path,true);Feedback.ShowNote("已在资源管理器定位，请按 Alt+Enter 查看属性","",null,4000);return;
  }
  if(!SHObjectProperties(owner,2,path,null))Shelf.OpenExplorer(path,true);
 }
 delegate int Bind(IntPtr self,IntPtr child,IntPtr context,ref Guid iid,out IntPtr result);
 delegate int ViewObject(IntPtr self,IntPtr owner,ref Guid iid,out IntPtr result);
 public static int Show(string path,IntPtr owner,Point pos,bool checkOnly){
  if(NeedsExplorer(path))return 0;
  return ShowCore(path,owner,pos,checkOnly,false);
 }
 public static int Background(string path,IntPtr owner,Point pos,bool checkOnly){
  return ShowCore(path,owner,pos,checkOnly,true);
 }
 static int ShowCore(string path,IntPtr owner,Point pos,bool checkOnly,bool background){
  IntPtr pidl=IntPtr.Zero,parent=IntPtr.Zero,cm=IntPtr.Zero,menu=IntPtr.Zero,child;
  try{
   Guid sf=new Guid("000214E6-0000-0000-C000-000000000046"),ctx=new Guid("000214E4-0000-0000-C000-000000000046"),ctx3=new Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719");
   DesktopMode.Ok(SHParseDisplayName(path,IntPtr.Zero,out pidl,0,IntPtr.Zero));
   DesktopMode.Ok(SHBindToParent(pidl,ref sf,out parent,out child));
   if(background){
    IntPtr folder;
    DesktopMode.Ok(DesktopMode.Fn<Bind>(parent,5)(parent,child,IntPtr.Zero,ref sf,out folder));
    try{DesktopMode.Ok(DesktopMode.Fn<ViewObject>(folder,8)(folder,owner,ref ctx,out cm));}
    finally{if(folder!=IntPtr.Zero)Marshal.Release(folder);}
   }else DesktopMode.Ok(DesktopMode.Fn<GetUI>(parent,10)(parent,owner,1,ref child,ref ctx,IntPtr.Zero,out cm));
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

// Opt-in by clicking a named group. Never submit a save, type keys, or touch the clipboard.
// Recognise only a foreground Explorer Save As dialog with a verified filename edit.
sealed class SaveTargets:Form {
 [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr h);
 [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll")]static extern IntPtr GetDlgItem(IntPtr h,int id);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr h,IntPtr after,string cls,string title);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr h,StringBuilder value,int count);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr h,StringBuilder value,int count);
 [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="SendMessageTimeoutW")]static extern IntPtr ReadText(IntPtr h,int msg,IntPtr count,StringBuilder buf,uint flags,uint timeout,out IntPtr result);
 [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="SendMessageTimeoutW")]static extern IntPtr SetText(IntPtr h,int msg,IntPtr arg,string text,uint flags,uint timeout,out IntPtr result);
 [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Box box);
 [StructLayout(LayoutKind.Sequential)]struct Box{public int X,Y,Right,Bottom;}
 static readonly Func<IntPtr> ActiveDialog=GetForegroundWindow;
 static SaveTargets bar;
 static IntPtr dismissed;
 readonly IntPtr dialog,editor;
 sealed class Hint:Label {
  protected override void OnPaint(PaintEventArgs e){
   TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,ForeColor,TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
  }
 }
 readonly Label caption=new Hint();
 const string instruction="选择一个分类，再点窗口中的「保存」";
 string selectedDirectory;
 int check;
 void VerifySelection(){
  if(selectedDirectory==null||++check%4!=0)return;
  var path=Read(editor,1024);
  if(path!=null&&path.StartsWith(selectedDirectory+"\\",StringComparison.OrdinalIgnoreCase))return;
  selectedDirectory=null;
  caption.ForeColor=ShelfTheme.Muted;caption.Text=instruction;tips.SetToolTip(caption,null);
  foreach(var b in buttons){b.Selected=false;b.Invalidate();}
 }
 readonly SaveChoice[] buttons=new SaveChoice[6];
 int U(int px){return (int)Math.Round(px*Math.Max(1f,Font.Height/17f));}
 readonly ToolTip tips=new ToolTip();

 bool applying;
 [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="SendMessageTimeoutW")]static extern IntPtr SelectText(IntPtr h,int msg,IntPtr start,IntPtr end,uint flags,uint timeout,out IntPtr result);
 static string documents=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
 static string CaptionOf(IntPtr h){
  var buf=new StringBuilder(128);GetWindowText(h,buf,buf.Capacity);return buf.ToString();
 }
 static bool ClassIs(IntPtr h,string cls){
  var buf=new StringBuilder(72);return GetClassName(h,buf,buf.Capacity)>0&&buf.ToString()==cls;
 }
 static string Read(IntPtr h,int max){
  var buf=new StringBuilder(max);IntPtr length;
  if(ReadText(h,13,(IntPtr)max,buf,0x23,160,out length)==IntPtr.Zero||length.ToInt64()>=max-1)return null;
  return buf.ToString();
 }
 static IntPtr EditorFor(IntPtr h){
  if(h==IntPtr.Zero||!IsWindowVisible(h)||IsIconic(h)||!IsWindowEnabled(h)||!ClassIs(h,"#32770"))return IntPtr.Zero;
  string name=CaptionOf(h).Trim().TrimEnd('.','…').Trim();
  if(!new[]{"另存为","保存为","图片另存为","文件另存为","保存图片","保存文件","保存图像","Save As","Save Image As","Save File As","Save"}.Contains(name,StringComparer.OrdinalIgnoreCase))return IntPtr.Zero;
  IntPtr ok=GetDlgItem(h,1);
  if(ok==IntPtr.Zero||!ClassIs(ok,"Button"))return IntPtr.Zero;
  var label=(Read(ok,64)??"").Replace("&","").Trim();
  if(!label.StartsWith("保存")&&!label.Equals("Save",StringComparison.OrdinalIgnoreCase))return IntPtr.Zero;
  IntPtr view=FindWindowEx(h,IntPtr.Zero,"DUIViewWndClassName",null);
  if(view==IntPtr.Zero)return IntPtr.Zero;
  IntPtr host=FindWindowEx(view,IntPtr.Zero,"DirectUIHWND",null);
  if(host==IntPtr.Zero)return IntPtr.Zero;
  for(IntPtr sink=FindWindowEx(host,IntPtr.Zero,"FloatNotifySink",null);sink!=IntPtr.Zero;sink=FindWindowEx(host,sink,"FloatNotifySink",null)){
   IntPtr combo=FindWindowEx(sink,IntPtr.Zero,"ComboBox",null);
   if(combo==IntPtr.Zero)continue;
   var edit=GetDlgItem(combo,1001);
   if(edit!=IntPtr.Zero&&ClassIs(edit,"Edit")&&IsWindowVisible(edit)&&IsWindowEnabled(edit))return edit;
  }
  return IntPtr.Zero;
 }
 public static string EnsureDirectory(int index){
  if(index<0||index>=6||Shelf.Groups.Count!=6)throw new ArgumentException("分类尚未就绪。");
  string bound=DocumentPins.ReadDestination(index);
  if(bound!=null){
   if(!Directory.Exists(bound)||(File.GetAttributes(bound)&FileAttributes.ReparsePoint)!=0)
    throw new IOException("保存目录不可用，请右键分类框更换保存目录。");
   return bound;
  }
  if(String.IsNullOrEmpty(documents)||!Directory.Exists(documents)||documents.StartsWith(@"\\")||
     new DriveInfo(Path.GetPathRoot(documents)).DriveType!=DriveType.Fixed)throw new IOException("请右键分类框选择本地保存目录。");
  string root=Path.Combine(documents,"桌面分类框");
  var safe=new string(Shelf.Groups[index].Name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'＿':c).ToArray()).Trim().TrimEnd('.',' ');
  if(safe.Length==0)safe="分类 "+(index+1);
  if(System.Text.RegularExpressions.Regex.IsMatch(safe,@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³])(\.|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))safe="分类 "+safe;
  if((Directory.CreateDirectory(root).Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("请选择本地普通保存目录。");
  // Do not adopt or expose an unrelated existing folder with the same name.
  for(int i=1;i<=100;i++){
   string title=i==1?safe:safe+" ("+i+")";
   var dest=Path.Combine(root,title);
   if(File.Exists(dest)||Directory.Exists(dest))continue;
   NewFolderDialog.CreateOne(root,title);
   DocumentPins.SaveDirectory(index,dest);
   Shelf.RefreshView();LinkedFiles.Poll();
   return dest;
  }
  throw new IOException("重名目录过多，请手动选择保存目录。");
 }
 static string Leaf(string value){
  if(value==null||value.Length>=1023||value.IndexOfAny(new[]{'\r','\n','"','*','?','|','<','>'})>=0)
   throw new IOException("请先在文件名栏输入一个有效的文件名。");
  var name=Path.GetFileName(value);
  if(name=="."||name==".."||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)throw new IOException("请先检查文件名。");
  return name;
 }
 static string Target(string dir,string file){
  string dest=Path.Combine(dir,file);
  if(file.Length==0)dest=dir.TrimEnd('\\')+"\\";
  if(dest.Length>=255)throw new IOException("目标路径过长，请缩短文件名后重试。");
  return dest;
 }
 void Choose(int index){
  if(applying)return;
  applying=true;
  try{
   if(dialog!=ActiveDialog()||EditorFor(dialog)!=editor)return;
   var old=Read(editor,1024);
   var leaf=Leaf(old);
   var dir=EnsureDirectory(index);
   var path=Target(dir,leaf);
   if(ActiveDialog()!=dialog||EditorFor(dialog)!=editor||old!=Read(editor,1024))return;
   IntPtr result;
   if(SelectText(editor,0xb1,IntPtr.Zero,new IntPtr(-1),0x23,200,out result)==IntPtr.Zero||
      SetText(editor,0xc2,new IntPtr(1),path,0x23,320,out result)==IntPtr.Zero||Read(editor,1024)!=path)
    throw new IOException("无法填入路径，请右键分类框复制保存路径。");

   selectedDirectory=dir;
   string shown=dir.Length>37?@"…\"+Path.GetFileName(Path.GetDirectoryName(dir))+"\\"+Path.GetFileName(dir):dir;
   caption.ForeColor=ShelfTheme.Text;
   caption.Text=(leaf.Length==0?"补全文件名后保存":"点「保存」确认")+"   ·   "+shown;
   tips.SetToolTip(caption,dir);
   for(int i=0;i<6;i++){buttons[i].Selected=i==index;buttons[i].Invalidate();}
  }catch(Exception ex){
   caption.ForeColor=Color.LightSalmon;caption.Text=ex.Message;
  }finally{applying=false;}
 }
 protected override bool ShowWithoutActivation{get{return true;}}
 protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x08000080;return p;}}
 protected override void WndProc(ref Message m){
  if(m.Msg==0x21){m.Result=(IntPtr)3;return;}
  base.WndProc(ref m);
 }
 protected override void Dispose(bool disposing){if(disposing)tips.Dispose();base.Dispose(disposing);}
 SaveTargets(IntPtr owner,IntPtr edit){
  dialog=owner;editor=edit;
  Text="DesktopShelf.SaveTargets";FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;
  StartPosition=FormStartPosition.Manual;TopMost=true;AutoScaleMode=AutoScaleMode.None;
  BackColor=ShelfTheme.Surface;Font=Shelf.small;DoubleBuffered=true;
  caption.Text=instruction;
  caption.UseMnemonic=false;caption.AutoEllipsis=true;caption.ForeColor=ShelfTheme.Muted;
  caption.TextAlign=ContentAlignment.MiddleLeft;Controls.Add(caption);
  for(int i=0;i<6;i++){
   int k=i;var group=Shelf.Groups[i];
   var b=buttons[i]=MakeButton(group.Name,group.Accent);
   b.Click+=delegate{Choose(k);};
   tips.SetToolTip(b,group.Name+"  ·  "+(LinkedFiles.Source(k+6)??"首次使用时在文档中创建独立目录"));
  }
  var close=MakeButton("×",Color.LightGray);
  close.CloseButton=true;close.AccessibleName="本次隐藏保存栏";close.Name="dismiss";close.BackColor=BackColor;
  close.Click+=delegate{dismissed=dialog;Hide();};
  tips.SetToolTip(close,"本次不显示");
 }
 SaveChoice MakeButton(string name,Color color){
  var b=new SaveChoice{Text=name,AccessibleName=name,Accent=color,UseMnemonic=false};
  Controls.Add(b);return b;
 }
 protected override void OnPaint(PaintEventArgs e){
  var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
  ShelfTheme.Tile(g,new RectangleF(0,0,Width-1,Height-1),ShelfTheme.Surface,ShelfTheme.Border,12);
  using(var p=new Pen(ShelfTheme.Text,1.5f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round}){
   int x=16,y=U(21)-8;
   g.TranslateTransform(x,y);
   g.DrawLines(p,new[]{new Point(1,6),new Point(1,1),new Point(7,1),new Point(9,4),new Point(17,4),new Point(17,15),new Point(1,15),new Point(1,13)});
   g.DrawLine(p,0,10,10,10);g.DrawLines(p,new[]{new Point(7,7),new Point(10,10),new Point(7,13)});
   g.ResetTransform();
  }
  TextRenderer.DrawText(g,"存到分类框",ShelfTheme.Emphasis,new Rectangle(39,0,U(94),U(42)),ShelfTheme.Text,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
 }
 void Place(){
  Box frame;if(!GetWindowRect(dialog,out frame))return;
  var work=Screen.FromHandle(dialog).WorkingArea;
  int width=Math.Min(work.Width,Math.Max(U(380),Math.Min(U(760),frame.Right-frame.X-16)));
  int cols=width<U(624)?3:6;
  int height=U(cols==3?132:90);
  int left=Math.Max(work.Left,Math.Min(work.Right-width,(frame.X+frame.Right-width)/2));
  int top=frame.Bottom+2;
  if(top+height>work.Bottom)top=frame.Y-height-2;
  if(top<work.Top)top=Math.Max(work.Top,Math.Min(work.Bottom-height,frame.Y+93));
  var target=new Rectangle(left,top,width,height);
  if(Bounds!=target){
   if(Size!=target.Size)using(var path=PanelWindow.Round(new RectangleF(0,0,width,height),12))Region=new Region(path);
   Bounds=target;
   int x=39+U(90);
   caption.SetBounds(x,0,width-x-U(42),U(42));Controls["dismiss"].SetBounds(width-U(37),U(7),U(28),U(28));
   int stride=(width-16)/cols;
   for(int i=0;i<6;i++)buttons[i].SetBounds(10+(i%cols)*stride,U(42+(i/cols)*42),stride-5,U(37));
   Invalidate();
  }
  if(!Visible)Show();
 }
 public static void Dismiss(){if(bar!=null){bar.Dispose();bar=null;}}
 public static void Tick(){
  if(bar!=null&&bar.applying)return;
  try{
   var h=ActiveDialog();
   if(dismissed!=IntPtr.Zero&&!IsWindowVisible(dismissed))dismissed=IntPtr.Zero;
   if(h==IntPtr.Zero||h==dismissed||Shelf.ShowingIcons||Shelf.Groups.Count!=6){Dismiss();return;}
   if(bar!=null&&bar.dialog==h&&IsWindowVisible(h)&&IsWindowVisible(bar.editor)&&IsWindowEnabled(h)&&!IsIconic(h)){bar.VerifySelection();bar.Place();return;}
   Dismiss();
   var edit=EditorFor(h);if(edit==IntPtr.Zero)return;
   bar=new SaveTargets(h,edit);bar.Place();
  }catch{Dismiss();}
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
  a.BackColor=ShelfTheme.Surface;a.Opacity=.97;
  using(var path=new GraphicsPath()){
   path.AddArc(0,0,28,28,180,90);path.AddArc(356,0,28,28,270,90);
   path.AddArc(356,26,28,28,0,90);path.AddArc(0,26,28,28,90,90);path.CloseFigure();a.Region=new Region(path);
  }
  var caption=new Label{Text=text,UseMnemonic=false,Font=Shelf.small,ForeColor=Color.White,TextAlign=ContentAlignment.MiddleLeft};
  caption.SetBounds(19,0,invoke==null?350:274,54);a.Controls.Add(caption);
  if(invoke!=null){
   var button=new ShelfButton{Text=action,Cursor=Cursors.Hand,TabStop=false,FlatStyle=FlatStyle.Flat,Font=Shelf.small,TextAlign=ContentAlignment.MiddleCenter,BackColor=Color.FromArgb(60,70,75),ForeColor=ShelfTheme.Text};
   button.FlatAppearance.BorderSize=0;button.SetBounds(298,11,70,32);button.Click+=delegate{Dismiss();Shelf.Guard(invoke);};a.Controls.Add(button);
  }
  if(duration>0){a.expiry.Interval=duration;a.expiry.Tick+=delegate{if(active==a)Dismiss();};a.expiry.Start();}
  a.Show();a.Update();
 }
}

