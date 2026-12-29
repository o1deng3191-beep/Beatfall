# 落拍 · Beatfall

《冰与火之舞》下落式读谱模组，基于 LaneReader 的第三次改版。读谱时，中间两轨对应左右食指。遇到双押和高速轮指，可以沿着下落音符看出下一组由哪只手接。

## 下载 3.7.4

**[下载 Beatfall-v3.7.4.zip](https://github.com/o1deng3191-beep/Beatfall/releases/download/v3.7.4/Beatfall-v3.7.4.zip)** · [版本发布页](https://github.com/o1deng3191-beep/Beatfall/releases/tag/v3.7.4)

需要电脑版《冰与火之舞》和 Unity Mod Manager。此仓库提供源码与编译好的模组，普通玩家直接下载上面的安装包即可。

1. 退出游戏。升级前，请把旧版文件夹备份到 Mods 目录之外。
2. 解压后将整个 LaneReaderV2 文件夹放入游戏的 Mods 目录，检查路径为 Mods/LaneReaderV2/Info.json。
3. 启动游戏，在模组管理器里启用「落拍 · Beatfall」，点同一行的滑杆图标。打开显示叠加层，进入谱面。
4. 想跟视频用同一套手序，点「UP主同款配置」，再根据自己的速度调整各档上限。保留旧配置时，可在「排键」中确认指法版本已选 3.7.4。

## 可以调什么

- **轨数**　局内默认按 F9 在自动、4K、6K、8K 间循环。键位标签只改变显示。
- **手序**　选择惯用手、轮指方向和手速上限。面板可以在同一张谱上切换历史版本。
- **显示**　可选飞白风格、轨道按键闪烁、判定线与音符实时反色。连击和准度可单独开关并移动。
- **本次修正**　修复部分双押被错误分配为左右手同时单压的问题。

只提供读谱建议。视频中的自动播放来自游戏，左下角按键提示来自 Jipper，安装包不含这些功能、游戏文件或谱面。高难谱和变速段仍可能排错，请按活动规则使用。

## 版本记录与源码

- [更新日志](./CHANGELOG.md)
- [历史 v3.7.1 安装包](./Beatfall-v3.7.1.zip?raw=true)
- 源码位于 `src/`；构建方式见 [BUILD.md](./BUILD.md)。

## 反馈

请在 Issues 里写下谱名与版本、砖块编号或时间、轨数、速度和建议键序。用 + 表示一起按，用 → 表示先后。

## 致谢

- [第一版作者](https://space.bilibili.com/1131023910)　下落框架
- [第二版演示](https://www.bilibili.com/video/BV1j6pE6MEAd/)　指法与逻辑
- [老家伙易大山](https://space.bilibili.com/372127245)　三改与维护
- [LaneReader / fallingCB](https://github.com/fallingCB/LaneReader)　原项目的 MIT 许可及版权声明随安装包附送。手序算法另参考 TonyLimps 的 ReADOFAIMacro。

v3.7.4 安装包 SHA-256：

`0d4362e77c227b1d82491dc3afb72865dee5e920226c7e43ca34d821b043008f`
