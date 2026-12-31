# PixelPerch + DesktopShelf

Windows x64 私人便携版，包含玻璃程序坞、灵动岛、六个桌面分类区和蓝色 Muse 图标的窗口还原修复。

**[下载 Windows x64 便携包](https://github.com/ay3775719-hub/PixelPerch-DesktopShelf/releases/latest/download/PixelPerch-DesktopShelf-win-x64.zip)**　·　[版本与校验文件](https://github.com/ay3775719-hub/PixelPerch-DesktopShelf/releases/latest)

## 分享和使用

给别人试用时，直接发送从 Release 下载的 **PixelPerch-DesktopShelf-win-x64.zip** 原包。收到 ZIP 的人不用登录 GitHub，也不用安装编译工具。私有仓库的链接只对拥有读取权限的账号有效。请勿转发自己用过的整个文件夹，运行后其中可能保存个人设置和历史记录。

## 换一台电脑使用

1. 登录有权访问此私有仓库的 GitHub 账号，下载上方便携包。GitHub 的 Code → Download ZIP 只含源码。
2. 将 ZIP **全部解压到可写的独立文件夹**，例如个人文档目录下的 PixelPerch-DesktopShelf。保留内部目录结构。先正常退出其他任务栏替代程序。
3. 双击 **桌面模式切换.cmd**。等几秒，原任务栏和桌面图标会隐藏，程序坞、灵动岛和六个分类区会出现。可为这个文件创建新的桌面快捷方式。
4. 点击左上角 **原桌面**，或在分类区右键选择「切回 Windows 原桌面」。如果分类区不可见，双击 **恢复原桌面.cmd**。若图标仍不可见，右键桌面 → 查看 → 显示桌面图标。若程序坞仍在，右键其空白区域选择退出。

初次使用建议先验证切换及恢复。默认不开机启动，无需 Git、Rust 或 Python。程序为未签名的本地编译版，请核对来源和校验值，不要关闭 Windows 安全防护。实测环境为 Windows 11 24H2 x64，未在 Windows 10、ARM64 或其他电脑上完成实机验证。

## 提醒和退出

视觉提醒使用窗口闪烁和托盘图标变化，不读取系统通知内容。红点是需要注意的信号，无法表示准确未读数。聊天软件更换状态图标也可能触发。托盘提醒唤出程序坞约 10 秒，点开相应应用或等待两分钟可消除红点。全屏时不强行弹出。

旧版用户先切回原桌面，再把新版解压到新目录。试用正常后，如需保留自己调整过的分类，可在退出时复制旧版的 `DesktopShelf/分类.txt` 到新目录。原有快捷方式也要改指向新版目录里的切换脚本。保留旧目录可随时回退。

## 哪些会迁移

| 功能 | 便携包中的行为 |
|---|---|
| 玻璃程序坞 | 最大化智能隐藏，应用闪烁时唤出。沿用新电脑的任务栏固定项。 |
| 灵动岛 | 12 个面板，保留搜索、AI 入口、小组件、壁纸、工具、任务管理器和快捷控制等。通知读取未配置，剪贴板记录与截图快捷键关闭。 |
| 桌面分类 | 读取当前用户和公共桌面快捷方式。目录区可逐层浏览、记录返回位置、自动刷新。单击目录，双击文件或软件。 |
| 清理 | 「从分类区移出」保留原件。可以撤销或恢复。Windows 原生右键菜单中的操作会改变磁盘文件。 |
| Muse | 识别 Windows 版 Muse 的蓝色图标，通过应用自身消息队列还原窗口。无需手动刷新。 |

这是全新配置。不会上传或同步桌面文件、消息、账号、使用历史、旧电脑的固定项、已移出项目或绝对路径。目标电脑需自行安装想使用的应用。编辑解压目录里的 `DesktopShelf/分类.txt` 可以调整分组，保留五个方括号标题，使用“快捷方式名|显示名”。未匹配的快捷方式在「浏览与工具」中。

## 校验和维护

在下载目录用 PowerShell 运行以下命令，与同一版本的 `.sha256` 文件对照。

```powershell
Get-FileHash -Algorithm SHA256 .\PixelPerch-DesktopShelf-win-x64.zip
```

升级时先退出旧版，再解压到新目录。需要保留分类时单独备份分类文件，不要跨机器复制已移出记录。更新到上游原版可能会覆盖 Muse 和视觉提醒补丁。卸载时先恢复原桌面并退出程序，再移除便携版文件夹。

## 源码与构建

- [PixelPerch](https://github.com/Rover1218/PixelPerch/tree/43b836d) v1.4.2，保留 [MIT 许可](LICENSE-PixelPerch.txt)。`source/PixelPerch` 含构建所需的源码、原版资源、[Muse 修改](patches/muse-restore.patch) 和[视觉提醒修改](patches/visual-alerts.patch)。
- `source/DesktopShelf` 为本机开发的 v5 配套应用。两者通过相对路径一起运行。
- [构建说明](BUILD.md) 和 [便携模板](portable/) 供维护使用。仅日常使用请下载 Release。
