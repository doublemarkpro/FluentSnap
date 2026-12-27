# FluentSnap 0.7.0

FluentSnap 是一款基于 WinUI 3 的轻量 Windows x64 截图工具，支持选区标注、桌面贴图、滚动长截图和离线文字识别。

按 **Ctrl + Alt + A** 框选或单击窗口，在选区旁画箭头、加文字。**双击选区复制**，回到聊天窗口按 **Ctrl + V** 粘贴。想把图片留在桌面上对照，**按空格**或**在选区内单击鼠标中键**，原来的剪贴板内容会保留。

![在示例文章上框选段落，选区下方显示标注、提取文字、长截图和贴图工具](docs/images/ocr-scroll-toolbar.png)

## 下载与运行

**[下载轻量安装包](https://github.com/doublemarkpro/FluentSnap/releases/latest/download/FluentSnap-Setup-x64.exe)**　·　**[下载离线安装包](https://github.com/doublemarkpro/FluentSnap/releases/latest/download/FluentSnap-Setup-Offline-x64.exe)**

轻量安装包会检查本机运行时。缺少依赖或无法检测时，可在向导中打开离线包下载链接。两种安装包功能相同，默认安装到当前用户的 `%LOCALAPPDATA%\Programs\FluentSnap`，提供开始菜单入口，可以在 Windows「已安装的应用」中卸载。桌面快捷方式和开机自启动默认关闭。

| [最新版本](https://github.com/doublemarkpro/FluentSnap/releases/latest) | 下载大小 | 适用环境 |
| --- | --- | --- |
| [轻量版 Setup](https://github.com/doublemarkpro/FluentSnap/releases/latest/download/FluentSnap-Setup-x64.exe) | 约 8 MiB | 复用 x64 .NET 10 桌面运行时与 Windows App Runtime 2.x（至少 2.7） |
| [离线版 Setup](https://github.com/doublemarkpro/FluentSnap/releases/latest/download/FluentSnap-Setup-Offline-x64.exe) | 自带运行时 | 新电脑、离线安装、手动覆盖 v0.6.0 安装版 |
| [轻量版 ZIP](https://github.com/doublemarkpro/FluentSnap/releases/latest/download/FluentSnap-lite-x64.zip) | 约 10 MiB | 同轻量版 Setup，解压使用 |
| [便携版 ZIP](https://github.com/doublemarkpro/FluentSnap/releases/latest/download/FluentSnap-win-x64.zip) | 约 82 MiB | 自带运行时，适合新电脑或不确定运行时版本的用户 |

ZIP 版本请完整解压到可写目录，双击 `FluentSnap.exe`。不同版本共用快捷键设置，切换版本前请先退出正在运行的 FluentSnap。

从 0.5.0 起，推荐在「…」→「检查更新」直接升级。v0.6.0 安装版自带运行时，手动覆盖升级请用离线包。要改装轻量版，请确认本机具备上述运行时，先卸载原安装版，再安装轻量版，按需重新勾选开机自启动。

想把 ZIP 版换成安装版，或从 0.4.0 及更早版本升级时，先保存需要保留的图片，从托盘右键菜单选择「退出 FluentSnap」，再运行 Setup。安装到独立目录后，在想保留的那份程序里开启自启动。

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

- 从 0.5.0 起，在主窗口「…」或托盘右键菜单点「检查更新…」手动查询 [GitHub Releases](https://github.com/doublemarkpro/FluentSnap/releases)。更新或退出会关闭贴图，请先保存需要保留的图片。
- 应用验证更新清单签名，并校验下载包和待安装文件的 SHA-256。优先使用匹配当前版本的增量包，不适用时回退到完整包。文件替换失败时会尝试回滚，若恢复不完整，请保留提示中的备份目录。
- 轻量安装版沿用轻量版更新包，离线安装版沿用便携版更新包。手动下载请选 Setup 或完整 ZIP。带 `-from-` 的文件供更新器使用。可用 `Get-FileHash .\FluentSnap-Setup-x64.exe -Algorithm SHA256` 对照 [SHA256SUMS.txt](https://github.com/doublemarkpro/FluentSnap/releases/latest/download/SHA256SUMS.txt)。

## 开发与测试

在 Windows x64 上安装支持 .NET 10 的 SDK，进入项目根目录运行以下命令。

```powershell
dotnet build FluentSnap.slnx -c Release
dotnet run --project tests/FluentSnap.Tests -c Release --no-build
dotnet run --project src/FluentSnap -c Release
```

测试使用合成图片和模拟快捷键注册，覆盖选区边界、DPI 布局、标注、贴图、快捷键冲突、滚动拼接和 OCR 等场景。缺少对应语言包时会跳过相关识别用例。[应用图标在深浅背景下的预览](docs/images/icon-preview.png) 可用 `dotnet run --file tools/DrawAppIcon.cs` 重新生成。

发布者使用 PowerShell 7 和 Inno Setup 6.7.4 运行 [tools/Publish.ps1](tools/Publish.ps1)，将 `FLUENTSNAP_KEY` 设为仓库外签名私钥的路径。私钥由发布者单独保管。以下命令在空目录中生成 Setup、两种完整包、更新清单、签名和校验文件。可用 `-IsccPath` 指定 ISCC.exe 或用 `-SkipSetup` 跳过安装包。构建安装包时会下载并核验 [Inno Setup 简体中文语言文件](https://github.com/jrsoftware/issrc/blob/is-6_7_4/Files/Languages/Unofficial/ChineseSimplified.isl)。要生成增量包，请额外传入可信上版的 `-PreviousDirectory` 和 `-PreviousVersion`。

```powershell
pwsh -File tools/Publish.ps1 -Version 0.7.0 -OutputDirectory artifacts/release-0.7 -SigningKeyPath $env:FLUENTSNAP_KEY
```

## 开源参考与致谢

感谢 [Hotshot](https://github.com/sebastienlevert/hotshot/blob/main/CONTRIBUTING.md) 的 WinUI 工程组织思路、[ShareX](https://getsharex.com/docs/region-capture) 的区域截图流程、[Flameshot](https://github.com/flameshot-org/flameshot#keyboard-shortcuts) 的标注快捷键设计、[Greenshot](https://github.com/greenshot/greenshot/blob/main/src/Greenshot.Tests/Forms/RegionCaptureToolTests.cs) 的选区测试和 [ksnip](https://github.com/ksnip/ksnip/blob/master/src/gui/modelessWindows/pinWindow/PinWindow.cpp) 的独立贴图窗口示例。
