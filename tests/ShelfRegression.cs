// Run beside DesktopShelf.exe in an isolated build folder. Do not start the desktop shell.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Forms;
class ShelfRegression {
 static readonly Assembly App=Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"DesktopShelf.exe"));
 static readonly Type Shelf=App.GetType("Shelf"), Panel=App.GetType("PanelWindow"), Pins=App.GetType("DocumentPins"), Cleanup=App.GetType("Cleanup");
 const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
 static object Call(object obj,string name,params object[] args){
  return (obj as Type??obj.GetType()).GetMethod(name,Flags).Invoke(obj is Type?null:obj,args);
 }
 static object Get(object obj,string key){return (obj as Type??obj.GetType()).GetField(key,Flags).GetValue(obj is Type?null:obj);}
 static void Set(object obj,string key,object val){(obj as Type??obj.GetType()).GetField(key,Flags).SetValue(obj is Type?null:obj,val);}
 static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
 static bool Refused(Action action){
  try{action();return false;}catch(TargetInvocationException ex){return ex.InnerException is IOException||ex.InnerException is ArgumentException;}
 }
 static object[] Entries(int i){return ((IEnumerable)Get(((IList)Get(Shelf,"Groups"))[i],"Items")).Cast<object>().ToArray();}
 static string[] Paths(int i){return Entries(i).Select(e=>(string)Get(e,"Full")).ToArray();}
 static void Reload(){Call(Shelf,"Load",true);}
 static void Pin(int group,params string[] paths){Call(Pins,"Add",group,paths);Reload();}
 static void Wait(object browser){
  var end=DateTime.Now.AddSeconds(5);
  while((bool)Get(browser,"loading")&&DateTime.Now<end){Application.DoEvents();System.Threading.Thread.Sleep(10);}
  if((bool)Get(browser,"loading"))throw new TimeoutException();
 }
 static object Card(int i){return Activator.CreateInstance(Panel,new object[]{i});}
 [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
 static extern uint DragQueryFile(IntPtr drop,uint i,StringBuilder name,uint capacity);
 [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref STGMEDIUM storage);
 // Local drop receiver. Read CF_HDROP through the same OLE interface a native chat client sees.
 sealed class Receiver:Control {
  public string[] Files;
  public void Deliver(DataObject data,DragDropEffects effects){
   var args=new DragEventArgs(data,0,0,0,effects,DragDropEffects.None);
   OnDragEnter(args);
   if(args.Effect==DragDropEffects.Copy)OnDragDrop(args);
  }
  protected override void OnDragEnter(DragEventArgs e){
   if(e.Data.GetDataPresent(DataFormats.FileDrop)&&(e.AllowedEffect&DragDropEffects.Copy)!=0)e.Effect=DragDropEffects.Copy;
  }
  protected override void OnDragDrop(DragEventArgs e){
   var obj=(System.Runtime.InteropServices.ComTypes.IDataObject)e.Data;
   var fmt=new FORMATETC{cfFormat=15,dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=TYMED.TYMED_HGLOBAL};
   STGMEDIUM storage;
   obj.GetData(ref fmt,out storage);
   try{
    var count=DragQueryFile(storage.unionmember,uint.MaxValue,null,0);
    Files=new string[count];
    for(uint i=0;i<count;i++){
     var name=new StringBuilder(4096);DragQueryFile(storage.unionmember,i,name,4096);
     Files[i]=name.ToString();
    }
   }finally{ReleaseStgMedium(ref storage);}
  }
 }
 static DataObject Drag(object[] entries,bool browser,out string key){
  var batch=Array.CreateInstance(App.GetType("Entry"),entries.Length);
  for(int i=0;i<entries.Length;i++)batch.SetValue(entries[i],i);
  var args=new object[]{batch,browser,null};
  var data=(DataObject)Call(Panel,"DragData",args);
  key=(string)args[2];return data;
 }
 static void Exercise(string root){
  string desk=Directory.CreateDirectory(Path.Combine(root,"Desktop")).FullName;
  string shared=Directory.CreateDirectory(Path.Combine(root,"Public")).FullName;
  string other=Directory.CreateDirectory(Path.Combine(root,"Elsewhere")).FullName;
  string store=Path.Combine(root,"pins.txt"),config=Path.Combine(root,"groups.txt");
  File.WriteAllLines(config,new[]{"[A]","[B]","[C]","[D]","[E]"});
  Set(Shelf,"Desk",desk);Set(Shelf,"Shared",shared);Set(Panel,"baseFolder",desk);
  Set(Shelf,"config",config);Set(Pins,"Storage",store);Set(Cleanup,"Storage",Path.Combine(root,"removed.txt"));
  Check((string)Get(Shelf,"Desk")==desk&&(string)Get(Pins,"Storage")==store,"isolated settings and desktop");
  string src=Path.Combine(desk,"a.docx"), moved=Path.Combine(other,"a.docx");
  File.WriteAllText(src,"original");Reload();Pin(1,src);Call(Pins,"NameDocument",src,"Alias");
  File.Move(src,moved);File.WriteAllText(src,"different");Reload();
  Check(Call(Pins,"Resolve",src)==null&&(bool)Get(Entries(1)[0],"Broken"),"same path reuse refused even without intermediate refresh");
  Check(Refused(()=>Call(App.GetType("OriginalDocument"),"Check",src)),"replacement cannot be recycled or renamed from stale pin");
  Check(Refused(()=>Pin(2,src)),"moving stale pin cannot adopt different file");
  Call(Pins,"Relink",src,moved);Reload();
  Check((string)Call(Pins,"Resolve",moved)==moved&&File.ReadAllText(src)=="different","explicit relink does not change either file");
  Call(Cleanup,"Save",(object)new[]{moved});Reload();
  Check(Paths(1).Length==0&&File.ReadAllText(moved)=="original","remove keeps file intact");
  var renamed=Path.Combine(other,"renamed.docx");File.Move(moved,renamed);Reload();Pin(2,renamed);
  Check(Paths(2).SequenceEqual(new[]{renamed})&&((IList)Get(Cleanup,"Removed")).Count==0,"renamed hidden document re-added");
  Check((string)Get(Entries(2)[0],"Label")=="Alias","alias preserved after re-add");
  string key;
  using(var receiver=new Receiver()){
   var data=Drag(Entries(2),false,out key);
   var effects=(DragDropEffects)Call(Panel,"Effects",data);
   receiver.Deliver(data,effects);
   Check(ShellPaths(data).SequenceEqual(receiver.Files),"Explorer PIDLs and HDROP agree for one file");
   Check(receiver.Files.SequenceEqual(new[]{renamed})&&File.ReadAllText(renamed)=="original","receiver reads document path through CF_HDROP");
   Check((effects&DragDropEffects.Move)==0&&data.GetDataPresent("DesktopShelf.RecycleDocument.v2"),"no move offered, protected bin marker present");
   Check(!(bool)Call(Panel,"ConfirmBin",DragDropEffects.Copy,key,false)&&!(bool)Call(Panel,"ConfirmBin",DragDropEffects.Link,key,false)&&
     !(bool)Call(Panel,"ConfirmBin",DragDropEffects.None,key,true)&&(bool)Call(Panel,"ConfirmBin",DragDropEffects.Link,key,true),"only dock acknowledgement can request recycle confirmation");
  }
  var files="png jpg psd ai mov mp4 zip prproj aep pdf xlsx txt".Split(' ').Select(x=>Path.Combine(other,"sample."+x)).ToArray();
  foreach(var f in files)File.WriteAllText(f,f);
  Pin(3,files);Check(Paths(3).SequenceEqual(files),"mixed assets and docs pinned in order");
  Check(!(bool)Call(Pins,"Accepts",Path.Combine(other,"bad.exe"))&&!(bool)Call(Pins,"Accepts",Path.Combine(other,"~$temp.docx")),"executable and lock files excluded");
  using(var receiver=new Receiver()){
   var data=Drag(Entries(3),false,out key);
   receiver.Deliver(data,(DragDropEffects)Call(Panel,"Effects",data));
   Check(ShellPaths(data).SequenceEqual(receiver.Files),"Explorer PIDLs and HDROP agree for multiple files");
   Check(receiver.Files.SequenceEqual(files)&&key==""&&!data.GetDataPresent("DesktopShelf.RecycleDocument.v2"),"multi-file export, no recycle signal");
  }
  var card=Card(3);
  using(var menu=(ContextMenuStrip)Call(card,"BuildMenu",0))
   Check(!menu.Items.Cast<ToolStripItem>().Any(x=>x.Text.StartsWith("删除原文件")),"assets are reference only");
  Call(Pins,"Arrange",3,new[]{files[0]},files[2],true);Reload();
  Check(Paths(3)[2]==files[0],"forward same-card drop index");
  Call(Pins,"Arrange",3,new[]{files[0]},files[1],true);Reload();
  Check(Paths(3).SequenceEqual(files),"reverse same-card drop index");
  Call(card,"KeyAction",Keys.Control|Keys.A);Call(card,"Flip",1);
  Check(((HashSet<string>)Get(card,"selection")).Count==12,"selection retained across pages");
  using(var menu=(ContextMenuStrip)Call(card,"BuildMenu",0)){
   var picker=menu.Items.OfType<ToolStripMenuItem>().First(x=>x.Text.StartsWith("移动到其他分类"));
   Check(picker.Text.Contains("12"),"batch menu includes off-page selection");
  }
  Call(Pins,"Arrange",4,files,null,true);Reload();
  Check(Paths(4).SequenceEqual(files)&&Paths(3).Length==0&&files.All(x=>File.ReadAllText(x)==x),"batch moves only references");
  var next=Card(4);Set(next,"press",new Point(5,54));Call(next,"UpdateSelection",new Point(147,112));
  Check(((HashSet<string>)Get(next,"selection")).Count==2,"marquee selects intersecting cells");
  string dir=Directory.CreateDirectory(Path.Combine(desk,"Project.v2")).FullName;
  Reload();Pin(4,dir);
  Check(Paths(4)[0]==dir&&!Paths(0).Contains(dir)&&(bool)Get(Entries(4)[0],"Folder"),"pin folder once across groups");
  var newDir=dir+"B";Directory.Move(dir,newDir);Reload();
  Check(Paths(4)[0]==newDir&&Directory.Exists(newDir),"folder follows external rename");
  var top=Card(0);
  Check((int)Call(top,"Hit",new Point(80,210))==40&&(int)Call(top,"Hit",new Point(125,210))==41&&(int)Call(top,"Hit",new Point(198,210))==42,"desktop and loose file controls");
  string loose=Path.Combine(desk,"样品 图片.jpg");File.WriteAllText(loose,"photo");Pin(5,src);
  var browser=Activator.CreateInstance(Panel,new object[]{6,IntPtr.Zero,new Rectangle(-22000,-22000,542,756),1f});Set(browser,"Loose",true);
  try{
   Check((int)Call(browser,"Hit",new Point(241,28))==44,"folder search button");
   Call(browser,"Navigate",desk,false,null);Wait(browser);
   var data=(IList)Get(browser,"contents");
   Check(data.Count==1&&(string)Get(data[0],"Full")==loose,"unclassified excludes folders and pins");
   using(var receiver=new Receiver()){
    var dataObject=Drag(new object[]{data[0]},true,out key);
    receiver.Deliver(dataObject,(DragDropEffects)Call(Panel,"Effects",dataObject));
    Check(receiver.Files.Single()==loose&&key=="","folder view exports a photo");
   }
   Call(browser,"Up");Wait(browser);
   Check(((IList)Get(browser,"contents")).Count==3,"back shows all desktop items");
  }finally{Call(browser,"ClosePanel");}
  var txt=(string)Call(App.GetType("NewFolderDialog"),"CreateItem",newDir,"Text",".txt");
  Check(File.ReadAllBytes(txt).Length==0,"empty text file created");
  Func<string,bool> cancel=p=>false,yes=p=>true;
  var dest=Path.Combine(newDir,Path.GetFileName(loose));
  Call(Panel,"CopyFiles",newDir,new[]{loose},cancel);
  Check(!File.Exists(dest),"cancel copy writes nothing");
  Call(Panel,"CopyFiles",newDir,new[]{loose},yes);
  Check(File.ReadAllText(dest)=="photo"&&File.ReadAllText(loose)=="photo","copy keeps original");
  File.WriteAllText(dest,"keep");
  Check(Refused(()=>Call(Panel,"CopyFiles",newDir,new[]{files[1],loose},yes))&&File.ReadAllText(dest)=="keep"&&!File.Exists(Path.Combine(newDir,"sample.jpg")),"collision rejects entire batch before copying");
  Check(Refused(()=>Call(Panel,"CopyFiles",newDir,new[]{dir},yes)),"unsupported sources refused");
  var links=App.GetType("LinkedFiles");
  Check(Path.IsPathRooted((string)Call(links,"Downloads")),"Windows Downloads known folder resolves");
  string incoming=Directory.CreateDirectory(Path.Combine(root,"incoming")).FullName;
  string oldFile=Path.Combine(incoming,"old.pdf");File.WriteAllText(oldFile,"old");
  File.SetCreationTimeUtc(oldFile,DateTime.UtcNow.AddDays(-1));
  Check((int)Call(Card(3),"Hit",new Point(154,175))==43,"empty group has new downloads shortcut");
  Call(Pins,"Associate",3,incoming,true);Reload();
  Check((bool)Call(links,"NewOnly",3),"new-only preference persisted");
  Check(Refused(()=>Call(Pins,"Associate",4,incoming,true)),"duplicate folder association refused");
  System.Threading.Thread.Sleep(50);
  string tmp=Path.Combine(incoming,"new.pdf.crdownload");
  string received=Path.Combine(incoming,"new.pdf");
  string any=Path.Combine(incoming,"asset.custom");
  File.WriteAllText(tmp,"data");File.WriteAllText(any,"other");
  File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(incoming,"nested")).FullName,"private.pdf"),"nested");
  Action poll=delegate{
   Call(links,"Poll");var end=DateTime.Now.AddSeconds(4);
   while((bool)Get(links,"busy")&&DateTime.Now<end){Application.DoEvents();System.Threading.Thread.Sleep(10);}
   if((bool)Get(links,"busy"))throw new TimeoutException();
  };
  poll();
  Check(Paths(3).SequenceEqual(new[]{any}),"old files, partial downloads and subfolders excluded");
  File.Move(tmp,received);poll();
  Check(Paths(3).Contains(received)&&Paths(3).Length==2,"completed PDF appears automatically");
  Check(!File.ReadAllText(store).Contains(received),"unfixed paths not written to settings");
  Pin(5,received);poll();
  Check(!Paths(3).Contains(received)&&Paths(5).Contains(received),"manual pin suppresses duplicate live entry");
  Call(Pins,"Associate",3,null,false);Reload();
  Check(Paths(3).Length==0&&File.ReadAllText(received)=="data"&&File.ReadAllText(any)=="other","unlink leaves actual downloads and pins intact");
  Call(Pins,"Associate",3,incoming,false);Reload();poll();
  Check(Paths(3).SequenceEqual(new[]{oldFile}),"explicit existing-file option includes prior documents");
  Call(Pins,"Associate",3,null,false);Reload();
  Check((int)Call(top,"Hit",new Point(261,210))==45&&(int)Call(top,"Hit",new Point(335,210))==46,"history and native icon buttons");
  using(var menu=(ContextMenuStrip)Call(top,"BuildMenu",-1)){
   var labels=menu.Items.Cast<ToolStripItem>().Select(x=>x.Text).ToArray();
   Check(labels.Any(x=>x.Contains("原生图标"))&&labels.Any(x=>x.Contains("桌面目录菜单"))&&labels.Any(x=>x.Contains("PPT")),"native and new file menus");
   Check(SystemInformation.HighContrast||menu.BackColor.GetBrightness()<.4f,"theme respects high contrast");
  }
  string inbound=Directory.CreateDirectory(Path.Combine(root,"另存为")).FullName;
  var fromChat=Path.Combine(inbound,"会议 记录.pdf");
  var fromKnock=Path.Combine(inbound,"Knock 表格.xlsx");
  File.WriteAllText(fromChat,"original");File.SetCreationTimeUtc(fromChat,DateTime.UtcNow.AddDays(-2));
  Call(Pins,"Associate",3,incoming,false);Call(Pins,"SaveDirectory",3,inbound);Reload();poll();
  Check(Paths(3).Contains(oldFile)&&Paths(3).Contains(fromChat),"chat save and browser download coexist, preserved creation time");
  File.WriteAllText(fromKnock+".tmp","copy");poll();
  Check(!Paths(3).Contains(fromKnock+".tmp"),"incomplete chat download hidden");
  File.Move(fromKnock+".tmp",fromKnock);poll();
  Check(Paths(3).Contains(fromKnock),"finished Knock-style save appears after rename");
  Check(Refused(()=>Call(Pins,"SaveDirectory",1,inbound))&&Refused(()=>Call(Pins,"SaveDirectory",3,incoming)),"save folder association conflicts blocked");
  Check((string)Call(links,"Source",9)==inbound,"save directory survives reload");
  Call(Pins,"SaveDirectory",3,null);Reload();poll();
  Check(Paths(3).Contains(oldFile)&&!Paths(3).Contains(fromChat)&&File.ReadAllText(fromChat)=="original","removing chat source keeps downloads and originals");
  Call(Pins,"Associate",3,null,false);Reload();
  // Loading third-party Explorer extensions is opt-in; run this separately from deterministic tests.
  if(Environment.GetEnvironmentVariable("SHELF_TEST_SHELL")=="1"){
   var shell=App.GetType("ShellActions");
  Check((int)Call(shell,"Background",incoming,IntPtr.Zero,Point.Empty,true)>0,"Explorer background context commands available");
  var isolated=(bool)Call(shell,"NeedsExplorer",txt);
  int items=(int)Call(shell,"Show",txt,IntPtr.Zero,Point.Empty,true);
  Check(isolated?items==0:items>0,isolated?"incompatible file extension routed to Explorer":"Explorer file context commands available");
  }
  var create=App.GetType("NewFolderDialog");
  string slides=(string)Call(create,"CreateItem",newDir,"计划.PPTX",".pptx");
  Check(Path.GetFileName(slides)=="计划.pptx"&&File.ReadAllBytes(slides).Take(2).SequenceEqual(new byte[]{80,75}),"create real PPTX with a single extension");
  Check(Refused(()=>Call(create,"CreateItem",newDir,"计划",".pptx"))&&Refused(()=>Call(create,"CreateItem",newDir,"../越界",".pptx")),"PPTX collision and invalid names refused");
  Check(File.ReadAllBytes(slides).SequenceEqual(ReadTemplate()),"PPTX equals embedded template");
  var find=App.GetType("FileFinder");var recent=App.GetType("Recent");
  Func<string,string,bool,IList> search=(path,q,deep)=>(IList)Get(Call(find,"FindPaths",path,q,deep,System.Threading.CancellationToken.None),"Rows");
  Check(search(incoming,".PDF",true).Count==3&&search(incoming,".pdf",false).Count==2,"recursive and shallow search");
  Check(search(incoming,"  ",true).Count==0&&search(incoming,"*?",true).Count==0,"blank and literal queries");
  Check(search(incoming,"nest",true).Count==1&&search(incoming,"private",true).Count==1,"folder and nested file match");
  Check(search(newDir,"计划",true).Count==1,"Unicode filename match");
  File.SetAttributes(any,FileAttributes.Hidden);
  Check(search(incoming,"asset",true).Count==0,"skip hidden matches");File.SetAttributes(any,FileAttributes.Normal);
  Check((int)Get(Call(find,"FindPaths",Path.Combine(root,"gone"),"x",true,System.Threading.CancellationToken.None),"Skipped")==1,"missing directory handled");
  bool cancelled=false;
  try{Call(find,"FindPaths",incoming,".pdf",true,new System.Threading.CancellationToken(true));}
  catch(TargetInvocationException ex){cancelled=ex.InnerException is OperationCanceledException;}
  Check(cancelled,"cancel pending scan");
  var wide=Directory.CreateDirectory(Path.Combine(root,"many")).FullName;
  for(int i=0;i<501;i++)File.WriteAllText(Path.Combine(wide,"limit"+i+".txt"),"");
  var limited=Call(find,"FindPaths",wide,"limit",true,System.Threading.CancellationToken.None);
  Check(((IList)Get(limited,"Rows")).Count==500&&(bool)Get(limited,"Limited"),"large result cap signaled");
  Call(recent,"Clear");Call(recent,"Record",received,false);Call(recent,"Record",incoming,true);Call(recent,"Record",received,false);Call(recent,"Record",any,false);
  Check(((string[])Call(recent,"ListPaths")).SequenceEqual(new[]{received,incoming}),"history is ordered, deduplicated and skips unsupported types");
  Check(search(null,"",false).Count==2&&search(null,"pdf",false).Count==1,"filter recent files and folders");
  File.Move(received,tmp);
  Check(search(null,"",false).Count==1,"skip stale history paths");
  File.WriteAllText(received,"unrelated");
  Check(search(null,"",false).Count==1,"history refuses replaced files");
  File.Delete(received);File.Move(tmp,received);
  for(int i=0;i<50;i++)Call(recent,"Record",Path.Combine(wide,"limit"+i+".txt"),false);
  Check(((string[])Call(recent,"ListPaths")).Length==40,"history limit");
  Call(recent,"Clear");Check(search(null,"",false).Count==0&&File.Exists(received),"clearing history preserves files");
  using(var form=(Form)Activator.CreateInstance(find,Flags,null,new object[]{incoming},null)){
   form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-22000,-22000);form.ShowInTaskbar=false;
   var input=(TextBox)Get(form,"input");var list=(ListBox)Get(form,"list");
   form.Show();input.Text="pdf";Call(form,"BeginSearch");input.Text="pri";input.Text="private";
   var until=DateTime.Now.AddSeconds(5);
   while(list.Items.Count!=1&&DateTime.Now<until){Application.DoEvents();System.Threading.Thread.Sleep(10);}
   Check(list.Items.Count==1&&list.Items[0].ToString()=="private.pdf","debounce ignores stale results");
   var chosen=(string)Get(list.Items[0],"Path");
   File.Move(chosen,chosen+".moved");File.WriteAllText(chosen,"replacement");
   Call(form,"Choose",false);
   Check(list.Items.Count==0&&form.Visible,"never open a replaced search hit");
   form.Close();
  }
  for(int i=0;i<6;i++)using(var bmp=(Bitmap)Call(Card(i),"Render"))Check(bmp.Width==388&&bmp.Height==238,"render panel "+i);
 }
 [DllImport("kernel32.dll")]static extern IntPtr GlobalLock(IntPtr handle);
 [DllImport("kernel32.dll")]static extern bool GlobalUnlock(IntPtr handle);
 [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern bool SHGetPathFromIDList(IntPtr id,StringBuilder name);
 static string[] ShellPaths(DataObject data){
  var obj=(System.Runtime.InteropServices.ComTypes.IDataObject)data;
  var fmt=new FORMATETC{cfFormat=unchecked((short)DataFormats.GetFormat("Shell IDList Array").Id),dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=TYMED.TYMED_HGLOBAL};
  STGMEDIUM storage;obj.GetData(ref fmt,out storage);
  var memory=GlobalLock(storage.unionmember);
  try{
   int count=Marshal.ReadInt32(memory);
   if(count<=0||count>256||Marshal.ReadInt16(memory,Marshal.ReadInt32(memory,4))!=0)throw new Exception("bad CIDA");
   return Enumerable.Range(0,count).Select(i=>{
    var name=new StringBuilder(1024);
    if(!SHGetPathFromIDList(IntPtr.Add(memory,Marshal.ReadInt32(memory,8+4*i)),name))throw new Exception("bad file");
    return name.ToString();
   }).ToArray();
  }finally{GlobalUnlock(storage.unionmember);ReleaseStgMedium(ref storage);}
 }
 static byte[] ReadTemplate(){
  using(var stream=App.GetManifestResourceStream("DesktopShelf.Blank.pptx"))
  using(var mem=new MemoryStream()){stream.CopyTo(mem);return mem.ToArray();}
 }
 [STAThread]static int Main(){
  var temp=Path.GetFullPath(Path.GetTempPath());
  var root=Directory.CreateDirectory(Path.Combine(temp,"ShelfRegression-"+Guid.NewGuid().ToString("N"))).FullName;
  try{Exercise(root);return 0;}
  catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
  finally{
   if(Path.GetFullPath(root).StartsWith(Path.Combine(temp,"ShelfRegression-"),StringComparison.OrdinalIgnoreCase))
    Directory.Delete(root,true);
  }
 }
}