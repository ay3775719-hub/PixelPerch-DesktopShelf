# Windows x64 便携版安装与更新

[获取最新正式版 ZIP](https://github.com/ay3775719-hub/PixelPerch-DesktopShelf/releases/latest/download/PixelPerch-DesktopShelf-win-x64.zip) · [获取校验值](https://github.com/ay3775719-hub/PixelPerch-DesktopShelf/releases/latest/download/PixelPerch-DesktopShelf-win-x64.zip.sha256)

先点「原桌面」，等玻璃桌面退出，双击解压目录中的「检查更新.exe」。确认后，程序会从本仓库最新正式版下载并核对 SHA-256，保留本机配置和分类，备份旧程序到「更新备份-…」。完成后双击「桌面模式切换.cmd」。有新版才会安装。检查更新需要联网，校验值用于发现下载错误，不能代替发布者签名。

当前 V10.2 的标签为 v1.4.2-shelf.6。请一起升级两个主程序。V10.2 沿用 V9、V10、V10.1 的个人设置。旧版写回设置时可能忽略新增的保存目录、文件夹和排序记录，回退前请备份分类自定义.txt。

## 已安装 V9 或更新版本

先点「原桌面」退出玻璃桌面，在含有「检查更新.exe」的便携包根目录打开 PowerShell，执行以下命令。命令会等待更新器结束，成功后显示已安装的版本。需要回到玻璃桌面时，双击「桌面模式切换.cmd」。

```powershell
$p = Start-Process -FilePath (Resolve-Path -LiteralPath '.\检查更新.exe').Path -ArgumentList '--update' -WindowStyle Hidden -Wait -PassThru
if ($p.ExitCode -ne 0) { throw '更新未完成，请双击检查更新.exe 查看提示，保留旧版本和备份。' }
Get-Content -LiteralPath '.\版本.txt' -Encoding UTF8
```

## 给智能体的指令

请将这台 Windows x64 电脑上的 PixelPerch-DesktopShelf 安装或更新到 ay3775719-hub/PixelPerch-DesktopShelf 的最新正式版。只从这个 GitHub 仓库获取发行包。检查目标位置与当前模式，多个副本时请让我选，保留开机启动偏好和本机设置。已有安装先正常切回 Windows 原桌面，验证原图标和任务栏恢复，等两程序退出再更新。不要结束其他软件或删除原件。

- v9 及以后，在便携目录用检查更新.exe --check 查询版本，确有新版时用检查更新.exe --update 并等待退出，非零退出码停止操作。校验版本.txt，保留更新备份目录。
- 老版本没有检查更新.exe 时，同时下载最新 Release 的 ZIP 与对应 .zip.sha256。用 SHA-256 核对，确认版本至少为 v1.4.2-shelf.6，失败时停止。完整解压到新目录。保留旧目录作备份。只在同一台电脑迁移 DesktopShelf 下已有的分类.txt、分类自定义.txt、已移出.txt 和 PixelPerch-check/portable/PixelPerch/data 下的原有本机配置与数据。保留用户原有快捷方式的可用性，若需要，调整指向新目录。全新安装使用包内默认设置。
- 完成后恢复更新前的桌面模式。首次安装可用桌面模式切换.cmd 体验，再验证能切回原桌面。若激活失败，先用恢复原桌面.cmd 恢复，报告具体错误。不要关闭安全软件或授权读取通知。

## 维护注意事项

检查更新.exe 必须放在便携包根目录。--check 仅检查和校验，--update 在有新版且应用已退出时安装。需要回退时先退出玻璃桌面，将对应更新备份目录里的程序文件按原结构复制回根目录，保留自己的配置。不要转发运行过的目录或个人备份。
