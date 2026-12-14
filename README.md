# 屏幕图片采集器

Windows 桌面自动截图工具。用蓝色外框圈住要保存的画面，再用青绿色内框圈住数字、文字或图标。即使外框里的视频一直在运动，只要内框内容不变，就不会重复截图。

## 下载与使用

1. [下载 Windows x64 便携包（1.0）](https://github.com/qixuanlo/screen-collector/raw/refs/heads/main/屏幕图片采集器-1.0-x64.zip)，解压后双击「屏幕图片采集器.exe」。也可以[单独下载 EXE](https://github.com/qixuanlo/screen-collector/raw/refs/heads/main/应用/屏幕图片采集器.exe)。
2. 保持播放器可见，依次框选外框和内框，每次按 Enter 确认。
3. 首次使用建议保留默认稳定时间 0.5 秒和灵敏度 55，点击「开始采集」。首次稳定及后续新画面稳定后各保存一张原尺寸 PNG。
4. 按 Ctrl + Alt + F8 或还原窗口并点击「停止采集」。默认图片位于程序旁的「截图」文件夹。

屏幕采集、图像比较和保存均在本地完成。应用不主动联网，无需 OCR 或 API Key。播放器被遮挡时，遮挡内容也可能进入截图。

[使用说明与调参](应用/使用说明.txt) · [14 项 DEMO 验证和已知限制](说明/验证结果.md) · [MIT 许可证](LICENSE)

## 项目结构

| 路径 | 用途 |
|---|---|
| [src/Program.cs](src/Program.cs)、[app.manifest](src/app.manifest) | 启动入口、应用版本、DPI 声明及普通用户权限 |
| [MainForm.cs](src/MainForm.cs)、[MainView.cs](src/MainView.cs)、[Surface.cs](src/Surface.cs) | 交互、任务生命周期、快捷键、布局和自绘控件 |
| [SelectionForm.cs](src/SelectionForm.cs) | 采集和监测选区、移动缩放、多屏坐标与边界检查 |
| [CaptureSession.cs](src/CaptureSession.cs) | 桌面像素读取、后台采样、遮挡暂停、保存前复核 |
| [Detection.cs](src/Detection.cs) | 分块局部变化检测与稳定计时 |
| [PngSequence.cs](src/PngSequence.cs) | 递增编号、无损写盘及文件名冲突处理 |
| [tools/IconBuilder.cs](tools/IconBuilder.cs) | 构建时生成多分辨率图标 |
| [tests](tests) | 检测、存储、选区、真实桌面测试和 AVI 素材生成器 |
| build、验证（本地生成） | 按次保留的开发构建和测试证据。日常使用只需「应用」目录 |

## 构建和打包

运行环境为 Windows x64，使用 .NET Framework 4.8 系列、Windows Forms、System.Drawing 和 Windows 桌面 API。构建端使用 Windows 自带的 64 位 .NET Framework C# 编译器，源码兼容 C# 5。依赖引用、优化选项、清单、图标与入口都在 [build.ps1](build.ps1) 中。没有 NuGet 包或在线安装步骤。

在项目根目录使用 PowerShell 7。日常使用不需要执行以下命令。

~~~powershell
pwsh -NoProfile -File .\build.ps1 -Test
~~~

每次都会写入新的 `build\run-时间戳` 子目录。输出中 `APP` 一行指向新生成的单文件 EXE。程序并不依赖同目录的图标、测试程序或日志。指定 `-Test` 会执行三组非桌面测试，生成各自的日志。

如在没有同名正式文件的新项目副本中打包，可运行 `pwsh -NoProfile -File .\build.ps1 -Test -Package`。已有同名 EXE 时脚本会拒绝替换。当前交付目录已经包含经过桌面验证的版本，后续开发直接使用新建的构建目录即可。

### 重跑桌面验证

[verify-desktop.ps1](verify-desktop.ps1) 启动实际 EXE 并显示不透明的 DEMO 窗口。测试期间会出现全屏选区界面，程序短暂读取桌面静帧供框选，静帧只存在于内存中。请选择空闲且无敏感信息的桌面，保持窗口位置不变，避免其他窗口或通知遮挡测试区。运行目录为新建的 `验证\桌面-时间戳`，其中保存测试画面、程序界面预览、视频和日志。

~~~powershell
pwsh -NoProfile -File .\verify-desktop.ps1
pwsh -NoProfile -File .\verify-desktop.ps1 -ScreenIndex 1 -VideoOnly
~~~

第二条命令需要第 2 块显示器。通过 `-App` 可指定项目中其他构建目录里的同名 EXE。自动操作只发给本次启动的进程。实际播放由测试程序解码本地 MJPEG 文件完成，正式应用没有视频解码依赖。测试脚本通过图像像素或 RGB 摘要检查结果，并对异常返回非零退出码。

## 采集逻辑

1. 应用清单声明 PerMonitorV2。选择时隐藏主窗口，在虚拟桌面静帧上用物理像素定义两个矩形，验证矩形全部位于屏幕内。确认后移除框选窗口。蓝色外框表示保存范围，青绿色内框表示唯一的监测输入。
2. 后台线程通常每 65 毫秒读取一次内框。在读取和比较耗时较长时，循环保留至少 24 毫秒休息。主窗口与选区重叠时暂停检测。初次自动最小化或移开遮挡的窗口后，预留 250 毫秒让画面恢复。连续采样间隔超过 350 毫秒则丢弃候选计时。
3. 逐像素取 RGB 三个通道绝对差的最大值。默认灵敏度 55 时，超过 60 计 3 分，超过 24 且不超过 60 计 1 分，其余记 0 分。将 4 × 4 小块的分数合并为步长 4 的重叠 8 × 8 窗口，保留边缘不足一块的像素。任一窗口达到 15 分即判变化。因此同一窗口中 5 个强变化像素就足以触发。提高灵敏度会降低门限。
4. 当前内框若与上次成功保存的内框等效，取消候选。否则与固定候选和相邻帧比较。明显变化时以当前帧为新候选并重新计时，既防止渐变累积漏检，又能过滤往复运动。没有上次保存记录时也须先满足稳定时间。
5. 满足稳定时间后才读取全外框，重新比较该截图中的内框副本。复核通过后写入原尺寸 PNG，全程不修改外框像素。仅在写入成功后提交新基准，后续只与最近一次成功结果去重。
6. 每轮扫描已有数字 PNG 的最大序号。先在同一目录独占创建临时文件，编码结束并刷新到磁盘后，以禁止替换的方式改为最终文件名。若已有程序抢先占用名称，继续尝试下一个序号。失败则停止并提示。强制结束进程或断电可能留下临时文件。

## 设计依据

显示缩放遵循 Microsoft 的 [进程 DPI 感知设置](https://learn.microsoft.com/en-us/windows/win32/hidpi/setting-the-default-dpi-awareness-for-a-process)。像素读取使用 [BitBlt](https://learn.microsoft.com/en-us/windows/win32/api/wingdi/nf-wingdi-bitblt)。停止快捷键通过 [RegisterHotKey](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerhotkey) 临时注册，冲突时仍可用窗口按钮。写盘使用 [File.Move 的双参数重载](https://learn.microsoft.com/en-us/dotnet/api/system.io.file.move?view=netframework-4.8.1)。算法参数和运行表现以本项目源代码及实测记录为准。
