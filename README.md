# Video Rename Tool

视频文件批量重命名工具 - Windows 桌面应用

## 功能特性

- **智能命名模板**：支持 \{name}\, \{ext}\, \{size}\, \{resolution}\, \{duration}\ 等变量
- **自定义字段**：用户可自由组合命名格式
- **预览图选择**：支持从视频中精确选择封面帧
- **批量处理**：一次性重命名多个视频文件
- **主题切换**：支持日间/夜间模式

## 系统要求

- Windows 10/11
- .NET 8.0 Runtime（使用便携包则无需安装）
- ffmpeg（用于视频处理，便携包已内置）

## 下载

### 便携包（推荐）

解压即用，无需安装 .NET 运行时。

- **大小**: 约 70 MB
- **运行**: 解压后双击 \VideoRename.exe\

## 构建指南

### 前置条件

1. 安装 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
2. 安装 ffmpeg 并确保在 PATH 中

### 编译步骤

``` powershell
# 克隆仓库
git clone https://github.com/Acw0614/video-rename.git
cd video-rename-dev

# 还原依赖
dotnet restore

# 编译项目
dotnet build --configuration Release

# 运行测试
dotnet test
```

### 发布（依赖运行时）

``` powershell
dotnet publish --configuration Release --output ./publish
```

### 便携包（自包含，无需安装 .NET 运行时）

``` powershell
# 生成自包含的便携包（win-x64）
dotnet publish --configuration Release --runtime win-x64 --self-contained true --output ./publish-portable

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
├── src/                      # 源代码
│   ├── Core/                 # 核心逻辑
│   │   ├── AppBootstrap.cs   # 应用启动
│   │   ├── Config.cs         # 配置管理
│   │   ├── TemplateTokens.cs # 命名模板变量
│   │   └── ...
│   ├── UI/                   # 用户界面
│   │   ├── MainForm.cs       # 主窗口
│   │   ├── FramePickForm.cs  # 选帧封面
│   │   └── ...
│   └── Properties/           # 程序集属性
├── tests/                    # 测试项目
├── README.md                 # 项目说明
└── VideoRename.sln           # 解决方案文件
```

## 使用说明

### 命名模板变量

| 变量 | 说明 | 示例 |
|------|------|------|
| \{name}\ | 原文件名 | \我的视频\ |
| \{ext}\ | 文件扩展名 | \.mp4\ |
| \{size}\ | 文件大小 | \1.1GB\ |
| \{resolution}\ | 分辨率/清晰度 | \1080p\, \QHD\ |
| \{duration}\ | 视频时长 | \5m12s\ |

### 默认模板

\{size}-{resolution}-{duration}\ → \1.1GB-1080p-5m12s\

## 开发说明

### 键盘快捷键（选帧封面）

- \←\ / \→\：±5 秒
- \↑\ / \↓\：±0.1 秒
- 焦点在时间输入框内时，方向键用于调整当前字段值

### 实时预览

拖动滑轨时会生成实时预览（15fps，320px 宽度），停止拖动后生成高质量预览。

## License

MIT
