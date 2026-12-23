<p align="center">
  <img src="src/OpenRevelare.Gui/Assets/icons/app-128.png" width="96" height="96" alt="Filmglow">
</p>

<h1 align="center">片光 · Filmglow</h1>

<p align="center">从翻拍的第一帧，到整卷印样。</p>
<p align="center">
  <a href="https://github.com/Axpekio-cell/Filmglow/releases/tag/v1.0.0">下载 v1.0.0</a> ·
  <a href="README.en.md">English</a> ·
  <a href="README.ja.md">日本語</a> ·
  <a href="LICENSE">GPL-3.0-only</a>
</p>

片光是一款面向胶片摄影者的桌面暗房。把同一卷的翻拍 RAW 或扫描 TIFF 放在一起，先确定这卷胶片的校准方式，再逐帧调整色彩和构图。可以把满意的一张留在左侧，边看样片边调下一张，最后导出成片和整卷印样。

本项目基于 [Toshihiko-Lin / Open-Revelare](https://github.com/Toshihiko-Lin/Open-Revelare) 独立开发和维护。片光从 1.0.0 开始独立编号。界面支持中文、English 和日本語。

## 从选片到印样

用「海岸的夏天」这卷 12 帧的演示图，看看片光的工作流程。界面和印样由片光实际渲染，照片由 AI 生成，卷信息为虚构示例。

**图库**　在左侧选一卷，右侧就能看全卷。双击第 01 帧的灯塔，进入修片。

[![片光图库，左侧列出胶卷，右侧按拍摄顺序排列 12 帧海岸风景](docs/showcase/gallery-zh.webp)](docs/showcase/gallery-zh.webp)

**修片**　看着直方图调整反差、饱和度和印片机光号。用底部胶片条切换照片，也可以固定一张样片做双图对比。

[![片光修片界面，中央显示红色灯塔，右侧为直方图和 CMYD 印片机光号，底部为胶片条](docs/showcase/edit-zh.webp)](docs/showcase/edit-zh.webp)

**印样**　把灯塔、沿海列车和落日排在同一页。每张照片都保留帧号，页脚列出卷号、胶卷、相机和冲洗信息。

[![「海岸的夏天」整卷印样，12 帧照片分三行排列，下方印有中文卷信息](docs/showcase/sheet-zh.webp)](docs/showcase/sheet-zh.webp)

## 安装

**macOS 14 或更高版本，Apple 芯片（arm64）。** 1.0 暂只提供这个平台的应用包，内含 .NET 运行时。

1. 下载 [Filmglow-1.0.0-macOS-arm64.zip](https://github.com/Axpekio-cell/Filmglow/releases/download/v1.0.0/Filmglow-1.0.0-macOS-arm64.zip)。源码压缩包供开发者使用。
2. 在[发布页](https://github.com/Axpekio-cell/Filmglow/releases/tag/v1.0.0)下载 `SHA256SUMS`。在下载目录运行下列命令，核对文件名和校验值。
3. 解压后把 `Filmglow.app` 拖到“应用程序”。本版采用本地 ad hoc 签名，未经 Apple Developer ID 签名或公证。macOS 可能会阻止首次打开。请先核实来源，保留系统安全保护，也可以从源码构建。

```sh
grep '  Filmglow-1.0.0-macOS-arm64.zip$' SHA256SUMS | shasum -a 256 -c -
```

## 第一卷怎么调

| 环节 | 建议操作 |
| --- | --- |
| 建卷 | 按卷导入同类文件，记录画幅、相机、胶卷和冲洗店。双击照片进入修片，右键可单独大图预览。 |
| 彩色负片 | 从中性自动或原有去色罩流程起步。35 mm 注意排除齿孔与相邻画格，120 注意片边和漏光。遇到特殊光线可框选区域，自动判断或手动指定中性色。 |
| 黑白与反转片 | 黑白负片检查明暗端点。彩色正片保留正像，按需要校准翻拍光源、片基和观片亮度。 |
| 调色与构图 | 参考样片调整曝光、反差、饱和度、CMYD 印片机光号与印片影调。旋转、镜像、微调水平或裁剪后，再检查整卷的一致性。 |
| 除尘 | 在局部放大检查自动识别结果。留意头发、颗粒和高光等容易误选的细节。 |
| 输出 | 分享可用 sRGB JPEG，继续精修可选 16 位 TIFF。核对整卷色彩空间、ICC 和 EXIF 选项。用印样快速回看整卷。 |

更多操作见[第一卷指南](src/OpenRevelare.Gui/Assets/docs/FIRST-ROLL.md)和[影像原理](src/OpenRevelare.Gui/Assets/docs/THEORY.md)。部分沿用上游的说明及内部名称，资源范围以本页为准。

## 旧工程与可选资源

- 沿用 `.ncproj` 及原有设置目录 `~/Library/Application Support/Pianguang/`。升级前请备份工程、原片和自定义资源。工程可能引用原片路径，移动文件后需要重新定位。在同一台 Mac 上看到已有图库，源于应用读取了本地数据。
- **没有随包分发 DaVinci Resolve 的 6 个 Film Looks LUT。** 如果旧工程引用了其中之一，请从你有权使用的来源取得相同版本，保留原文件名，将其放入 `~/Library/Application Support/Pianguang/Data/luts/`，重新启动片光并核对结果。缺少原色表时，不能保证复现既有调色。也可以在工程副本中选择标准渲染。
- [Deep White-Balance](https://github.com/mahmoudnafifi/Deep_White_Balance) 权重不在应用或源码中。需要时先阅读[单独的模型条款](models/DeepWB-NOTICE.txt)与[安装说明](models/README.md)，注意非商业和研究用途限制。
- 联机翻拍、Metal 加速及 HEIC/HDR 输出受硬件、系统与输入文件影响。正式处理整卷前，建议先用代表性的一帧检查预览和导出。
- 发布包不带开发者图库或配置。导出前请检查位置、作者、版权和设备序列号等元数据。反馈问题时请勿公开私人照片、完整工程或未脱敏日志。

## 从源码构建

在 Apple 芯片 Mac 上准备 Xcode Command Line Tools、.NET 8 SDK、CMake 3.21+、Python 3.10+ 和 Git。首次构建需要网络下载 NuGet 包、原生依赖和除尘组件。

```sh
git clone --branch v1.0.0 https://github.com/Axpekio-cell/Filmglow.git
cd Filmglow
bash packaging/pianguang/build-native.sh
bash packaging/pianguang/build-app.sh
dotnet test src/OpenRevelare.Tests/OpenRevelare.Tests.csproj -c Release
```

应用位于 `publish/pianguang/Filmglow.app`。再次打包时将 `PIANGUANG_OUTPUT_ROOT` 指向新的空目录。测试使用临时生成的色表，不代表对商业 LUT 的效果评测。部分平台和模型测试有额外前提，见[贡献说明](CONTRIBUTING.md)。

## 开源许可与致谢

片光的应用代码沿用 [GNU GPL v3](LICENSE)，按现状提供，无担保。请在再分发时保留原作者、许可和修改说明，并向接收者提供相应源码。第三方组件按各自许可提供。详见 [修改与分发说明](NOTICE.md)、[第三方声明](THIRD_PARTY_NOTICES.txt)、[附加许可](LICENSES/)及[版本记录](CHANGELOG.md)。

| 来源 | 用途 |
| --- | --- |
| [Open-Revelare v1.11.1](https://github.com/Toshihiko-Lin/Open-Revelare/tree/4105ad22c229f2b94369d534b5f504d6d909e55b) | 感谢 Toshihiko-Lin 与上游贡献者提供胶片处理、色彩管理及桌面应用基础。 |
| [PURE Neg](https://github.com/easonzhangbin/PURENeg) · [film-dust](https://github.com/magholmes/film-dust) | 感谢 easonzhangbin、Magnus Holmes 与贡献者的除尘引擎。参见[许可证与模型来源](src/OpenRevelare.Gui/Assets/pureneg/licenses.txt)。 |
| [PURE Neg 集成分支](https://github.com/Toshihiko-Lin/PURENeg/tree/cbcc9fc825ba9aaf12304c7e9524643995faf4dd) · [运行组件](https://github.com/Toshihiko-Lin/openrevelare-models/releases/tag/pureneg-cbcc9fc825ba-v1) | 上游适配的引擎源码、Node.js 与 macOS Core ML 组件。 |
| [LibRaw](https://github.com/LibRaw/LibRaw) · [Little CMS](https://github.com/mm2/Little-CMS) · [Lensfun](https://github.com/lensfun/lensfun) | RAW 解码、色彩管理、镜头数据库。 |
| [LightSourceDecouple](https://github.com/karasuyasabou/LightSourceDecouple) · [DiVERE](https://github.com/flipswitchingmonkey/DiVERE) · [darktable](https://github.com/darktable-org/darktable) | 上游参考的分光、密度与负片反转思路。 |

欢迎[提交问题](https://github.com/Axpekio-cell/Filmglow/issues)或阅读[贡献说明](CONTRIBUTING.md)。
