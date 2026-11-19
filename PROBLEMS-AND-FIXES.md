# VideoRename 开发问题汇总与根因分析

> 本文档记录了 v1.0.0 到 v1.1.0 期间发现并修复的所有关键问题、根因分析和修复方案，
> 供后续开发者和代码审查参考。

---

## 一、重命名失败但显示成功

**现象**: 点击"开始处理"后，UI 显示"已重命名"，但文件实际没有改名。

**根因链**（三层叠加）：

1. `FileOperations.ReplaceWithRetry` 内部无条件调用 `File.SetAttributes(destination, FileAttributes.Normal)`。
   当目标路径是新文件名（尚不存在）时，`SetAttributes` 抛出 `FileNotFoundException`。
   异常被 `catch` 吞掉，循环重试 3 次全部失败，方法返回 `false`。

2. `RenameService.ProcessFile` 调用 `ReplaceWithRetry` 后没有检查返回值，直接 `return new RenameResult { ok = true }`。
   即使文件移动失败，服务层仍然报告成功。

3. `MediaNaming.BuildNewName` 的前缀清洗只处理 `[...]` 和 `【...】`，不处理末尾省略号 `...`。
   文件名带 `...` 后缀时，再次处理会残留旧前缀。

**修复**:

- `FileOperations.cs`: `File.SetAttributes` 加 `if (File.Exists(destination))` 守卫，目标不存在时跳过。
- `RenameService.cs`: 检查 `ReplaceWithRetry` 返回值，失败时返回 `ok = false` 并写入错误日志。
- `MediaNaming.cs`: 增加 `Regex.Replace` 清理末尾省略号。

---

## 二、清空配置封面后右键仍用旧封面

**现象**: 在模板设置中清空"默认封面图片"，保存后右键文件夹处理视频，封面仍然被替换为之前设置的图片。

**根因**: `SilentRunner.Process` 扫描文件夹时，将所有图片文件加入 `images` 列表。
即使 `config.CoverImage` 为空，只要文件夹内存在任意图片（如截图、缩略图），
就会取第一张作为封面使用，完全无视用户的清空操作。

```csharp
// 旧逻辑（错误）
if (Directory.Exists(p))
    foreach (string f in Directory.EnumerateFiles(p, "*.*", ...))
    {
        if (Media.IMAGE_EXT.Contains(ext)) images.Add(f);  // 自动拾取
    }
```

**修复**: `SilentRunner.cs` 移除文件夹扫描中的图片拾取逻辑。
只使用两种封面来源（优先级从高到低）：
1. 命令行参数中显式传入的图片文件（图标拖拽场景）
2. `config.CoverImage` 中配置的默认封面（右键静默处理场景）

---

## 三、图标拖拽图片+视频到 exe，封面不更新

**现象**: 将视频和图片一起拖拽到 VideoRename.exe 图标上，视频封面没有更新。

**根因**: 问题二修复时把 `SilentRunner` 的图片拾取逻辑整体删除了，
包括从命令行参数中识别图片的部分。导致即使用户显式传入图片参数，
`images` 列表始终为空，封面不会被应用。

```csharp
// 问题二的修复（过度）
else
{
    string ext = Path.GetExtension(p).ToLower();
    if (Media.VIDEO_EXT.Contains(ext)) videos.Add(p);
    // 图片分支被完全删除了
}
```

**修复**: 恢复从参数中识别图片的逻辑，保留"不扫描文件夹"的修复。

```csharp
else
{
    string ext = Path.GetExtension(p).ToLower();
    if (Media.VIDEO_EXT.Contains(ext)) videos.Add(p);
    else if (Media.IMAGE_EXT.Contains(ext)) images.Add(p);  // 恢复
}
```

**经验教训**: 修 bug 时要区分"错误来源"和"正确来源"。
文件夹自动扫描是错误的（不可控），但用户显式传入的参数是正确的（可控）。

---

## 四、UI 模式不使用配置封面

**现象**: 在设置中配置了默认封面，但通过 UI 拖入视频后点"开始处理"，封面没有被应用。

**根因**: `MainForm.RunAll` 只检查 `items` 列表中是否有图片对象（`isImage = true`）。
配置中的默认封面（`config.CoverImage`）只被 `SilentRunner` 使用，UI 流程完全忽略。

**修复**: `RunAll` 增加配置封面回退：如果 `items` 中没有图片，但 `config.CoverImage` 存在且文件有效，则使用它。

```csharp
if (!coverMode && config.CoverImage.Length > 0 && File.Exists(config.CoverImage))
{
    coverMode = true;
    images.Add(config.CoverImage);
}
```

### 4.1 模板页仍显示已被删除的默认封面路径（2026-10-09）

**现象**: 默认封面的源文件已经删掉了，模板设置页的封面框里还显示着那条路径 —— 用户会以为
这个封面还在生效。

**根因**: `ConfigForm` 是**照原样回显** `currentCover` 的，没有任何存在性检查。
而运行时两处入口（`MainForm.Run` / `SilentRunner`）都靠 `File.Exists` 兜底 ——
也就是"界面上显示有封面，实际一个都不会被应用"。同一个规则，界面和运行时口径不一致。

**修复**: 构造时文件不存在就当没设过：框内留空，并用灰字占位提示「原封面文件已不存在，已清空」。

**回归测试**: `ConfigFormCoverTests`（3 个）：文件已删 → 框为空且有提示；文件还在 → 照常显示路径；
从没设过 → 空框且不提示（避免把"没设过"也当成"被删了"来提示）。

---

## 五、源码结构问题

### 5.1 Media.cs 职责过载

**现象**: `Media.cs` 单文件 422 行，同时负责 ffprobe 解析、命名模板生成、
Shell 元数据读取、封面写入、临时文件清理，违反单一职责原则。

**修复**: 拆分为五个职责明确的类：

| 新文件 | 职责 |
|--------|------|
| `MediaMetadata.cs` | ffprobe 元数据读取（分辨率、时长、流映射） |
| `MediaNaming.cs` | 命名模板解析与文件名生成 |
| `ShellMetadataReader.cs` | Windows Shell COM 元数据读取 |
| `CoverService.cs` | 封面写入/恢复的公共接口 |
| `RenameService.cs` | 重命名完整流程（封面+改名+校验） |

`Media.cs` 保留 ffmpeg 调用、缩略图生成和临时文件清理。

### 5.2 Thread 模型过时

**现象**: 使用 `new Thread() + BeginInvoke()` 的旧模式，难以测试和取消。

**修复**: 全部迁移为 `Task.Run()`，UI 切换统一封装为 `UiThread.InvokeAsync()`。
新增 `UiThread.cs` 集中管理 UI 线程调用，消除散落的 `BeginInvoke`。

### 5.3 无日志系统

**现象**: 重命名、静默处理、右键菜单全链路无日志，问题排查只能靠猜。

**修复**: 新增 `Logging/Logger.cs`，覆盖：
- `RenameService`: 模板、生成名称、成功/失败路径
- `SilentRunner`: 输入参数、视频/图片计数、封面来源
- `Program`: 静默模式入口
- `ContextMenus`: 注册表写入
- `MainForm`: 缩略图生成

日志输出到 exe 同目录 `VideoRename.log`。

---

## 六、工程基础设施问题

### 6.1 便携包缺少 ffmpeg

**现象**: README 声称"便携包已内置 ffmpeg"，但实际发布的 72MB 包不含 ffmpeg，用户解压后无法运行。

**修复**: 发布流程增加 ffmpeg/ffprobe 复制步骤，便携包更新为 142.6MB（含 .NET 自包含运行时 + ffmpeg）。

**复发与根治（2026-11-08）**: 事后 `artifacts/packages/` 里又出现两个 64.6MB 的 zip，同样不含 ffmpeg——靠人肉"记得复制"不可靠。现改为仓库根的 `build-portable.ps1` 一键构建：publish 单文件 → 自动复制 ffmpeg/ffprobe → 打包 → **逐项断言**包内必有 VideoRename.exe/ffmpeg.exe/ffprobe.exe，缺一个构建直接失败，并输出 zip 大小与 SHA256。CI 另加 publish 冒烟步（CI 无 ffmpeg，只验 exe 产出）。

### 6.2 构建产物污染仓库

**现象**: `publish-portable/`、`bin/Release/`、`tests/*/bin|obj/`、`obj/` 等目录残留在工作区。

**修复**: `.gitignore` 已覆盖所有构建输出目录；发布后手动清理。

### 6.3 README 与代码不同步

**现象**: README 仍引用已移除的 `{name}` 字段和 `AppBootstrap.cs` 等过时结构。

**修复**: README 更新为当前字段列表和项目结构。

---

## 七、输入时间后预览不更新（占位帧吃掉了请求号）

**现象**: 在选帧窗口的时间输入栏里键入时间，预览图一直不变；必须在输入栏外点一下（失焦）才更新。

**根因**: 预览用"请求号"做过期保护（`ShowPreviewImage` 只画比"已显示请求号"更新的帧）。
同一次请求会先后发两张图：先用缓存里最近的旧帧顶上（占位），随后才是真正生成的那一帧。
占位帧也被记成"已显示"，于是**同号的真帧到达时被判过期丢弃** —— 界面停在旧帧上不动。
失焦会另起一个新请求号，而新请求刚好命中缓存里的精确帧，所以看起来"点一下就好了"。

**为什么旧测试没抓到**: 旧测试直接调用控件内部方法 `AdjustCurrentSegment`（绕过了打字这条链路），
且连续调整 20 次 —— 后续请求的"最近缓存帧"恰好已经是正确的那一帧，把问题盖住了。

**修复**: 占位帧只画、不推进"已显示请求号"（`ShowPreviewImage(..., placeholder: true)`）。

**回归测试**: `FramePickFormTypingTests.TypingTime_UpdatesPreviewWithoutLeavingTheField`
—— 走真实键盘消息（`WM_CHAR`），并且只敲一次键；直接调控件方法会绕过整条链路，测试会假绿。

---

## 八、经验总结

| 教训 | 对应问题 |
|------|----------|
| 检查每个外部调用的返回值，不要假设成功 | 问题一 |
| 修 bug 要区分"错误来源"和"正确来源"，不要一刀切 | 问题三 |
| 配置项应该在所有入口生效，不要只在一个路径中读取 | 问题四 |
| 单文件超过 300 行就该考虑拆分 | 问题五 |
| 文档要和代码同步更新，否则会误导用户 | 问题六 |
| 发布前确认 README 承诺的功能实际可用 | 问题六.1 |
| 测试要走在用户真实经过的那条链路上（真实输入消息），否则会假绿 | 问题七 |