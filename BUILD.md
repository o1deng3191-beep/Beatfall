# 源码构建

需要电脑版《冰与火之舞》、已安装的 Unity Mod Manager（含 Harmony）以及 Windows 上的 Roslyn C# 编译器（如 Visual Studio Build Tools 提供的 csc.exe）。

在仓库根目录运行 PowerShell：

```powershell
.\compile.ps1 -ManagedDir "<游戏目录>\A Dance of Fire and Ice_Data\Managed" -CompilerPath "<Roslyn 目录>\csc.exe"
```

构建后的 DLL 位于 `build/LaneReaderV2.dll`。游戏本体、依赖程序集和个人游戏设置不随仓库分发。安装时使用 Release 中的完整 LaneReaderV2 文件夹。

`src/History/` 是当前模组内置的可切换历史指法实现，不是旧安装目录备份。`Legacy260.bin` 是构建时嵌入 DLL 的旧手序兼容资源（当前功能依赖），并非独立旧版本安装包。`art/` 保存用于构建飞白等效果的资源，图像已去除元数据。
