# Terror of Sky · Godot 单机版

使用 Godot **4.7.1 .NET** 和 .NET SDK 8 或更新版本。用 Godot 导入同一仓库里的 `godot/project.godot`，按 **F5** 打开任务菜单。首次生成会从 nuget.org 还原依赖到仓库内的 `.local/godot-nuget/packages`。Windows x64 和 Linux x64 的 JavaScript 引擎运行库由项目引用。

单机大厅以网页原版为布局参考。从任务列表进入准备页，可查看编队和地图、选择座机，并展开挂载配置。图上的挂点和列表对应，也可以在热诱弹和箔条之间分配反制弹。右上角的入门教程提供仪表讲解和实操入口。飞行配方、AI、武器、机场和任务条件直接使用仓库里的模拟模块，在 Godot 进程内按 120 Hz 运行。Godot 负责大厅、HUD、输入、声音，以及多佛地形、3D 机体和战场特效。运行时只需要本机游戏进程。

| 输入 | 操作 |
| --- | --- |
| W / S，A / D | 加减油门，向左或右转 |
| 满油门再按 W，B | 开启加力，切换减速板 |
| F，空格 | 航炮，发射当前武器或投放 |
| Q，G，Y，T | 切换武器，切换雷达模式，换目标，锁定或指定 |
| H，X，C | 切换对地模式，释放热诱弹，释放箔条 |
| 按住 U，按住鼠标右键 | 跟随武器，查看周边 |
| Tab，Esc | 战绩，暂停并返回菜单 |

## 构建与验证

在仓库根目录执行。

```powershell
dotnet build godot/TerrorOfSky.csproj
godot --headless --path godot --editor --import --quit
godot --headless --path godot -- --smoke-test
```

将 `godot` 换成本机 Godot .NET 可执行文件路径。测试入口会逐个启动六种任务，并检查空战与对地弹药、机场补给及起飞、按 U 跟随武器、暂停和返回菜单。

装饰物、船只和地面目标沿用网页版本的程序化美术。修改 `lobby/dover-scenery.mjs` 后，可用 Node.js 22 和本机 Chromium 浏览器重新烘焙 `godot/art` 的图集。

```powershell
node godot/tools/bake-art.mjs 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
```

多佛地图数据、海岸测绘与地表覆盖的来源和许可见[主 README](../README.md#多佛地面景物)。
