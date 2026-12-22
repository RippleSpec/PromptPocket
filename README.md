<p align="center">
  <img src="./assets/hero.png" alt="PromptPocket 使用流程插画：保存提示词，从小弹窗选择，再用于不同的 AI 聊天窗口" width="100%" />
</p>

<h1 align="center">PromptPocket</h1>

<p align="center"><strong>常用提示词，保存一次，随时调用。</strong></p>

<p align="center">一款简洁的 Windows 桌面提示词口袋。</p>

<p align="center">
  <a href="https://github.com/RippleSpec/PromptPocket/releases/download/v0.1.2/PromptPocket-v0.1.2-Setup.exe"><img src="./assets/download-button.svg" alt="下载 PromptPocket V0.1.2 Windows 安装包" width="340" /></a>
</p>

<p align="center"><a href="https://github.com/RippleSpec/PromptPocket/releases/download/v0.1.2/PromptPocket-v0.1.2-Setup.exe">直接下载安装包</a> · <a href="https://github.com/RippleSpec/PromptPocket/releases/download/v0.1.2/PromptPocket-v0.1.2-Windows-portable.zip">下载便携版</a> · <a href="https://github.com/RippleSpec/PromptPocket/releases/download/v0.1.2/PromptPocket-v0.1.2-Setup.exe.sha256">SHA-256 校验文件</a></p>

> 插画展示的是使用流程，并非软件界面截图。PP 目前是 V0.1.2 试用版。

## 为什么做 PP？

你可能有几段每天都会用的提示词，比如让 AI 按固定格式整理会议纪要、解释代码、润色邮件，或者一步步讲解题目，**反复写同样的提示词很麻烦**。

| 以前 | 用 PromptPocket |
| --- | --- |
| 翻找提示词 | 快捷键一键输入 |
| 每次都重新输入 | 保存一次，反复调用 |
| 找不到用过的提示词 | 剪贴板识别，保存入库 |

## 从想法到输入框，只需三步

|          ① 收好          |          ② 找到           |      ③ 用上      |
| :--------------------: | :---------------------: | :------------: |
| 在管理窗口点“＋ 新建”，<br>粘贴正文。 | 按 PP 显示的快捷键，<br>打开轻巧弹窗。 | 选择提示词，<br>并输入。 |

### 你还可以

- **按自己的方式整理：** 搜索、标签、收藏、最近使用和回收站。
- **选择是否自动发现：** 剪贴板监听默认关闭；开启后在本机判断是否需要保存，灵敏度可以自行调节。
- **批量添加或导出：** 从设置页导入或导出 JSON、CSV 提示词文件。
- **安静地待在托盘：** 关掉管理窗口后 PP 仍可由快捷键唤出；建议开启开机自启。

## 安装与第一次使用

1. 先安装微软官方的 [.NET 10 Windows Desktop Runtime（x64）](https://dotnet.microsoft.com/download/dotnet/10.0)。**需要 Desktop Runtime**，普通 .NET Runtime 不包含运行此 Windows 界面所需的组件。
2. 点击上方按钮下载 [PromptPocket-v0.1.2-Setup.exe](https://github.com/RippleSpec/PromptPocket/releases/download/v0.1.2/PromptPocket-v0.1.2-Setup.exe)，运行安装包，再从开始菜单打开 PromptPocket。

> 快捷键可能与其他软件冲突，PP 会显示当前成功注册的组合。不同输入框对焦点恢复和粘贴的支持也可能不同；首次使用时建议先在无隐私内容的输入框试一次。

## 数据在本机保存，保护个人隐私

提示词、设置和导入备份保存在当前 Windows 用户的 `%LOCALAPPDATA%\PromptPocket`。卸载程序不会自动删除你的提示词。换电脑时，可在“设置 → 数据”导出提示词，再在新电脑导入。

## 关于 V0.1.2

目前提供 Windows 桌面版安装包，尚无网页端、云同步或自动更新。安装包未做代码签名。欢迎反馈具体目标软件、操作步骤和实际结果。

在「设置 → 关于与诊断」可以检查更新、复制诊断摘要或前往 GitHub 反馈问题。托盘右键菜单和这个设置页都可以重启 PP。

## 从源码运行

在 Windows 上安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)，然后在仓库根目录执行：

```powershell
dotnet build PromptPocket.sln -c Release
dotnet run --project src/PromptPocket.App/PromptPocket.csproj -c Release --no-build
```

源码运行与安装版默认使用同一个 `%LOCALAPPDATA%\PromptPocket` 数据目录。想用空白库试验时，可在启动前把当前 PowerShell 会话的 `PROMPTPOCKET_DATA_DIR` 环境变量指向一个测试目录。若安装版正在运行，请先从托盘退出，再启动源码版。

### 检查与打包

```powershell
dotnet run --project src/PromptPocket.RuleChecks -- samples/prompt-classification.json
dotnet run --project src/PromptPocket.RuleChecks -- --metadata
dotnet run --project src/PromptPocket.RuleChecks -- --transfer
```

可查看[识别规则](./recognition-rules.md)，或下载[导入示例](./samples/prompt-import-template.json?raw=1)。`src/` 包含界面、业务、SQLite 存储和检查程序。`assets/PromptPocket.ico` 和 `samples/prompt-import-template.json` 会编入程序，请保留原有目录结构。

需要自行打包时，先确保 `rg`（ripgrep）可在终端运行。执行 `./tools/build-share.ps1` 生成便携包。安装 Inno Setup 6 后，执行 `./tools/build-installer.ps1` 可重建安装包。两种产物都生成在 `dist/`。

<p align="center"><strong>把常用提示词装进口袋，让重复输入留在过去。</strong></p>
