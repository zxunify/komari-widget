# Komari Desktop Widget

轻量级 Windows 10/11 桌面悬浮服务器监控小组件，对接 [Komari Monitor](https://github.com/komari-monitor/komari) API，实时展示服务器在线状态、CPU、内存、磁盘、负载与网络速率。

## 功能特性
- 暗色半透明圆角悬浮卡片，支持任意拖动并自动记忆位置与状态
- 一键切换**始终置顶**、**紧凑 / 详细模式**、**打开 Komari Web 面板**
- 系统托盘常驻图标（随在线状态变色），收起到托盘时默认暂停轮询以节省资源
- 支持开机自启（右键菜单勾选）与单实例唤醒
- `.NET 10` 原生单文件发布，无第三方依赖

## 快速构建
环境要求：Windows 10/11 + [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

```powershell
dotnet publish KomariWidget.csproj -c Release -o dist
```

生成的可执行文件位于 `dist\KomariWidget.exe`，直接运行即可。

## 配置文件
配置文件位于 `%LocalAppData%\KomariWidget\settings.json`，可按需修改 `Endpoint`（Komari 服务地址）、`Title`（卡片标题）、`NamePrefixToTrim`（紧凑模式下可省略的节点名前缀）和 `RefreshSeconds`（刷新间隔）：

```json
{
  "Title": "Komari",
  "Endpoint": "http://127.0.0.1:25774",
  "NamePrefixToTrim": "",
  "RefreshSeconds": 3,
  "Topmost": true,
  "CompactMode": false,
  "PauseWhenHidden": true
}
```
