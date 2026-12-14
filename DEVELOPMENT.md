# 开发与构建

本文档面向想自行构建、修改或排查问题的使用者。功能说明见 [FEATURES.md](FEATURES.md)，产品概览见 [README.md](README.md)。

## 项目结构

```text
PathOfIdleEditor.App/            WPF 编辑器（net8.0-windows）
  MainWindow.xaml(.cs)           主窗口布局与页面逻辑
  MainWindow.SkillTree.cs        技能树与节点编辑交互
  MainWindow.Catalogs.cs         图标解析与分类辅助
  AffixEditorView.xaml(.cs)      共享词条表格控件
  Contracts.cs                   管道协议数据模型与界面绑定
  BridgeClient.cs                命名管道客户端
  Theme.xaml                     深色主题与控件样式
PathOfIdleEditor.Bridge/         BepInEx 桥接 Mod（net6.0，无 UI）
  BridgeServer.cs                管道监听、请求分发与超时
  BridgeBehaviour.cs             把请求切回 Unity 主线程执行
  GameEditorService.cs           游戏数据读取与写入的主逻辑
  EquipmentRulesBuilder.cs       装备词条池、档位上限等规则构建
  GameIconService.cs             从运行时精灵导出图标
  TalentPresentationService.cs   技能图标与图鉴说明
  Contracts.cs                   管道协议数据模型
bin/、obj/                       构建输出（按项目分目录，已忽略）
artifacts/                       本地发布包输出（已忽略）
deploy/                          本地部署与备份文件（已忽略）
```

## 构建

### 准备游戏目录

桥接项目需要引用游戏生成的 interop 程序集，默认目录为 `D:\app\Steam\steamapps\common\PathOfIdle`。改用其他路径时二选一：

```powershell
dotnet build .\PathOfIdleEditor.Bridge\PathOfIdleEditor.csproj -c Release -p:PathOfIdleGameDir='你的游戏目录'
```

或在仓库根目录创建本地 `Directory.Build.props`（该文件已加入 `.gitignore`）：

```xml
<Project>
  <PropertyGroup>
    <PathOfIdleGameDir Condition="'$(PathOfIdleGameDir)' == ''">E:\SteamLibrary\steamapps\common\PathOfIdle</PathOfIdleGameDir>
  </PropertyGroup>
</Project>
```

游戏目录必须包含 `BepInEx\interop\` 下的 `Assembly-CSharp.dll`、`Il2Cppmscorlib.dll`、`UnityEngine.CoreModule.dll`、`UnityEngine.ImageConversionModule.dll`。使用旧式 `BepInEx\unhollowed` 的安装不兼容。

### 构建与发布

需要 .NET SDK（需能还原 `net8.0-windows` 与 `net6.0` 两个目标，实测 8.0 SDK 可用）。

```powershell
# 桥接 DLL
dotnet build .\PathOfIdleEditor.Bridge\PathOfIdleEditor.csproj -c Release

# 编辑器（发布版为 Windows x64 自包含单文件，已内置 .NET 8 桌面运行库）
dotnet publish .\PathOfIdleEditor.App\PathOfIdleEditor.App.csproj -c Release
```

产物：

| 产物       | 路径                                                                                   |
| ---------- | -------------------------------------------------------------------------------------- |
| 编辑器 EXE | `bin\PathOfIdleEditor.App\Release\net8.0-windows\win-x64\publish\PathOfIdleEditor.exe` |
| 桥接 DLL   | `bin\PathOfIdleEditor\Release\net6.0\PathOfIdleEditorBridge.dll`                       |

发布包通常命名为 `PathOfIdleEditor-v<版本>-win-x64.zip`，内含上述两个文件与仓库中的文档（`README.md`、`FEATURES.md`、`DEVELOPMENT.md`）。

## 技术说明

### 通信

- 本机命名管道 `PathOfIdleEditor.v1`，每个请求使用一次短连接，单行 JSON 请求 / 响应。
- 客户端连接超时 3 秒；桥接等待 Unity 主线程处理结果超时 10 秒，超时返回明确错误而不是让界面挂起。
- 只监听本机命名管道，不监听网络端口；关闭游戏后连接自动失效。

### 线程模型

- 管道监听运行在后台线程，收到的请求先入队。
- `BridgeBehaviour.Update` 在 Unity 主线程取出请求并执行全部游戏 API 调用，避免跨线程访问 IL2CPP 对象。
- 游戏内的数据对象只在该主线程请求周期内读写，处理完成后再序列化为普通 CLR 对象返回。

### 写入与保存

- 所有修改先完成参数校验，再变更游戏运行时/存档对象；校验失败直接返回错误，不产生半完成存档。
- 成功后统一调用当前存档的原生 `SaveData()`，界面随后刷新整份快照。
- 角色正在冒险时拒绝修改，避免运行时状态冲突。

### 图标

- 通过 `Game.resMgr.GetSprite` 取游戏运行时精灵，使用 GPU 裁剪到目标尺寸后编码为 PNG(base64)，随快照一起传输。
- 不读写游戏资源文件，发布包也不附带游戏图片；桥接缺少对应图标时会返回警告文字，界面显示占位符。

## 版本与发布

- 版本号位于 `PathOfIdleEditor.App.csproj` 与 `PathOfIdleEditor.csproj` 的 `<Version>`，两者应保持一致。
- 仓库使用 `v<版本>` 形式的分支标签（如 `v1.3.8`），Release 附件为同版本命名的 zip。
- 变更说明写在 GitHub Releases；发布前建议核对两个项目的 `Version`、重新构建并重新打包。

## 许可

本仓库未附带开源许可证文件，默认保留所有权利；如需再分发或修改，请先与作者确认。

