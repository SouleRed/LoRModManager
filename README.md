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

工具会尝试定位 Steam 安装，可通过「选择目录」手动定位。左侧停用、右侧启用。按 Ctrl 或 Shift 多选，从行右端的手柄拖动。栏间拖动切换启停，启用栏内拖动改变加载顺序。筛选期间支持批量启停，清除筛选后可重排。

「预览并应用」显示修改前后的启用队列。关闭游戏后，点「应用到游戏」将顺序和启停写到当前 Windows 用户的原生 `ModSetting.save`。用 Steam 的带 MOD 模式启动游戏，原生启动面板会恢复配置。

相同包 ID 的副本共享游戏原生启停项，可在详情检查各副本路径。初版管理原生队列，框架自有优先级由框架决定。
