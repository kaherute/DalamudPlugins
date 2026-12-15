# EurekaHero

国服卫月 API 15 · .NET 10 · Windows x64

[安装和使用说明](../README.md) · [隐私说明](../README.md#隐私说明)

## 从源码构建

在此目录运行以下命令。将 `DALAMUD_HOME` 指向包含 `Dalamud.dll`、`FFXIVClientStructs.dll` 和 Lumina 的本地 API 15 引用目录。

```powershell
dotnet build .\EurekaHero.csproj -c Release -p:DalamudLibPath="$env:DALAMUD_HOME"
```

输出位于 `bin/Release/net10.0-windows/`。分发时仅需 `EurekaHero.dll`、`EurekaHero.json` 和 `images/`，保留目录结构。

## 代码入口

- `Plugin.cs` 注册指令、读取游戏状态并调用游戏接口。
- `Preparation.cs` 和 `Engine.cs` 负责启动检查、换装、停止与急救。
- `RoundBound.cs`、`Adaptive.cs` 和 `Healing.cs` 估算轮数、伤害与恢复缺口。
- `SelectSets.cs` 和 `CreateKit.cs` 负责选择及新建套装。
- `Session.cs`、`TitleRequest.cs` 和 `RunLog.cs` 处理登出请求与本地日志。
