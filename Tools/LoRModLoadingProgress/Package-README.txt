Library of Ruina Mod Loading Progress

安装：
1. 解压整个目录。
2. 双击 Install.cmd；或在 PowerShell 中执行：

   .\Install.ps1

安装器会从 Steam 注册表和 libraryfolders.vdf 自动查找游戏，并根据当前
doorstop_config.ini 自动选择 BepInEx 或 Standalone 模式。

无法自动定位时，可以手动指定：

   .\Install.ps1 -GameDir 'E:\GAME\STEAM\steamapps\common\Library Of Ruina'

也可以明确指定模式：

   .\Install.ps1 -Mode BepInEx
   .\Install.ps1 -Mode Standalone

非交互式安装：

   .\Install.ps1 -NonInteractive

Install.cmd 也可以接收相同参数，例如：

   Install.cmd -Mode BepInEx

注意：
- 安装前必须关闭游戏。
- Auto 模式跟随当前实际生效的 Doorstop 入口。
- 遇到未知 Doorstop 配置时安装器不会覆盖。
- 从 BepInEx 显式切换至 Standalone 时会自动备份原配置。
- 从 Standalone 显式切回 BepInEx 时需要有效的 BepInEx 配置备份。
