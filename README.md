# Library of Ruina MOD 管理器

独立 Windows 工具，用于查看、启停和排列《废墟图书馆》已安装的 MOD。界面使用 Vue 3、TypeScript 和 WebView2，游戏目录扫描与原生配置读写使用 C# / .NET 10。

## 构建与启动

需要 .NET 10 SDK、Node.js 22.12+ 和 Windows WebView2 Runtime。在仓库根目录运行：

```powershell
npm.cmd --prefix UI ci
npm.cmd --prefix UI run build
dotnet build App -c Release
.\App\bin\Release\net10.0-windows\LoRModManager.exe
```

## 使用

工具会尝试定位 Steam 安装，可通过「选择目录」手动定位。左侧显示 MOD 详情，中间是按本机配置排列的单一列表，右侧集中操作与应用确认。按 Ctrl 或 Shift 多选，从行右端的手柄拖动排序，使用行内开关启停。筛选期间支持批量启停，清除筛选后可重排。

右侧「检查并应用」进入确认，也可打开「查看前后差异」。关闭游戏后，点「确认应用」将顺序和启停写到当前 Windows 用户的原生 `ModSetting.save`。用 Steam 的带 MOD 模式启动游戏，原生启动面板会恢复配置。

灰色「缺失记录」行表示本机配置仍有条目但磁盘缺少目录。可从右侧操作区清除记录，随后通过「检查并应用」写回游戏配置。

相同包 ID 的副本共享游戏原生启停项，可在详情检查各副本路径。初版管理原生队列，框架自有优先级由框架决定。


## 移除与历史

选中 MOD 后，从右侧打开「移除 MOD」。可按安装副本删除目录（移入回收站）、取消已确认的工坊订阅，或清除包 ID 对应的游戏排序和启停记录。移除前请关闭游戏，并先处理其他待应用修改。取消订阅需要 Steam 客户端已登录。

「缺失记录」来自当前游戏配置。「卸载历史」保留管理器见过的目录及其最后已知元数据，即使游戏配置已经清理也可查看；从历史页清除只影响管理器。对于管理器首次扫描之前就缺失的 MOD，只能显示游戏配置中提供的包 ID。

## 辅助工具：MOD 加载进度条（`Tools/LoRModLoadingProgress`）

位于 [Tools/LoRModLoadingProgress](Tools/LoRModLoadingProgress/README.md) 的独立配套工具，以零侵入方式观测《废墟图书馆》原生同步 MOD 加载过程，并通过独立 WPF 浮窗实时展示两遍覆盖式进度格、按 MOD 聚合的耗时排行以及问题日志，支持 BepInEx 插件与 Standalone（Doorstop）双模式安装。

构建配套工具与单文件安装器：

```powershell
cd Tools\LoRModLoadingProgress
.\Build.ps1
```
