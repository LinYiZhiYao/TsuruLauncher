<div align="center">

# Tsuru Launcher

**Minecraft 启动器 · 动效优先**

Windows 10+ · .NET 8 · WPF · GPL-3.0

[![Release](https://img.shields.io/github/v/release/LinYiZhiYao/TsuruLauncher?style=flat-square&label=release)](https://github.com/LinYiZhiYao/TsuruLauncher/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/LinYiZhiYao/TsuruLauncher/total?style=flat-square)](https://github.com/LinYiZhiYao/TsuruLauncher/releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2B-0078D4?style=flat-square&logo=windows)](https://github.com/LinYiZhiYao/TsuruLauncher/releases/latest)
[![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![License](https://img.shields.io/github/license/LinYiZhiYao/TsuruLauncher?style=flat-square)](LICENSE)

[![WPF 版](https://img.shields.io/badge/当前仓库-WPF%20%2F%20.NET%208%20版-10B981?style=flat-square&logo=dotnet)](https://github.com/LinYiZhiYao/TsuruLauncher)
[![Rust 重构版](https://img.shields.io/badge/姊妹仓库-Rust%20%2B%20Tauri%20v2%20版-CE422B?style=flat-square&logo=rust)](https://github.com/LinYiZhiYao/TsuruLauncher-Rust)

[双版本索引](#双版本同步维护索引) · [下载](#下载) · [界面](#界面) · [设计](#设计) · [从源码构建](#从源码构建) · [版本历史](#版本历史)

</div>

---

## 双版本同步维护索引

**Tsuru Launcher** 采用 **WPF (.NET 8)** 与 **Rust + Tauri v2** 双线同步维护，功能矩阵、iOS 26 液态玻璃美学、动效曲线与 Release 版本号保持完全一致，且两版配置文件互相隔离，可在同一台电脑上放心并存：

| 维度 | **WPF 版 (`TsuruLauncher`)（当前仓库）** | [Rust 版 (`TsuruLauncher-Rust`)](https://github.com/LinYiZhiYao/TsuruLauncher-Rust) |
|------|------|------|
| **技术栈** | C# / .NET 8 / WPF / WPF-UI | Rust + Tauri v2 + 原生 GPU WebView2 |
| **运行依赖** | Windows 10+ & .NET 8 桌面运行时 | 免 .NET 运行时，单文件 ~11 MB 即点即用 |
| **配置文件** | `%APPDATA%\TsuruLauncher\config.json` | `%APPDATA%\TsuruLauncher\config-rs.json`（独立隔离） |
| **同步版本** | `v1.2.0` | `v1.2.0` |
| **适合人群** | 习惯原生 WPF 渲染与完整桌面安装向导 | 追求轻量单文件、GPU 实时模糊与 120fps 弹簧动效 |

---

## 这是什么

一个 Windows 上的 Minecraft 启动器。

多实例、版本隔离、Fabric / Forge / OptiFine、Modrinth 与 CurseForge 双源下载、
微软 / 离线 / 外置登录 —— 该有的都有，但这里不打算把它们当卖点再列一遍。

真正花力气的是**手感**：这个启动器里没有「啪」一下的变化。页签、卡片选中、悬停、
按下、展开收起、页面切换，全部走过渡 —— v2.1.3 一次性清掉了 40 处硬切。
外观走 iOS26 毛玻璃，动效曲线与 [Axolotl Launcher](https://github.com/axolotl-launcher) 同源。

> [!NOTE]
> 项目原名 **LYZL Minecraft Launcher**，v2.0 起更名为 **Tsuru Launcher**。
> 从 v1.x 升级请先看 [从 v1.x 迁移](#从-v1x-迁移)。

## 界面

**启动预加载页** — 美西螈风格开屏预加载（自适应主题与强调色、等轴测方块水印、256px 像素鹤漂浮徽标），并行完成柔焦壁纸、本地版本、在线清单/热门资源与全页面视觉树预热，进主界面即刻丝滑零卡顿

![启动预加载页](docs/screenshots/splash.png)

**极简首页（翡玉绿 · 浅色）** — 一体化无缝液态玻璃壳层、2026 缎面光学按钮、快捷命令（`Ctrl+K`）、服务器实时探测直连、游玩洞察与 Minecraft 新闻

![首页](docs/screenshots/home.png)

**极简首页（曜石黑 · 深色瓷白）** — 新增 Apple / Vercel 级极简单色「曜石黑」主题预设（浅色缎面黑底白字 / 深色陶瓷白底黑字），全站控件自动感知对比度

![曜石黑深色主页](docs/screenshots/home-obsidian-dark.png)

**信息主页（网格模式 · 深色）** — 可自由增删与拖拽重排的小组件网格，含置顶实例、游玩统计、最近世界、当前账号与动态资讯

![信息主页](docs/screenshots/dashboard-dark.png)

**版本设置（美西螈风格侧栏）** — 通用 / 安装与加载器 / 内容与 Mod / 游戏窗口 / Java 及内存 / 启动准备六大独立模块，支持桌面快捷方式、实例克隆、导出整合包与独立版本隔离

![版本设置](docs/screenshots/version-settings.png)

**资源站** — Modrinth 与 CurseForge 双源（支持国内 MCIM 镜像一键切换与自动容灾），五类资源（整合包 / 模组 / 资源包 / 数据包 / 光影），关键词搜索 + 右栏多维筛选

![资源站](docs/screenshots/resources.png)

**实例库 & 安装向导** — 分段胶囊筛选、一键克隆 / 快捷方式 / 启动，以及带弹性转场动效的创建实例向导

![实例库](docs/screenshots/download.png)

**皮肤选择器** — WebGL 3D 角色实时预览 + 统一液态分段胶囊（已保存皮肤 / 官方皮肤）

![皮肤选择器](docs/screenshots/skin.png)

**实验室** — 8 个离线小工具：崩溃日志分析、JVM 参数生成器、渐变文字、颜色转换、种子、文本 / 编码，
外加 **AI 工具管理器**与 **NCRE 二级 Python 刷题**（详见下方[附带](#附带)）

![实验室](docs/screenshots/lab.png)

**设置** — 外观模式、8 组现代珠宝色板（含「曜石黑」）、自定义背景与离屏柔焦、液态玻璃通透度调节、镜面追光开关与国内镜像源设置

![设置](docs/screenshots/settings.png)

## 设计

### 动效

不是「给几个按钮加个 hover」，而是一套统一的动效体系（`Services/Animation/`）：

- **缓动曲线统一** —— 主缓动 `cubic-bezier(.22,1,.36,1)`，过冲 `cubic-bezier(.15,1.4,.64,.96)`，
  与 Axolotl Launcher 同源，不是各写各的
- **页面转场** —— 进场 `opacity .18s ease` + `translateY(30px)`，退场 `.12s` + `translateY(-30px)`
- **列表错峰入场** —— 步长 28ms、上限 168ms，不是整块一起淡入
- **滑动指示块** —— 侧栏与分段控件的选中块是「滑过去」的，不是各自硬切背景色
- **右栏宽度动画** —— 320ms 同一条曲线
- **无硬切** —— v2.1.3 全局清理了 40 处：页签、卡片选中、悬停、按下、禁用、展开/收起

### 外观

- **iOS 26 液态玻璃 × 美西螈无缝架构** —— 顶栏、左导航与右信息面板融为一体零缝隙，中央内容区自适应内嵌大圆角，45° 镜面折射高光描边与光标镜面追光（可一键开关）
- **2026 高定缎面光学按钮体系** —— 摒弃厚重塑料渐变与奶白反光条，改用 HSL 纯净微梯度（零掺黑发脏）+ 1px 环绕发丝高光内描边 + 独立底层同色柔焦悬浮影 + 实时镜面微光
- **离屏柔焦与通透度微调** —— 离屏 3-Pass BoxBlur 替代高开销实时 `BlurEffect`，支持 0%–100% 液态玻璃通透度实时调节
- **浅色 / 深色 / OLED 纯黑**，8 种现代珠宝预设强调色（含 Apple / Vercel 级极简 **曜石黑**）+ 自定义取色 + 跟随系统强调色
- **全局 `Ctrl+K` 快捷命令面板**、**服务器状态探测与一键直连**、**`.mrpack` 拖放与文件关联**、**游戏异常退出智能崩溃诊断弹窗**
- 统一弹框组件 `iOS26Dialog` 替代系统 MessageBox；通知 Toast、惯性丝滑滚轮、零警告全量编译
- **简体中文 / English**

## 附带

**3D 皮肤预览** —— 皮肤页用 WebGL 实时渲染，可旋转查看，支持纤细 / 经典模型。
拉取失败时退回本地备份并标注「离线缓存」，不会白屏。

**实验室** —— 崩溃日志分析、JVM 参数生成器、渐变色文字生成器、颜色转换、
种子工具、文本 / 编码工具。

**AI 工具管理器** —— 在实验室里管理本机的 AI 命令行工具（OpenClaw / Claude Code /
DeepSeek Harness）：一眼看出装没装、有没有新版，直接安装 / 更新 / 启动，
还能一键在桌面建快捷方式。探测走本机 npm 全局目录与 `.dsh`，不联网上传任何东西。

**NCRE 二级 Python 刷题** —— 计算机二级 Python 的章节刷题与限时模拟套题，
直接在这个窗口里打开（整窗覆盖，左上角可返回启动器）。内置 620 道题
（464 选择 + 156 操作），支持「仅真题」筛选、错题本、章节正确率统计；
操作题调用本机 Python 解释器判题，可填程序输入。

## 下载

前往 [**Releases**](https://github.com/LinYiZhiYao/TsuruLauncher/releases/latest)：

| 文件 | 说明 |
|------|------|
| `Tsuru-Launcher-Setup-v1.2.0.exe` | **安装版**（推荐）：带安装向导，自动创建开始菜单与桌面快捷方式，支持 `.mrpack` 关联与卸载 |
| `Tsuru-v1.2.0.zip` | **便携版**：解压后直接运行 `TsuruLauncher.exe`，不写注册表 |

**运行要求**：Windows 10 或更高版本（64 位） + [.NET 8 桌面运行时](https://dotnet.microsoft.com/download/dotnet/8.0)。
安装器会自动检测运行时，缺失时给出下载链接（不阻断安装）。

> [!WARNING]
> **只从本仓库的 [Releases](https://github.com/LinYiZhiYao/TsuruLauncher/releases) 下载。**
> 第三方重新打包的安装包可能被改动过，作者无法保证其安全性 —— 这是启动器类软件
> 最常见的投毒渠道。

## 从源码构建

需要 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) 与 Windows 10+。

```bash
git clone https://github.com/LinYiZhiYao/TsuruLauncher.git
cd TsuruLauncher

# 仓库根目录没有 .sln，要指向项目文件
dotnet build TsuruLauncher/TsuruLauncher.csproj

dotnet run --project TsuruLauncher
```

### 调试入口

应用支持命令行参数直接进入指定页面，方便调试与截图：

```bash
TsuruLauncher.exe --page home              # 首页
TsuruLauncher.exe --page resources         # 资源站
TsuruLauncher.exe --page download          # 实例库
TsuruLauncher.exe --page skin              # 皮肤页
TsuruLauncher.exe --page lab               # 实验室
TsuruLauncher.exe --page settings          # 设置
TsuruLauncher.exe --page version-selector  # 版本选择（平时只能从首页进）
TsuruLauncher.exe --page resource-detail   # 资源详情（内置假数据）

TsuruLauncher.exe --page home --screenshot out.png --screenshot-delay 8000
TsuruLauncher.exe --audit-ui               # 遍历可视树检查文字对比度
TsuruLauncher.exe --log-window             # 启动后直接打开实时日志窗口
```

### 打包发布

脚本在 `TsuruLauncher/Setup/`：

```bash
# 一键发版：干净发布 → 泄露审计 → 打包 → 再审计（审计不过直接中止）
python TsuruLauncher/Setup/build-release.py

# 单独跑泄露审计：比对账号 UUID / 用户名 / 各类令牌 / 自有皮肤 SHA1
python TsuruLauncher/Setup/audit-package.py
```

手工打包时用 Inno Setup 编译 `TsuruLauncher/Setup/Tsuru.iss`。

> [!IMPORTANT]
> `dotnet publish` 必须带 `--no-restore`。部分环境下 NuGet 源配置异常会导致
> `error : Value cannot be null. (Parameter 'path1')`，跳过 restore 即可正常发布。

## 项目结构

```
TsuruLauncher/
├── Views/                 页面（首页 / 资源站 / 实例库 / 皮肤 / 实验室 / 设置 …）
├── Controls/              自定义控件（iOS26Dialog、3D 皮肤预览、虚拟化面板、分段指示块 …）
├── Converters/            值转换器（状态色映射等）
├── Quiz/                  页内版 NCRE 二级 Python 刷题模块
│   ├── Views/             刷题 / 模拟套题 / 错题本 / 统计 / 设置
│   ├── Services/          题库加载、进度、Python 判题
│   └── Data/              题库 JSON（选择题 + 操作题）
├── Services/
│   ├── Animation/         动效体系（缓动曲线、页面转场、性能诊断）
│   ├── Ecosystem/         资源生态（Modrinth / CurseForge 双源、Mod Loader、整合包）
│   ├── Network/           下载队列、Mojang 版本清单
│   └── AiToolService.cs   AI 工具管理器的本机探测 / 安装 / 启动 / 快捷方式
├── Models/                数据模型
├── Styles/                配色与组件样式
├── Resources/Languages/   多语言（zh-CN / en-US）
└── Assets/SkinPreview/    3D 皮肤预览（WebGL / Three.js）
```

## 版本历史

### v1.2.0 — 2026 高定缎面视觉 × 美西螈级实例设置 × 核心安全与生态全链路加固

- **2026 高定缎面按钮与「曜石黑」色板**：全站重构主按钮与胶囊控件，移除厚重塑料渐变与奶白高光条，改用 HSL 纯净微梯度、1px 环绕发丝高光内描边、独立底层同色柔焦悬浮影与实时镜面微光；升级 8 组现代珠宝色板并新增极简单色「曜石黑」（浅色缎面黑 / 深色陶瓷白）。
- **美西螈风格 UI 深度重构**：重做版本设置（6 大侧栏分区 + 内存可视化条 + 克隆/快捷方式/导出整合包）、版本选择器与多目录右栏面板、创建实例向导与加载器选择页、下载进度管理页及资源详情页。
- **高频实用新特性**：新增全局 `Ctrl+K` 快捷命令面板、右栏 Minecraft 服务器状态探测与一键直连、`.mrpack` / `.jar` 窗口拖放与安装器文件关联、游戏崩溃自动提取日志诊断弹窗，以及持久磁盘缓存（Modrinth / 图标 / 清单秒开）。
- **国内源容灾与 18+ 项深层逻辑/安全修复**：接入国内 MCIM 镜像并在官方 CDN 与镜像间双向自动故障转移；修复明文 `--accessToken` 落盘风险、Java 离线 UUID 大端序规范、库文件 OS 规则过滤、Modrinth 详情页 8× 重复请求、`.mrpack` 客户端环境过滤与并发 SHA-1 校验、`SegmentedIndicator` 隐藏态定位失效等核心缺陷；全库 0 警告编译。

### v1.1.0 — iOS 26 液态玻璃无缝架构 × 启动全量预加载

- **iOS 26 液态玻璃 × 美西螈无缝外框**：顶栏、左导航、右信息面板融为一体零缝隙，中央画布动态内嵌大圆角，新增 `SpringEase` 物理弹簧曲线、光标镜面追光、惯性滚轮与离屏 3-Pass 柔焦。
- **美西螈风启动预加载页**：开屏内并行完成柔焦壁纸、本地实例、Java 检测、并发在线清单/热门资源缓存、WebView2 预热与全 6 页视觉树预布局，进入主界面首点 4~6ms 零卡顿。
- **皮肤页 & 信息主页精修**：统一皮肤页液态分段胶囊与双向滑入动效；补全信息主页编辑态手柄、底部工具条、右栏编辑器与统计卡细节。
- **个性微调与零警告清零**：设置页新增「液态玻璃通透度」滑块与「光标镜面追光」开关；修复 15+ 项稳定性缺陷并实现全库 0 编译警告。

### v1.0.0 — 首个公开版本

启动器主体、皮肤页（3D 预览 + 账号皮肤）、Modrinth / CurseForge 双源下载、
实验室工具，以及全应用的过渡动效。提供安装版与便携版。

## 数据来源

[Modrinth](https://modrinth.com/) · [CurseForge](https://www.curseforge.com/) ·
[Mojang](https://www.minecraft.net/) · [Microsoft](https://www.microsoft.com/) ·
[BMCLAPI](https://bmclapi2.bangbang93.com/)（国内下载镜像）

## 鸣谢

- [WPF-UI](https://github.com/lepoco/wpfui) — 现代化 WPF 控件库
- [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) — MVVM 工具包
- [Axolotl Launcher](https://github.com/axolotl-launcher) — 动效曲线与界面风格参考

## 许可

**GNU General Public License v3.0** —— 完整条款见 [LICENSE](LICENSE)。

你可以自由地使用、修改、分发本程序；但**衍生作品必须同样以 GPL-3.0 开源**，
不能被闭源打包后分发。本程序不提供任何担保。

```
Tsuru Launcher
Copyright (C) 2026 LinYiZhiYao

This program is free software: you can redistribute it and/or modify it under
the terms of the GNU General Public License as published by the Free Software
Foundation, either version 3 of the License, or (at your option) any later version.

This program is distributed in the hope that it will be useful, but WITHOUT ANY
WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A
PARTICULAR PURPOSE. See the GNU General Public License for more details.
```

### 名称与标识不在授权范围内

GPL-3.0 授权的是**代码**，`Tsuru Launcher` 这个名称和 logo 不随之授权。

Fork 或再分发时请**换名换标识**，并明确说明**这不是官方版本、与原作者无关联** ——
不要让人误以为发布的是官方版。

---

<div align="right">

**林忆知遥**

</div>

