<p align="center">
  <img src="./assets/hero.png" alt="PromptPocket 使用流程插画：保存提示词，从小弹窗选择，再用于不同的 AI 聊天窗口" width="100%" />
</p>

<h1 align="center">PromptPocket</h1>

<p align="center"><strong>常用提示词，保存一次，随时调用。</strong></p>

<p align="center">一款简洁的 Windows 桌面提示词口袋。</p>

<p align="center">
  <a href="./PromptPocket-v0.1-Setup.exe?raw=1"><img src="./assets/download-button.svg" alt="下载 PromptPocket V0.1 Windows 安装包" width="340" /></a>
</p>

<p align="center"><a href="./PromptPocket-v0.1-Setup.exe?raw=1">直接下载安装包</a> · <a href="./PromptPocket-v0.1-Setup.exe.sha256?raw=1">SHA-256 校验文件</a> · Windows 桌面端</p>

> 插画展示的是使用流程，并非软件界面截图。PP 目前是 V0.1 试用版。

## 为什么做 PP？

你可能有几段每天都会用的提示词：让 AI 按固定格式整理会议纪要、解释代码、润色邮件，或者一步步讲解题目，**反复写、反复找、反复粘贴很麻烦**。在不同 AI 桌面应用之间来回切换时，这些小动作尤其打断思路。

| 以前 | 用 PromptPocket |
| --- | --- |
| 在文档和聊天记录里翻找那段提示词 | 在一个小弹窗里搜索标题、正文或标签 |
| 每次都重新输入或跨窗口复制长文本 | 保存一次，之后用快捷键呼出、选择并调用 |
| 复制过的好提示词容易忘记保存 | 按需开启本地剪贴板识别，确认后再入库 |

## 从想法到输入框，只需三步

| ① 收好 | ② 找到 | ③ 用上 |
| :---: | :---: | :---: |
| 在管理窗口点“＋ 新建”，粘贴正文。PP 会建议标题和标签，你可以修改。 | 把光标放在目标输入框，按 PP 显示的快捷键，在鼠标附近打开轻巧弹窗。 | 搜索并点击标题，或用 ↑↓ 选择、按 Enter。PP 会尝试回到原输入框插入；也可点“复制”备用。 |

### 你还可以

- **按自己的方式整理：** 搜索、标签、收藏、最近使用和回收站都在管理窗口里。
- **选择是否自动发现：** 剪贴板监听默认关闭；开启后只在本机判断，出现提醒也要你确认才会保存。
- **把内容带走：** 从设置页导入或导出 JSON、CSV 提示词文件。
- **安静地待在托盘：** 关掉管理窗口后 PP 仍可由快捷键唤出；开机自启由你在设置里决定。

## 安装与第一次使用

1. 先安装微软官方的 [.NET 10 Windows Desktop Runtime（x64）](https://dotnet.microsoft.com/download/dotnet/10.0)。**需要 Desktop Runtime**，普通 .NET Runtime 不包含运行此 Windows 界面所需的组件。
2. 点击上方按钮下载 [PromptPocket-v0.1-Setup.exe](./PromptPocket-v0.1-Setup.exe?raw=1)，运行安装包，再从开始菜单打开 PromptPocket。
3. 点“＋ 新建”保存一条常用提示词。以后切到 AI 应用的输入框，按管理窗口底部显示的**实际快捷键**，在弹窗中选择即可。若自动插入未成功，正文仍会留在剪贴板，可手动按 `Ctrl+V`。

> 快捷键可能与其他软件冲突，PP 会显示当前成功注册的组合。不同输入框对焦点恢复和粘贴的支持也可能不同；首次使用时建议先在无隐私内容的输入框试一次。

## 你的内容，留在你的电脑

提示词、设置和导入备份保存在当前 Windows 用户的 `%LOCALAPPDATA%\PromptPocket`。安装包不包含开发者的提示词或个人设置；卸载程序也不会自动删除你的提示词。剪贴板监听由你手动开启，候选内容不会自动入库。换电脑时，可在“设置 → 数据”导出提示词，再在新电脑导入。

## 关于 V0.1

目前提供 Windows 桌面版安装包，尚无网页端、云同步或自动更新。安装包未做代码签名；跨不同 AI 客户端的自动插入仍在试用验证中。欢迎反馈具体目标软件、操作步骤和实际结果，反馈时请先隐去私密提示词内容。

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
