using System;
using System.Text;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Windows.Forms;
using System.Collections.Generic;

// The bootstrap executable stays in place. Upgrade only the versioned program
// files. Never expand an untrusted archive into the working installation.
static class PortableUpdate {
 const string Download="https://github.com/ay3775719-hub/PixelPerch-DesktopShelf/releases/latest/download/PixelPerch-DesktopShelf-win-x64.zip";
 const string Marker="版本.txt";
 static readonly string[] Files={"DesktopShelf/DesktopShelf.exe","PixelPerch-check/portable/PixelPerch/pixelperch.exe","先读我.txt","桌面模式切换.cmd","恢复原桌面.cmd","LICENSE-PixelPerch.txt",Marker};
 static readonly string Home=AppDomain.CurrentDomain.BaseDirectory;
 static Version Parse(string v){
  var m=Regex.Match(v.Trim(),@"^v(\d+\.\d+\.\d+)-shelf\.(\d+)$");
  if(!m.Success)throw new InvalidDataException("未识别的发行版本。请使用完整的官方发布包。");
  return Version.Parse(m.Groups[1].Value+"."+m.Groups[2].Value);
 }
 static string Hash(byte[] data){
  using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();
 }
 static Dictionary<string,byte[]> ReadPackage(byte[] zip,string digest){
  if(!String.Equals(Hash(zip),digest,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("SHA-256 校验失败，已取消。");
  var result=new Dictionary<string,byte[]>();
  using(var stream=new MemoryStream(zip))
  using(var z=new ZipArchive(stream,ZipArchiveMode.Read)){
   foreach(var f in Files){
    var entry=z.GetEntry("PixelPerch-DesktopShelf/"+f);
    if(entry==null||entry.Length<=0||entry.Length>67108864)throw new InvalidDataException("发布包缺失或异常，请重新下载。");
    using(var input=entry.Open())using(var output=new MemoryStream()){
     input.CopyTo(output);
     if(output.Length!=entry.Length)throw new InvalidDataException("文件不完整。");
     result[f]=output.ToArray();
    }
   }
  }
  return result;
 }
 static void Closed(string dir){
  foreach(var file in Files.Take(2)){
   var target=Path.GetFullPath(Path.Combine(dir,file));
   if(!File.Exists(target))throw new IOException("请将检查更新.exe 放在原便携包根目录运行。");
   foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(file))){
    using(p){
     if(p.HasExited)continue;
     if(String.Equals(p.MainModule.FileName,target,StringComparison.OrdinalIgnoreCase))
      throw new IOException("请先点「原桌面」，等待玻璃桌面退出后再更新。");
    }
   }
  }
 }
 static string Install(string dir,Dictionary<string,byte[]> package){
  Closed(dir);
  string backup=Path.Combine(dir,"更新备份-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));
  Directory.CreateDirectory(backup);
  var changed=new List<string>();
  foreach(string f in Files){
   string old=Path.Combine(dir,f),save=Path.Combine(backup,f);
   for(string x=Path.GetDirectoryName(old);x!=null&&x.Length>=dir.TrimEnd('\\').Length;x=Path.GetDirectoryName(x))
    if((File.GetAttributes(x)&FileAttributes.ReparsePoint)!=0)throw new IOException("请在普通目录内更新。");
   if(!File.Exists(old))continue;
   if((File.GetAttributes(old)&FileAttributes.ReparsePoint)!=0)throw new IOException("请勿用链接替代程序文件。");
   Directory.CreateDirectory(Path.GetDirectoryName(save));File.Copy(old,save);
  }
  try{
   foreach(string f in Files){
    string old=Path.Combine(dir,f),temp=Path.Combine(backup,Guid.NewGuid().ToString("N")+".part");
    File.WriteAllBytes(temp,package[f]);
    if(File.Exists(old))File.Replace(temp,old,null);else File.Move(temp,old);
    changed.Add(f);
    if(Hash(File.ReadAllBytes(old))!=Hash(package[f]))throw new IOException("更新后文件校验失败。");
   }
  }catch(Exception e){
   bool ok=true;
   changed.Reverse();
   foreach(var f in changed)try{
    string saved=Path.Combine(backup,f),dest=Path.Combine(dir,f);
    if(File.Exists(saved))File.Copy(saved,dest,true);
    else File.Move(dest,Path.Combine(backup,Guid.NewGuid().ToString("N")+".new"));
   }catch{ok=false;}
   throw new IOException((ok?"已回退。":"回退未完成，请使用备份。")+"\r\n"+backup+"\r\n"+e.Message);
  }
  return backup;
 }
 static void Tell(bool cli,string text){
  if(cli)Console.WriteLine(text);else MessageBox.Show(text,"玻璃桌面 · 检查更新",MessageBoxButtons.OK,MessageBoxIcon.Information);
 }
 [STAThread]static int Main(string[] args){
  bool check=args.SequenceEqual(new[]{"--check"}),update=args.SequenceEqual(new[]{"--update"}),cli=check||update;
  try{
   if(!cli&&args.Length>0)return 2;
   string marker=Path.Combine(Home,Marker);
   string current=File.Exists(marker)?File.ReadAllText(marker).Trim():"v1.4.2-shelf.0";
   ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
   Dictionary<string,byte[]> package;
   using(var web=new WebClient()){
    web.Headers[HttpRequestHeader.UserAgent]="DesktopShelf-Update";
    string digest=Encoding.ASCII.GetString(web.DownloadData(Download+".sha256")).Trim().Split(' ')[0];
    package=ReadPackage(web.DownloadData(Download),digest);
   }
   var next=Encoding.UTF8.GetString(package[Marker]).Trim();
   if(Parse(next)<=Parse(current)){Tell(cli,"已是最新版本 "+current);return 0;}
   if(check){Tell(true,current+" -> "+next);return 0;}
   if(!update&&MessageBox.Show("更新到 "+next+"？\r\n请先切回原桌面。会备份旧程序并保留分类、文档入口与本机设置。","玻璃桌面 · 检查更新",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return 0;
   string backup=Install(Home,package);
   Tell(cli,"已更新至 "+next+"，双击「桌面模式切换」即可使用。\r\n旧程序备份在 "+backup);return 0;
  }catch(Exception e){Tell(cli,"更新未完成。\r\n"+e.Message);return 1;}
 }
}
