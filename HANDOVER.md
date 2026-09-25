# 交接文档

## 当前状态

### 编译版本
- 位置：`src\VideoRename\bin\Debug\net8.0-windows\VideoRename.exe`（2026-09-25 21:38 起，
  主工程已搬进 `src/VideoRename/`，**旧路径 `bin\Debug\net8.0-windows\` 是搬迁前的残留**）
- 时间戳：2026/9/25 21:38
- **59 个测试全部通过**，零回归；全套跑完约 18 秒（本轮大改前是 53 秒）

### GitHub 状态
- **已全部推送**（2026-09-25 22:10）。远端 `master` = `52937b8`
- **CI 首次运行：绿**（run `36145718326`，job `build-and-test` 用时 1m32s）
  —— 意义：59 个测试（含两个需要真实窗口的界面测试）在**全新的干净 Windows 机器**上
  从零跑通，说明测试套件不依赖本机的任何特殊环境。
- 本轮提交列表：
  - `52937b8` ci: 加入 GitHub Actions 工作流（编译 + 跑测试）
  - `606064c` docs: 同步 README 与 HANDOVER
  - `37165a0` 工程改造：测试提速与补测、清死代码、拆 MainForm、修封面与卡片、主工程移入 `src/VideoRename/`
  - `2e70a1e` 修复 MKV 封面写入：-attach 模式移除多余的 -map 1:v:0
  - `8607832` 修复封面写入：关闭 stdout 捕获避免阻塞
  - `9731e63` 修复 MKV 封面写入：使用 -attach 替代 -disposition
  - `35262f4` 修复 MKV 封面写入和临时文件清理问题

#### ⚠️ 给下一个维护者：推 CI 文件需要额外权限

`.github/workflows/` 下的文件，**用令牌推送时要求令牌带 `workflow` 权限**，否则 GitHub 直接拒绝：
```
refusing to allow an OAuth App to create or update workflow `.github/workflows/ci.yml` without `workflow` scope
```
本机 `gh` 令牌原本只有 `gist / read:org / repo`。补权限：
```
gh auth refresh -h github.com -s workflow
```
**两个坑**（都实际踩过）：
1. **`gh` 不读 git 的代理配置**。git 已配 `http.proxy=127.0.0.1:7890` 所以推送正常，
   但 `gh` 直连 `github.com` 会超时（`wsarecv: … did not properly respond`）。
   跑 gh 必须显式给代理：`HTTPS_PROXY=http://127.0.0.1:7890 HTTP_PROXY=http://127.0.0.1:7890 gh …`
   （注意 `api.github.com` 正好相反：直连通、走代理 403。要用目标域名测。）
2. **浏览器残留标签页会让授权失败**：`gh` 每次生成新的一次性代码，若在**上一次的设备激活
   标签页**上点"继续"，授权的是**旧代码**，新起的 gh 进程永远收不到令牌
   （表现为任务一直挂着、`gh auth status` 的 scopes 不变）。
   给用户 `https://github.com/login/device?user_code=<新代码>` 这样的**预填链接**最稳。

补完权限后，推送要用带该权限的凭据（本机 git 存的那份可能仍是旧的）：
```
git -c credential.helper= -c 'credential.helper=!gh auth git-credential' push origin master
```

#### 已知小瑕疵（不影响功能）

- CI 的 annotation 提示 `actions/checkout@v4`、`actions/setup-dotnet@v4` 依赖的 Node 20
  已被 GitHub 标记为弃用（当前被强制跑在 Node 24 上）。暂时只是警告，
  将来若失效，把版本号升到 `@v5` 即可。

---

## 本轮工程改动（2026-09-25 傍晚）：纯工程向，不改变任何功能行为

### 1. 测试不再假装启动 ffmpeg

旧做法是给测试生成 `.cmd` + PowerShell 假脚本、改 `PATH`、再写两个假的 `.exe` 桩。
两个问题：每次工具调用都要一次 PowerShell 冷启动（约 1 秒）；那两个 `.exe` 桩其实是文本文件，
`UseShellExecute=false` 下根本执行不了 —— 实测没有任何测试用它，是死重量。

现在改成给进程调用留一个注入点：

- `src/Core/MediaProcessRunner.cs` 拆成 `IMediaProcessRunner`（抽象）/
  `MediaProcessRunner.Current`（生产默认指向真实实现）/ `RealMediaProcessRunner`
  （原来的代码原样搬进来，起子进程、管超时与取消）。
  **所有调用点的写法不变**，只有测试替换 `Current`。
- `tests/VideoRename.Tests/TestTools.cs` 用 `FakeMediaProcessRunner` 顶掉它：
  ffprobe 读 `<视频>.json` 吐 stdout，ffmpeg 记日志并"生成"输出文件。
  不再需要 PowerShell / `.cmd` / 改 PATH / 假 exe。两个工具路径现在只是
  `ffprobe.stub` / `ffmpeg.stub`（`MediaNaming` 会 `File.Exists` 检查，所以必须是真实文件）。
- `MediaProcessRunnerTests` 仍然测真实实现（stdout/stderr 捕获、超时杀进程、取消杀进程），
  所以"真的起进程"这条路径没失去覆盖。

### 2. 有一个用例曾独占 17 秒

`SetCover_FileLocked_ReturnsFalse` 会走 `ReplaceWithRetry`，生产节奏是 19 × 750ms ≈ 14 秒。
`FileOperations` 加了 `internal static int? RetryDelayMsOverride`（生产代码不动它），
测试设成 1ms。该用例 17s → 0.5s。

合计：**全套 53 秒 → 11 秒**，最慢的单个测试 17s → 0.54s。

### 3. 核心业务补上测试（原来一条都没有）

`RenameService.ProcessFile`（改名 + 套封面）之前完全没有覆盖，原因是它没法注入工具路径。
补齐注入点（3 个签名加可选参数，默认 null 时走原逻辑）：

- `RenameService.ProcessFile(..., string ffprobeOverride = null, string ffmpegOverride = null)`
- `MediaNaming.BuildNewName(file, template, out skipMsg, string ffprobeOverride = null)`
- `Media.BuildNewName(...)` 同上

新增 `tests/VideoRename.Tests/RenameServiceTests.cs`（5 个测试）：成功改名+套封面、
封面写入失败、目标名已存在、模板产出的名字没变、路径为空。

### 4. 清死代码与重复

- 删 `src/UI/ToggleButton.cs`（67 行，全仓库零引用）
- 删 `MainForm.InitContextButton()`（空方法，被调用两次纯属摆设）
- 删 `Media` 门面 4 个死成员：`CountVideoStreams` / `CountStreams` / `ReadDurFfprobe`
  / `DEFAULT_TEMPLATE`（最后这个与 `TemplateTokens.DEFAULT_TEMPLATE` 重复，是第二个真相源），
  以及 `MediaMetadata` 里对应的实现、没人走门面的 `ReadShellInfo`
- 删 `Media`/`MainForm` 里 4 个纯转发函数（`formatSize` `FormatDur` `SimplifyRes` `FindTool`），
  调用点直接写 `Media.*`
- 删 `src/Core/CoverService.cs`（13 行纯转发，且重复声明了 `ExtractFrameHandler` 委托）；
  3 处调用点改成直接调 `Media.SetCover`

### 5. CI

新增 `.github/workflows/ci.yml`：`windows-latest` + `setup-dotnet 8.0.x` +
`dotnet restore / build / test`，带依赖缓存；同一分支新 push 会自动取消上一次。
推到 GitHub 后即生效。

### 6. 空 catch 的清理（48 → 37，只补该补的）

把全仓 48 处空 `catch` 逐条看过，分成两类：

**补了日志的 9 处**（这些会掩盖用户能看到的现象，之前查不出原因）：

| 文件:位置 | 原来会掩盖什么 |
|---|---|
| `MainForm.cs` 卡片状态刷新失败 | 界面信息不更新，像"卡住" |
| `MainForm.cs` `UpdateStatus` 刷新失败 | 同上 |
| `MainForm.cs` `SetRunButtonState` 失败 | 按钮不恢复，像"点了没反应" |
| `FramePickForm.cs` 点预览图打开播放器失败 | 点了没反应 |
| `FramePickForm.cs` 预览图刷新失败 | 预览停在旧图 |
| `FramePickForm.cs` 占位预览刷新失败 | 拖动时预览空白 |
| `FramePickForm.cs` 占位帧解码失败 | 同上 |
| `FramePickForm.cs` 预览帧任务异常 | 预览图不出来 |
| `FramePickForm.cs` `PreviewFrameAsync` 整体异常 | 同上，且完全无痕迹 |

（最初补了 11 处，其中"建缩略图缓存目录""读缓存缩略图"两处随后随缓存代码一起删掉，见第 7 条。）

**有意保留静默的 37 处**，都是"失败了也无所谓"的场景，加日志只会变噪音：
释放 `Image` / `Bitmap`、取消已经结束的 `CancellationTokenSource`、
`Process.Kill` 失败、删除临时文件失败、`catch (OperationCanceledException)`（正常取消）、
`Program.cs` 里 DPI/前置窗口这类尽力而为的调用。

判断标准：**失败会不会让用户看到一个错误的状态却没有别的信号？**
会 → 补日志；不会 → 保持静默。

（本条第 7 条改动又去掉 1 处、新增 1 处空 catch，所以当前仍是 37 处。）

### 7. 去掉缩略图磁盘缓存（这是用户指出来的）

原来卡片缩略图会写到 `%TEMP%\video-rename-thumbs\<md5(路径+大小)>.jpg` 当缓存。
问题在于**缓存键是「完整路径 + 文件大小」，而这个程序的主要动作就是改名** ——
名字一变键就变，旧条目永远不可能再被命中。实测本机上那个目录已经攒了
60 个文件 / 632KB，跨两天，全是再也不会被读到的垃圾；而且 `CleanStaleTempFiles`
只清 `vc_tmp_*` / `vframe_*` / `vc_cover_*`，**从来没管过它**。

改动：
- `MainForm.StartThumb` 不再算缓存键、不建目录、不读缓存；改为每次生成到一个
  `vthumb_<guid>.jpg` 临时文件，读完立刻删掉。
- 连带删掉已经没意义的 `ThumbHash()`、`thumbBusy` 并发字典（它原本是防止两个任务
  写同一个缓存文件）、`StartThumb` 的 `force` 参数（没有缓存就没有"强制重生成"这回事）
  以及 4 处 `force: true` 调用点，和 `using System.Collections.Concurrent;`。
- `Media.CleanStaleTempFiles` 增加清理 `vthumb_*.jpg`，防程序中途崩溃留下残文件。
- 本机上已存在的旧目录（632KB）**已手动删除**。
  没有为它写"升级时自动清理"的代码 —— 那是为了一个一次性场景给产品加递归删除逻辑，
  不值得，新装的机器根本不会有这个目录。

代码量：`MainForm.cs` 净减约 40 行（129 行改动里大半是删除）。

### 8. 拆开 MainForm（1421 行 → 4 个文件，最大 501 行）

**做法：纯"搬"不"改"** —— 同一个类拆成 partial，方法体一个字没动，只是按职责分文件。
这样行为等价性是可以证明的，不依赖"我觉得没事"。

| 文件 | 内容 | 行数 |
|---|---|---|
| `MainForm.cs` | 字段、构造函数、生命周期、状态与主题、配置、右键菜单、帮助/赞助/设置对话框 | 251 |
| `MainForm.Layout.cs` | 界面构建（标题栏/拖放区/工具栏/底栏）、布局、拖放与滚动事件 | 501 |
| `MainForm.Cards.cs` | 卡片列表增删、缩略图、导入入口、卡片状态刷新 | 357 |
| `MainForm.Run.cs` | 批量执行、封面还原、选帧封面、抽帧、重命名 | 413 |

拆分用了脚本按语法边界搬（不是手抄），拆完做了三层校验：

1. **编译**：0 警告 0 错误。
2. **行级比对**：把原文件和 4 个新文件的"可执行行"各自做成多重集相减 ——
   必须无丢失、无重复。**这一步抓到了唯一的差异**：一个
   `SetupContextMenu(bool)` 方法掉了。查证后它全仓库无人调用（死代码），
   所以按死代码处理，没有放回去；除此之外零丢失零重复。
3. **字段初始化顺序**：partial 拆分有个坑 —— 分散在不同文件里的字段，
   初始化顺序由编译器决定，可能变。本类只有两个带初始化的实例字段
   （都是独立的 `new List<...>()`），且字段块整块留在 `MainForm.cs` 没动，
   所以顺序与原来完全一致，不存在这个风险。

**没验证的部分**：界面本身（这块代码零测试覆盖）。逻辑上等价，但"点下去有没有反应"
只能靠人点一遍，见下面待办。

（拆分前的 `MainForm.cs` 留了一份在 `%TEMP%\vrsplit\MainForm.cs.backup`，
确认没问题后可直接删。）

### 9. 封面统一成 JPEG（用户决定）+ 临时文件不落到视频目录

**用户的决定**：「程序自己从视频里抽一帧当封面时，往视频文件里塞的那张图用 jpg 即可」。

改动：`FramePickForm` 新增 `BuildCoverJpegArgs()`（`-f image2pipe -vcodec mjpeg
-vf "format=yuvj420p" -q:v 2`），`ExtractHighQualityFrameAsync` 改用它。
`BuildFrameExtractArgs`（PNG 版）**保持不动**，继续给拖动预览用 ——
预览要无损、不涉及 YUV 范围问题，而且永远不会被写进文件。

实测（拿用户那个真实 1920x1080 封面做的对比）：

| 格式 | 体积 |
|---|---|
| PNG（旧，选帧封面用的） | 1,094,757 字节（1.04 MB） |
| **JPEG q2（新，最高质量）** | **187,741 字节（183 KB）= PNG 的 17%** |
| JPEG q5 | 111,866 字节 |

即**每个视频少约 900KB**。端到端验证过：新参数产出的确是 JPEG（魔数 `ffd8ff`），
`-attach` 进 MKV 后 `mjpeg / 640x360 / attached_pic=1`，封面能正常解出来。
加上"一键还原封面"原本就是 JPEG —— 两条路现在都塞 JPEG，格式一致了。

**⚠️ 这里我犯过一个错，被测试当场抓住**：我顺手加"清理视频目录里的临时文件"时，
直接复用了 `CleanStaleTempFiles` —— 它还会删 `vc_cover_*.jpg`，而测试正好把封面图
放在视频目录里，于是封面被提前删掉、MIME 判定退化，`SetCover_MkvPngBytesNamedJpg_DeclaresPngMime`
立刻红了。改成专用方法 `CleanStaleTempVideoFiles()`：**只清 `vc_tmp_*`，且只清 10 分钟以前的**
（避免删掉另一个还在进行的操作的临时文件）。

**关于「会不会在文件夹里多出一张图」**（用户明确介意）：
- 抽出来的封面图只写到 `%TEMP%`，塞进视频后即删，**视频目录里不会出现图片文件**。
- 只有操作那几秒内会在视频目录里出现一个中间产物 `vc_tmp_<随机>.mkv`（不是图片），
  替换完成后立刻删除。**它必须放在视频目录**：同盘改名是瞬时的，
  放 `%TEMP%`（可能在另一个盘）会退化成复制整个文件（用户视频在 E:、TEMP 在 C:）。
- 万一程序中途崩溃留下 `vc_tmp_*`，下次对同一目录操作时会自动清掉（见上）。

### 10. 图片卡片的「播放三角标」（用户验收时发现，属历史遗留）

**用户的报告**：「图片在视频列表里也被标记上播放三角标了」。

**先定性**：这是**历史遗留，不是本轮改出来的**。`src/UI/CardControl.cs` 本轮此前完全没动过，
那段代码来自提交 `b337e92`。它是一处**没被剥干净的"视频专属外观"**：卡片模板是按视频做的，
图片复用了同一个模板，但只挡了功能、没挡外观。

`Thumb_Paint` 里原本分两个分支：视频画「深色圆底 + 白三角」，图片画「金色裸三角」。
**作者本意（经用户确认）**：那个三角标只是**视频**的图例 —— 示意"点击缩略图可以呼出播放器播放"。
**图片分支画三角纯属实现错误，不是设计意图** —— 卡片模板按视频做的，
图片复用模板时只挡了功能、没挡外观。

后果很硬：三角的形状**看上去就是个播放键**，而 `Play()` 对图片直接 `return`
—— 是个**按下去什么都不会发生的假按钮**，正好把视频图例的语义（"点击可播放"）反着传达了。

**同类缺陷一共三处，一次性修掉**（都在 `CardControl.cs`）：

| # | 位置 | 问题 |
|---|---|---|
| 1 | `Thumb_Paint` | 图片卡片画金色播放三角（用户报告的那处）→ **不画** |
| 2 | 缩略图 tooltip | 对图片也提示"点击播放视频" → 图片改提示"封面图片" |
| 3 | 缩略图 `Cursor` | 对图片也是手型（暗示可点）→ 图片改箭头 |
| 4 | `btnFrame.Visible` | 图片卡片上的「选帧封面」是死按钮（`Click` 里 `if (!isImage)` 直接跳过，且这是唯一入口）→ **不显示** |

**没有改任何功能行为**：只是撤掉"看起来能点、点了没反应"的承诺。视频卡片的外观与行为完全不变。

**⚠️ 给下一个维护者：不要给三角标单独加点击逻辑。** 三角是**画在缩略图面板内部**的
（`Thumb_Paint` 是 `thumb` 这个 `Panel` 的 `Paint` 事件），**没有独立的点击目标**。
"点缩略图弹默认播放器"是**既有行为**，实现在 `CardControl.cs:69`
（`thumb.Click += delegate { cardControl.Play(owner); }` → `Play()` 用
`UseShellExecute = true` 打开系统默认播放器），来自提交 `b337e92`，
**本轮没有碰过这两行**。点缩略图任意位置（含三角）都触发同一个处理器 ——
三角纯粹是"这里是视频、能点开"的**图例**。

**回归测试**：新增 `tests/VideoRename.Tests/CardControlBadgeTests.cs`（3 个）。
缩略图是画出来的，没法直接断言，所以把 `Thumb_Paint` 渲染到一张位图上、
数中心区域的「亮像素」和「金色像素」。含**反向断言**：视频卡片的播放标必须还在
—— 防止"一刀切全关掉"也被算作通过。

**测试有效性已验证**：把旧画法临时放回去，测试立刻失败并报出
`图片卡片的缩略图上出现了金色三角标（137 个像素）`；恢复后通过。

`dotnet test`：**59 个全过**（56 + 3），编译 0 警告 0 错误。

**待用户目视确认**（一次就够，不涉及逻辑）：
1. 拖一个视频 + 一张图片进列表 → **图片卡片的缩略图上没有三角标**；视频卡片**仍有**播放标
2. 鼠标悬停在图片缩略图上 → 提示是「封面图片」、光标是箭头；视频缩略图仍是「点击播放视频」+ 手型
3. 图片卡片上**没有**「选帧封面」按钮，只有「移除」；视频卡片两个按钮都在

### 11. 主工程搬进 `src/VideoRename/`（用户授权后执行）

用户明确授权（"我重新建快捷方式即可" + "你推荐怎么放就怎么放"）。

**为什么搬**：工程文件（`.csproj`）所在的目录**就是编译器的扫描范围**。
放在仓库根时扫描范围是**整个仓库**，会把 `tests/` 的测试代码一起算进主程序，
只能靠 `<Compile Remove="tests\**" />` 手工排除（一张要长期维护的排除名单）。
搬进 `src/VideoRename/` 后 `tests/` 自然落在范围外，**那两行补丁已删除**，
编译 0 警告 0 错误，并验证主程序 DLL 里不再出现任何测试类型名
（`CardControlBadgeTests` / `RenameServiceTests` / `xunit` / `TestTools` 全部为「没有」）。

**做了什么**：
- `git mv` / `mv`：`VideoRename.csproj` 与 `src/{Core,UI,Properties}` → `src/VideoRename/`
- 同步更新 `VideoRename.sln` 的项目路径、`tests/.../VideoRename.Tests.csproj` 的 `ProjectReference`
- 删除 `src/VideoRename/VideoRename.csproj` 里的 `<Compile Remove="tests\**" />` 与 `obj\**`
- README 的项目结构、便携包 `dotnet publish` 命令改为显式指向新 csproj 路径

**⚠️ 连带影响（这是搬目录真正的代价）**：
1. **exe 路径变了** → 用户指向旧 exe 的快捷方式需要重建。
   已代为处理：桌面上的 `VideoRename.exe - 快捷方式.lnk` 的**目标路径与工作目录**
   都改到新位置，图标设置保持原样（`IconLocation = ,0`，即沿用 exe 自身图标）。
   原快捷方式已备份到 `%TEMP%\vrprobe\shortcut-backup.lnk`，需要时可还原。
   另外排查过任务栏固定项 / 用户与全体用户的开始菜单，**没有**其它 VideoRename 快捷方式。
2. **设置文件跟着 exe 走**：`Config.ConfigPath = AppContext.BaseDirectory + "config.json"`，
   即 `config.json` 就在 exe 旁边。**已把旧目录的 config.json 复制到新输出目录**，
   所以用户的设置（命名模板 / 封面图 / 夜间模式）不会看起来被重置。
   日志 `VideoRename.log` 同理落在 exe 旁边。
3. **右键菜单注册项里写死了 exe 绝对路径** → 不重新注册就会**悄悄启动旧版本**。
   已在 HKCU 下把三处 `command` 的默认值改到新路径（见下），
   `IsLegacyMenu = 1` 与显示名保持不变（实测 `ok = True`）：
   ```
   HKCU\Software\Classes\Directory\shell\VideoRename\command                  → "<新exe>" "%1"
   HKCU\Software\Classes\Directory\Background\shell\VideoRename\command       → "<新exe>" /f "%V"
   HKCU\Software\Classes\SystemFileAssociations\video\shell\VideoRename\command → "<新exe>" "%1"
   ```
   （`icon.ico` 在新旧输出目录都不存在，所以注册表里本来就没有 Icon 值，无需处理。
   若以后想刷新，也可以在程序里点一次「右键菜单」按钮：卸载 → 再安装。）
4. 仓库根的旧 `bin\`、`obj\` 是搬迁前的残留（里面是**旧版 exe**，用户旧快捷方式指向它）。
   **已删除**（2026-09-25 21:52，用户授权）。删除前已确认没有别的东西还在指旧路径：
   桌面快捷方式与右键菜单三处都已改到新 exe，任务栏/开始菜单无相关快捷方式。
   删除前把旧 `VideoRename.log`（129KB，今天 14:50→20:33 的记录）复制到了新输出目录。

### 12. 修掉一条会随机变红的界面测试（搬迁后跑全量时发现）

现象：搬迁后跑全量，59 个里红了 1 个 ——
`FramePickFormCaretTests.TimeInput_WhenFocusedAndTyping_DoesNotBlinkNativeCaret`，
报 `Expected: 0, Actual: 66836`。单独重跑 3 次：**红 1 次、绿 2 次**，报错值**恒为 66836**。

根因（**与本次搬迁无关，是测试自身写错**）：该测试要验证"时间输入框不再画系统光标"，
但调用的是 `GetGUIThreadInfo(0, ref info)`。**`idThread = 0` 的含义是「当前前台窗口所属的线程」**
—— 那是**别的程序**的线程。用户切到浏览器 / 终端 / 编辑器打字时，那个窗口有自己的光标，
`hwndCaret` 就非 0，测试于是把别人的状态判成自己的失败。66836 是别的程序窗口的句柄。

修法：改用 `GetCurrentThreadId()` 传**本测试线程**的 ID，只查自己的状态。
另外补一条**前提校验**（`hwndFocus != 0`），防止"什么都没查到"导致 `hwndCaret = 0`
变成永远通过的空断言 —— 实测加校验后仍连过 4 次，说明确实取到了本线程的真实状态。

验证数据：修前 3 次红 1 次；修后连跑 6 次 + 加前提校验再跑 4 次，**共 10 次全绿**；
全量连跑 2 遍均 59/59。

**⚠️ 顺带更正本文档早先的风险提示**：原先担心 CI 上会红的是
`FramePickFormLivePreviewTests`；这次实测发现真正的环境敏感点是上面这条 caret 测试（已修）。
两条都属于"界面时序/环境相关"测试，将来若 CI 出现偶发红，优先怀疑这一类。

---

---

## 白天那轮：MKV 封面 MIME 写错（已修）

### 问题现象
用户反馈「mkv 文件在文件夹里封面没变化」——选了帧做封面，资源管理器里缩略图不变。

### 根因 A（代码 bug，已修）

`Media.SetCover` 的 MKV 分支把 MIME 硬编码成 `image/jpeg`：

```csharp
-metadata:s:t mimetype=image/jpeg -metadata:s:t filename=cover.jpg
```

但选帧封面产出的**实际是 PNG 字节**。证据链：

- `FramePickForm.BuildFrameExtractArgs`（提交 `184924b` 有意从 mjpeg 改成 png）
  输出 `-f image2pipe -vcodec png`；
- `FramePickForm.PickedFrameBytes` / `ExtractHighQualityFrameAsync` 返回的就是这些 PNG 字节；
- `MainForm.SaveTempJpeg(hi)` 把它们写进 `vc_cover_<guid>.jpg`——**PNG 内容、.jpg 文件名**。

`-attach` 是原样复制字节，只认声明的 MIME，于是 MKV 里出现「PNG 数据号称 image/jpeg」。

实测解析 `✎⛲#【59.59MB-1080p-3m15s】.mkv` 的 FileData 元素：

```
0x241: 30 b4 65        FileData size
0x244: 89 50 4e 47 0d 0a 1a 0a 00 00 00 0d 49 48 44 52   ← PNG 签名 + IHDR
```
而 MimeType 元素写的是 `image/jpeg`。

后果（ffprobe 复现）：
```
[mjpeg @ ...] bits 159 is invalid
Could not find codec parameters for stream 2 (Video: mjpeg (JPEG LS), ...): unspecified size
=> profile=JPEG LS, width=0, height=0
```
封面流对**所有 ffmpeg 系读取器**都是废的。这直接导致 App 自己的卡片缩略图降级：
`VideoRename.log` 16:53:25 `缩略图 ffmpeg 失败：…code=69`，随后回退成视频帧。

### 修复内容

文件：`src/Core/Media.cs`

新增 `CoverMimeType(string)`：按**文件内容**（魔数）判定 jpeg / png / gif / bmp / webp，
识别不出才退回扩展名。`CoverMimeExtension` 给出配套的 `cover.<ext>`。

MKV 分支改为按内容声明：

```
-i video.mkv -c copy -attach cover.png -metadata:s:t mimetype=image/png -metadata:s:t filename=cover.png tmp.mkv
```

MP4 等容器不动：那边由 ffmpeg 读入图片、按内容自动识别，不存在该问题。

### 测试覆盖

文件：`tests/VideoRename.Tests/MediaTests.cs`（+4）
- `SetCover_MkvWithPngPayload_DeclaresPngMime`
- `SetCover_MkvWithJpegPayload_DeclaresJpegMime`
- `SetCover_MkvPngBytesNamedJpg_DeclaresPngMime` ← 本 bug 的回归测试
- `SetCover_MkvWithUnknownHeader_FallsBackToExtension`

文件：`tests/VideoRename.Tests/TestTools.cs`
- 新增 `WriteImageBytes(name, bytes)`，用于写入带真实魔数的图片

端到端验证：用修复后的命令处理带坏封面的真实文件，结果
`0:2 png 1920x1080 attached_pic=1`，封面可正常提取（24703 bytes）。

---

## 根因 B（环境配置）：Icaros「使用内嵌封面」从未开启

**这才是「文件夹里封面没变化」的直接原因。**

`.mkv` 的缩略图处理器是 Icaros（K-Lite 自带）：
```
HKCR\.mkv\ShellEx\{e357fccd-a995-4576-b01f-234630154e96} -> {c5aec3ec-...}
```
Icaros 的封面模式默认**关闭**（官方 README：「When Cover Art is enabled, Icaros will look
for embedded cover art… If a cover is found, it will be used as thumbnail」）。
本机 `HKLM\SOFTWARE\Icaros` 里只有 `Thumbnail Extensions`，没有 `UseCoverArt`。

### 实测 A/B（直接问 Windows shell 要缩略图，比对平均色）

| 测试文件 | UseCoverArt=0 | UseCoverArt=1 |
|---|---|---|
| h264 + PNG 封面（mime 正确） | 视频画面 (121,128,125) | 封面 (253,0,0) |
| h264 + JPEG 封面 | 视频画面 (121,128,125) | 封面 (254,0,0) |
| AV1 + 错标 mime 的 PNG 封面 | 视频画面 (114,113,131) | 封面 (253,0,0) |

结论：**开关是决定性的**。关闭时 Icaros 永远画视频帧；打开后会用内嵌封面，
而且它是按内容解码的——所以根因 A 的 MIME 错误不会挡住 Icaros（但会挡住 ffmpeg）。

对用户真实文件的验证（去掉封面 / 保留封面各生成一次缩略图）：
带封面 = 与内嵌封面逐像素 MAD 0.1；去掉封面 = 20.6。即缩略图确实取自封面。

### 已做的改动

写入用户级注册表（无需管理员）：
```
HKCU\Software\Icaros\UseCoverArt = 1   (REG_DWORD)
```
回滚：删掉该值即可（`Remove-ItemProperty HKCU:\Software\Icaros -Name UseCoverArt`）。

---

## 待完成事项

1. **✅ 已完成**：6 个提交已于 2026-09-25 22:10 推送，CI 首次运行**绿**（run `36145718326`）。
   担心过的界面类测试 `FramePickFormLivePreviewTests` / `FramePickFormCaretTests`
   在干净机器上**都通过了**（caret 那条的环境敏感问题见第 12 条，已修）。
   将来若出现偶发红，用 `--filter` 把它单独排除或标成手动运行，别把整个 CI 关掉。
2. 新 exe 在 `src\VideoRename\bin\Debug\net8.0-windows\VideoRename.exe`（21:38 编译），
   可以直接对 `E:\垃圾文件（勿动）\录屏文件` 里的 MKV 重新执行一次「选帧封面」：
   既替换掉旧的错标 MIME 附件，也让文件 size/mtime 变化、触发 Explorer 生成新缩略图
3. 若个别老文件仍显示旧画面：清一次 Windows 缩略图缓存
   （`%LOCALAPPDATA%\Microsoft\Windows\Explorer\thumbcache_*.db`，需重启 Explorer）
4. 更新便携包并发布到 GitHub

### 还没做、且需要用户参与的（别自己往下推）

- **✅ 拆完 MainForm 后的人工验收：已通过**（2026-09-25 20:15，用户确认
  "都点过了"，即下面 9 项清单全部点过无异常）：
  拖文件/拖文件夹导入、模板编辑与字段菜单、开始处理与按钮状态、选帧封面
  （含拖动滑块实时预览）、一键还原封面、日夜主题切换、设置保存后重启仍在、
  窗口拖动与卡片列表滚动。
- **⚠️ 如果以后还要动 `MainForm.*` / `FramePickForm` 的逻辑，验收要重来一遍**
  —— 这部分代码零测试覆盖，编译通过只说明没丢代码，不说明点下去有反应。
- **封面产出统一到一处：已完成（见第 9 条）**。两次澄清后的结论：
  - 用户问的是「导入封面支持哪些格式」—— 那是 `Media.IMAGE_EXT`
    （`.jpg/.jpeg/.png/.webp/.bmp/.gif`），**全部都支持，不需要改，也不该改**。
  - 我原来说的"统一"是另一件事：程序**自己从视频抽帧**当封面时的内嵌格式。
    用户已定：**统一用 JPEG**，已改完（每视频省约 900KB）。
  - **更正此前的定级**：它当初被列为 P0，是因为它直接引发了 MKV 那个 MIME bug；
    而那个 bug 已经用"按内容判定格式"修掉了。所以这次是"格式一致 + 省体积"，不是修 bug。
- **主工程从仓库根挪到 `src/VideoRename/`：已完成（见第 11 条）**。
  原先我建议放弃（理由是会弄断用户快捷方式）；用户明确授权后执行，
  代价已逐一处理（设置已随迁、右键菜单已重新注册）。
- **CI 尚未真正跑过**：需要用户开 FlyClash 后 `git push`，才能看到 GitHub 上第一次运行结果。

---

## 其他已修复（历史）

### SetCover 早期问题
- MKV 用 `-attach` 时残留 `-map 1:v:0` → `Invalid input file index: 1`（`2e70a1e`）
- 默认开启 stdout 捕获导致 ffmpeg 写文件时阻塞（`8607832`）
- `CleanStaleTempFiles` 从只清 `vc_tmp_*.mp4` 改为 `vc_tmp_*.*`

### SetStatus 跨线程访问
`MainForm.SetStatus` 改为经 `UiThread.InvokeAsync` 更新，避免后台线程改 UI 被吞。

### K-Lite Codec Pack
已安装 K-Lite Basic 20.0.0（含 Icaros）：

```
HKCR\.mkv\ShellEx\{e357fccd-a995-4576-b01f-234630154e96} -> {c5aec3ec-e812-4677-a9a7-4fee1f9aa000}
HKCR\CLSID\{c5aec3ec-...}\InProcServer32 -> C:\Program Files (x86)\K-Lite Codec Pack\Icaros\64-bit\IcarosThumbnailProvider.dll
```

注意：K-Lite 只带 `Tools\CodecTweakTool.exe`，**没有 IcarosConfig.exe**，
所以封面开关只能用注册表改（如上）。

---

## 日志位置

调试日志：`src\VideoRename\bin\Debug\net8.0-windows\VideoRename.log`
（跟着 exe 走，`Logger` 用 `AppDomain.CurrentDomain.BaseDirectory` 定位，**追加写**、超过 2MB 轮转为 `.log.old`。
搬迁时已把旧日志复制过来，所以历史是连续的。）
`SetCover` 会记录 ffmpeg 命令、退出码、stderr、临时文件、替换结果。
