# FluentSnap 0.11.0

FluentSnap 是一款基于 WinUI 3 的轻量 Windows x64 截图工具，支持选区标注、桌面贴图、滚动长截图和离线文字识别。

按 **Ctrl + Alt + A** 框选或单击窗口，在选区旁画箭头、加文字。**双击选区复制**，回到聊天窗口按 **Ctrl + V** 粘贴。想把图片留在桌面上对照，**按空格**或**在选区内单击鼠标中键**，原来的剪贴板内容会保留。

![在示例文章上框选段落，选区下方显示标注、提取文字、长截图和贴图工具](docs/images/ocr-scroll-toolbar.png)

## 下载与安装

**[下载 FluentSnap-Setup-x64.exe](https://github.com/doublemarkpro/FluentSnap/releases/latest/download/FluentSnap-Setup-x64.exe)**　·　Windows x64　·　约 8.4 MiB

双击 Setup 开始安装。新版向导默认跟随 Windows 的应用主题，点击右上角的月亮或太阳可切换深浅色。安装位置、桌面快捷方式和开机自启动都在首页。再次运行时可在原目录更新或修复。

<p>
  <img src="docs/images/setup-light.png" width="49%" alt="浅色安装向导，显示安装路径和两个可选项" />
  <img src="docs/images/setup-dark.png" width="49%" alt="深色安装向导，可在右上角切回浅色" />
</p>

安装程序会分别检查 Visual C++ 运行库、.NET 10 桌面运行时和 Windows App Runtime 2（x64，至少 2.7）。已有兼容组件时无需联网。若有缺失，点击「查看组件」可看到[所需组件和预计下载量](docs/images/setup-runtimes.png)。点击「下载并安装」后，向导会从 Microsoft 下载对应文件，校验 SHA-256 后自动安装，再次检查通过后继续。下载过程中可以取消。

首次安装可能出现 Windows 管理员授权提示。若三项都缺少，需额外下载约 195 MiB。网络中断或校验失败时可重试。若提示需要重启，请先保存工作，重启后再次运行 Setup。

- 默认安装到当前用户的 `%LOCALAPPDATA%\Programs\FluentSnap`，提供开始菜单入口。桌面快捷方式和开机自启动默认关闭。
- 已使用 v0.5.0 或更新版本时，推荐直接在「…」→「检查更新」升级。手动覆盖前请先保存截图和贴图，从托盘退出 FluentSnap。
- 旧离线版可复用经校验的本地运行时。若安装目录的运行时不匹配，请使用应用内更新。原 ZIP 版本也可以继续使用应用内更新。
- 可从 Windows「已安装的应用」卸载 FluentSnap。卸载时保留系统共享的运行时。

## 个性化

点击主窗口右上角的调色板，或按 **Ctrl + 逗号** 打开「个性化」。选择后可即时预览，点击「保存」保留设置，点击「取消」或按 Esc 撤销本次预览。

<p>
  <img src="docs/images/appearance-light.png" width="49%" alt="浅色个性化设置，选中青瓷配色并开启应用图标跟色" />
  <img src="docs/images/appearance-dark.png" width="49%" alt="深色个性化设置，选中紫藤配色并开启应用图标跟色" />
</p>

- **外观模式**可跟随 Windows，也可固定为浅色或深色。
- **主题配色**提供 8 套预设。「系统色」跟随 Windows 强调色。点「自定义」可从色谱选色或输入六位色值，例如 `#5619A5`。点色值旁的铅笔可从当前颜色开始调整。
- **应用图标跟随主题色**默认关闭。开启后，标题栏、运行中的任务栏和托盘图标会即时预览。保存后，FluentSnap 还会同步当前用户桌面、开始菜单和任务栏中指向该副本的快捷方式。关闭跟色并保存即可恢复默认图标。

![默认图标和经典、海风、青瓷、松林、暖砂、樱花、紫藤、石墨八种配色在浅色与深色背景上的效果](docs/images/theme-icons.png)

手动指定的第三方图标会保留。部分 Windows 固定项没有可写的快捷方式，或仍显示缓存图标。若任务栏没有更新，可以从已换色的桌面或开始菜单快捷方式重新固定。应用程序文件和安装包保留原图标。

## 全局快捷键

| 默认键位 | 操作 |
| --- | --- |
| Ctrl + Alt + A | 立即框选区域，忽略当前模式和延时 |
| Ctrl + Alt + S | 按主窗口选定的模式截图，可选立即或延时 3、5、10 秒。倒计时中再按一次取消 |
| Ctrl + Alt + P | 将剪贴板中的图片贴到桌面 |
| Ctrl + Alt + H | 隐藏或显示所有贴图 |

在主窗口右上角点「快捷键」，按下新组合或从下拉菜单选择。点 × 可停用某项，也可恢复默认值。「保存」后生效。重复、保留或已被占用的组合会有提示。

**如果微信已占用 Ctrl + Alt + A**，先在微信中更换截图快捷键，再回到 FluentSnap 的「快捷键」点「保存」重新注册。也可直接为 FluentSnap 选用其他组合。

## 框选与标注

- **选择范围**　区域模式下单击吸附的窗口，或拖动自由框选。开始拖动前按 Tab 切换窗口吸附，按 M 开关像素放大镜。全屏模式会截取整个虚拟桌面。
- **透明圆角**　单击吸附的窗口时，FluentSnap 会尝试识别四角轮廓，去掉窗框外露出的桌面。按 **R** 或点击工具栏左起第二个按钮，可在圆角和直角间切换。手动框选默认保留矩形。移动或调整吸附的选区后，自动圆角会停用。
- **保留透明度**　保存 PNG、贴图及粘贴到支持透明 PNG 的应用可保留圆角。只接收普通位图的应用可能填充背景色。全屏和滚动长截图使用矩形。
- **逐像素调整**　方向键移动选区，Ctrl + 方向键调整左边或上边，Shift + 方向键调整右边或下边。
- **标注**　选区旁提供矩形、椭圆、箭头、画笔、马赛克、纯色遮盖和文字。按 Enter 确认文字，Ctrl + Z 撤销，Ctrl + Y 重做。
- **复制**　双击选区、按 Enter 或 Ctrl + C。Ctrl + S 保存 PNG，Esc 或右键取消截图。也可将选区送入编辑器继续修改。
- **贴图**　框选后直接按空格，或在选区内单击中键（按下滚轮）。输入文字时空格照常输入，按 Enter 确认后再贴图。选区与编辑器都支持 Ctrl + P。

窗口截图会包含遮挡窗口的内容，受保护区域可能显示为黑色。处理敏感信息时，先关闭「截图进入编辑器时自动复制」，用纯色遮盖后再检查和复制。应用不会清除系统剪贴板历史。

## 桌面贴图

拖动贴图可移动，滚轮以指针为中心缩放，Ctrl + 滚轮调整不透明度。按 T 切换置顶，Ctrl + 0 恢复原始大小。悬停显示工具栏，右键打开菜单。双击或按 Esc 关闭当前贴图。

| 像素放大镜显示坐标和颜色 | 贴图支持置顶和调节透明度 |
| --- | --- |
| ![色卡示例中的放大镜与十六进制色值](docs/images/loupe-preview.png) | ![两张桌面贴图的悬浮工具栏与不同透明度](docs/images/pin-hover.png) |

## 长截图与文字识别

**Ctrl + L 开始长截图。** 框选可滚动的正文，避开固定页眉、浮动工具栏和滚动条。将指针放在框内缓慢向下滚动，或点「自动滚动」。前后画面保留约三分之一重叠。拼接不理想时可「撤回」最近一段，点「完成」进入编辑器。长图上限为 30,000 像素高、4,000 万总像素。[查看滚动拼接示例](docs/images/scroll-final.png)

**Ctrl + T 提取文字。** 在选区或编辑器中识别图片，也可识别拼接后的长图。识别由本机 Windows 完成，可用语言取决于已安装的文字识别语言包。校对并编辑结果后，选中所需文字复制，或点「复制全文」。

## 开机自启动与托盘

- 在「…」中勾选「开机自启动」，下次登录 Windows 时，FluentSnap 会静默进入通知区域。直接按区域截图快捷键即可截图。手动双击程序或单击托盘图标可以打开主窗口。
- 取消勾选即可关闭当前副本的自启动。可执行文件路径会写入当前用户的 Windows 启动项。移动 ZIP 版后请在新位置重新开启。若 Windows 已禁用该启动项，请在系统的「启动应用」中重新允许。
- 默认点 × 或按 Alt + F4 会收至托盘，贴图和全局快捷键仍可用。可以单独取消「关闭时收至托盘」。选择「退出 FluentSnap」结束本次运行，已开启的自启动会在下次登录时生效。

## 更新与校验

在主窗口「…」或托盘右键菜单选择 **「检查更新…」**。更新窗口沿用「个性化」中的外观模式和主题配色。发现新版本时，可以先看版本变化、下载量和「更新日志」，再决定是否下载。

<p>
  <img src="docs/images/update-light.png" width="49%" alt="浅色检查更新窗口，显示当前版本、新版本和增量包大小" />
  <img src="docs/images/update-dark.png" width="49%" alt="深色检查更新窗口，提供更新日志、稍后和下载并重启操作" />
</p>

- 点击「下载并重启」后可查看[下载进度](docs/images/update-progress.png)。更新会重启 FluentSnap 并保留快捷键和托盘设置。重启会关闭贴图，请先保存需要保留的图片。
- 网络连接失败时可点「重新检查」。若已是最新版本，窗口会显示[当前版本和检查时间](docs/images/update-current.png)。
- 应用验证更新清单签名，并校验下载包和待安装文件的 SHA-256。优先使用匹配当前版本的增量包，不适用时回退到完整包。文件替换失败时会尝试回滚，若恢复不完整，请保留提示中的备份目录。
- 手动安装只需要 Setup。用 PowerShell 执行 `Get-FileHash .\FluentSnap-Setup-x64.exe -Algorithm SHA256`，可与 [Release 正文](https://github.com/doublemarkpro/FluentSnap/releases/latest)中的校验值对照。附带的 `updates.json` 和 `updates.sig` 供客户端检查版本并验证签名，无需手动下载。

## 开发与测试

在 Windows x64 上安装支持 .NET 10 的 SDK，进入项目根目录运行以下命令。

```powershell
dotnet build FluentSnap.slnx -c Release
dotnet run --project tests/FluentSnap.Tests -c Release --no-build
pwsh -File tools/Test-Setup.ps1 -IsccPath "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
pwsh -File tools/Test-Wizard.ps1
dotnet run --project src/FluentSnap -c Release
```

测试使用合成图片和模拟快捷键注册，覆盖选区边界、DPI 布局、标注、贴图、快捷键冲突、滚动拼接和 OCR 等场景。缺少对应语言包时会跳过相关识别用例。[应用图标在深浅背景下的预览](docs/images/icon-preview.png) 可用 `dotnet run --file tools/DrawAppIcon.cs` 重新生成。

[安装器测试](tools/Test-Setup.ps1)用回环地址和模拟安装程序覆盖三项依赖的八种组合、错误哈希、非零退出码、安装后检测失败和状态查询异常。测试不会修改本机运行时。发布前需按 [运行时清单](tools/Runtimes.iss) 实际下载微软安装包，检查其数字签名和固定 SHA-256。

[安装向导](installer/Wizard.xaml)沿用 [FluentFind](https://github.com/doublemarkpro/FluentFind) 的 WinUI 风格，使用 Windows 自带的 .NET Framework 4.8 和 WPF，首次安装时无需预装应用依赖。单文件 Setup 内嵌 Inno Setup 引擎，探测与安装共用一套运行时检查。命令行部署仍支持 `/VERYSILENT`、`/DIR`、`/TASKS`、`/LOG` 等 Inno 参数。

[向导测试](tools/Test-Wizard.ps1)检查主题切换、路径、组件列表、进度和按钮边界，在 `artifacts/qa/wizard-previews` 生成两倍分辨率的界面预览。指定 `-Payload` 为已发布的 `FluentSnap-lite-x64` 目录时，预览会读取该版本号和实际文件大小。

发布者使用 PowerShell 7 和 Inno Setup 6.7.4 运行 [tools/Publish.ps1](tools/Publish.ps1)，将 `FLUENTSNAP_KEY` 设为仓库外签名私钥的路径。私钥由发布者单独保管。以下命令在空目录中生成 Setup、两种完整包、更新清单、签名和校验文件。可用 `-IsccPath` 指定 ISCC.exe 或用 `-SkipSetup` 跳过安装包。构建安装包时会下载并核验 [Inno Setup 简体中文语言文件](https://github.com/jrsoftware/issrc/blob/is-6_7_4/Files/Languages/Unofficial/ChineseSimplified.isl)。要生成增量包，请额外传入可信上版的 `-PreviousDirectory` 和 `-PreviousVersion`。

```powershell
pwsh -File tools/Publish.ps1 -Version 0.11.0 -OutputDirectory artifacts/release-0.11 -SigningKeyPath $env:FLUENTSNAP_KEY
```

同一提交使用两个标签发布。先在 `vX.Y.Z` 的非 Latest 更新资源页上传两种完整 ZIP 和增量 ZIP，供旧客户端按固定地址读取。再将 `setup-vX.Y.Z` 设为 Latest，仅上传 Setup、`updates.json` 与 `updates.sig`，把 Setup 的 SHA-256 写在正文。两个更新文件的名称与签名格式需要保持兼容。

## 开源参考与致谢

感谢 [Hotshot](https://github.com/sebastienlevert/hotshot/blob/main/CONTRIBUTING.md) 的 WinUI 工程组织思路、[ShareX](https://getsharex.com/docs/region-capture) 的区域截图流程、[Flameshot](https://github.com/flameshot-org/flameshot#keyboard-shortcuts) 的标注快捷键设计、[Greenshot](https://github.com/greenshot/greenshot/blob/main/src/Greenshot.Tests/Forms/RegionCaptureToolTests.cs) 的选区测试和 [ksnip](https://github.com/ksnip/ksnip/blob/master/src/gui/modelessWindows/pinWindow/PinWindow.cpp) 的独立贴图窗口示例。
