# Video Rename Tool

视频文件批量重命名工具 - Windows 桌面应用

## 功能特性

- **智能命名模板**：支持大小、清晰度P、清晰度等级、时长、年月日等字段
- **自定义字段**：用户可通过菜单选择字段插入命名栏，支持拖拽排序
- **预览图选择**：支持从视频中精确选择封面帧，拖动滑轨实时预览
- **批量处理**：一次性重命名多个视频文件
- **主题切换**：支持日间/夜间模式
- **右键菜单**：可将视频重命名加入文件夹右键菜单，批量处理

## 系统要求

- Windows 10/11
- .NET 8.0 Runtime（使用便携包则无需安装）
- ffmpeg（用于视频处理，便携包已内置）

## 下载

### 便携包（推荐）

解压即用，无需安装 .NET 运行时。

- **大小**: 约 70 MB
- **运行**: 解压后双击 VideoRename.exe

## 构建指南

### 前置条件

1. 安装 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
2. 安装 ffmpeg 并确保在 PATH 中

### 编译步骤

```powershell
# 克隆仓库
git clone https://github.com/Acw0614/video-rename.git
cd video-rename-dev

# 还原依赖
dotnet restore

# 编译项目
dotnet build --configuration Debug

# 运行测试
dotnet test
```

编译产物位置：`src/VideoRename/bin/Debug/net8.0-windows/VideoRename.exe`

### 便携包（自包含，无需安装 .NET 运行时）

```powershell
# 生成自包含的便携包（win-x64）
dotnet publish src/VideoRename/VideoRename.csproj --configuration Release --runtime win-x64 --self-contained true --output ./publish-portable

# 打包为 ZIP
Compress-Archive -Path ./publish-portable/* -DestinationPath VideoRename-Portable-win-x64.zip
```

便携包特点：
- 无需预先安装 .NET 8 运行时
- 解压即可运行
- 文件大小约 70 MB（压缩后）

## 项目结构

```
video-rename-dev/
├── src/
│   └── VideoRename/           # 主工程（工程文件与源码放在同一目录）
│       ├── VideoRename.csproj # 工程文件：决定"哪些文件属于这个程序"
│       ├── Core/              # 核心逻辑
│       │   ├── Config.cs         # 配置管理
│       │   ├── Media.cs          # 媒体处理（封面、缩略图）
│       │   ├── MediaMetadata.cs  # ffprobe 元数据读取
│       │   ├── MediaNaming.cs    # 命名模板引擎
│       │   ├── RenameService.cs  # 重命名服务
│       │   ├── SilentRunner.cs   # 右键静默处理
│       │   ├── ContextMenus.cs   # 右键菜单注册
│       │   ├── TemplateTokens.cs # 命名模板变量
│       │   ├── FileOperations.cs # 文件操作
│       │   └── Logging/Logger.cs # 日志
│       ├── UI/                # 用户界面
│       │   ├── MainForm.cs        # 主窗口（字段、生命周期、状态、配置）
│       │   ├── MainForm.Layout.cs # 界面搭建与布局
│       │   ├── MainForm.Cards.cs  # 卡片列表与缩略图
│       │   ├── MainForm.Run.cs    # 批量执行、选帧封面、重命名
│       │   ├── FramePickForm.cs   # 选帧封面
│       │   ├── TemplateEditor.cs  # 模板编辑器
│       │   ├── ConfigForm.cs      # 设置页面
│       │   └── ...
│       └── Properties/        # 程序集属性
├── tests/                     # 测试项目
├── .github/workflows/ci.yml   # 每次 push 自动编译 + 跑测试
├── README.md
└── VideoRename.sln
```

> 主工程放在 `src/VideoRename/` 而不是仓库根：**工程文件（`.csproj`）所在的目录就是编译器的扫描范围**。
> 放在仓库根时会把 `tests/` 里的测试代码一起卷进主程序，只能靠 `Compile Remove` 手工排除；
> 放进 `src/VideoRename/` 后 `tests/` 自然落在范围之外，那行补丁就不需要了。

## 使用说明

### 命名字段

| 字段 | 说明 | 示例 |
|------|------|------|
| 大小 | 文件大小 | 1.1GB |
| 清晰度P | 清晰度P | 1080p、1440p |
| 清晰度等级 | 清晰度等级 | FHD、QHD、4K |
| 时长 | 视频时长 | 5m12s |
| 年月日 | 当前日期 | 20260913 |

### 默认模板

大小-清晰度P-时长 → 原名【1.1GB-1440p-5m12s】.mp4

不含原名字段时，生成的内容会以【】附加到原文件名后。

### 键盘快捷键（选帧封面）

- 焦点在时间框外：←/→ ±5秒，↑/↓ ±0.1秒
- 焦点在时间框内：方向键调整当前字段值

## License

MIT