# 维护便携包

在 Windows x64、Visual Studio 的 x64 开发者 PowerShell 中运行。需要 Rust MSVC、Windows SDK、.NET Framework 4.x 编译器和 Python 3.11+。从仓库根目录执行。

```powershell
New-Item -ItemType Directory -Path out -Force | Out-Null
$cs = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $cs /nologo /optimize+ /platform:x64 /target:winexe /resource:source\DesktopShelf\Blank.pptx,DesktopShelf.Blank.pptx /win32manifest:source\DesktopShelf\shelf.manifest /out:out\DesktopShelf.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll /r:System.IO.Compression.dll source\DesktopShelf\DesktopShelf.cs
if ($LASTEXITCODE) { throw 'DesktopShelf build failed' }
& $cs /nologo /optimize+ /target:winexe /platform:x64 /out:out\检查更新.exe /r:System.Windows.Forms.dll /r:System.IO.Compression.dll source\PortableUpdate.cs
if ($LASTEXITCODE) { throw 'Updater build failed' }
Push-Location source\PixelPerch
try {
    $env:CARGO_ENCODED_RUSTFLAGS = @('-C','target-feature=+crt-static',"--remap-path-prefix=$($PWD.Path)=project","--remap-path-prefix=$env:USERPROFILE=profile") -join [char]31
    cargo build --locked --release
    if ($LASTEXITCODE) { throw 'PixelPerch build failed' }
} finally {
    Remove-Item Env:CARGO_ENCODED_RUSTFLAGS -ErrorAction SilentlyContinue
    Pop-Location
}
python package.py out\DesktopShelf.exe source\PixelPerch\target\release\pixelperch.exe out\PixelPerch-DesktopShelf-win-x64.zip
```

发布前将 portable/版本.txt 设为与标签一致且递增的 v主.次.补丁-shelf.序号。每次发布同时提供同名 ZIP 和 .zip.sha256，设为最新正式版。更新程序仅替换白名单中的两个主程序、启动脚本、说明、许可和版本文件。若要升级更新器本身，请解压新包并复制新版检查更新.exe。

建议使用新的构建会话。若设置过自定义 CARGO_HOME 或 CARGO_TARGET_DIR，请一并重映射路径，并按实际产物修改最后一行。打包脚本只读取指定的两个 EXE、默认模板及上游许可，拒绝覆盖已有的输出 ZIP。发布前检查压缩包内容、签名状态和嵌入路径。

首发的 PixelPerch 使用 Rust 1.101.0 及本机独立的 Microsoft SDK 资源编译器构建。分发副本将只读数据段中的 64 处构建机 Cargo 源码路径替换为等长的匿名路径，未改动指令段。这里保留了上游标准 MSVC 构建入口，版本、路径和工具链差异可能导致文件哈希不同。

## 自检

在解压后的独立测试目录执行 DesktopShelf.exe --check，可检查分类加载与预览渲染。自检生成的 check.txt 和 preview.png 可能含目标电脑信息，请勿提交。测试实际模式切换前请先退出其他副本，确认有「恢复原桌面.cmd」。验证原桌面恢复、智能隐藏、应用闪烁唤出及 Muse 图标连续打开和收起。

## V10 回归测试

在仓库根目录保留上面的 $cs 和 out 目录，先构建 DesktopShelf.exe。测试使用独立临时目录、本地拖放接收控件和屏幕外的测试窗口，不对聊天应用发送内容。

~~~powershell
& $cs /nologo /optimize+ /platform:x64 /target:exe /codepage:65001 /out:out\ShelfRegression.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll tests\ShelfRegression.cs
if ($LASTEXITCODE) { throw 'Test build failed' }
& .\out\ShelfRegression.exe
if ($LASTEXITCODE) { throw 'Regression failed' }
# 交互式 Windows 会话中测试。只对测试子进程或自身的临时对话框操作。
& $cs /nologo /optimize+ /platform:x64 /target:exe /codepage:65001 /out:out\SaveAsDialog.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll tests\SaveAsDialog.cs
if ($LASTEXITCODE) { throw 'Save dialog test build failed' }
Push-Location out
try {
    & .\SaveAsDialog.exe
    if ($LASTEXITCODE) { throw 'Save dialog test failed' }
} finally { Pop-Location }
Push-Location source\PixelPerch
try {
    cargo test --locked --bin pixelperch -- wallpaper:: net::tests:: taskbar::drop:: --test-threads=1
    if ($LASTEXITCODE) { throw 'Rust tests failed' }
    # 下行需要联网，读取在线列表、预览和一张动漫原图，不设置桌面背景
    cargo test --locked --bin pixelperch portable_wallpaper_probe -- --ignored --nocapture
} finally { Pop-Location }
~~~

V10 发行构建沿用独立 Windows SDK 的 rc.exe 直接编译 res/app.rc，使用 rust-lld 及静态 CRT。标准开发者环境仍使用仓库的 embed-resource 构建脚本。发行包只含运行文件，不含本地测试目录和个人配置。
