# 参与片光开发

## 反馈问题

请在 [Issues](https://github.com/Axpekio-cell/Filmglow/issues) 搜索类似问题，再附上能复现的最少步骤、软件版本、macOS 版本、芯片、输入格式和预期结果。影像问题请补充片型、画幅、校准流程、输出色彩空间及预览倍率。若涉及色差，请区分适合窗口、放大、双图参考和导出后重新打开的结果。

仅分享有权公开的脱敏样张。不要上传个人图库、家庭照片、原始工程、凭据或包含完整路径和设备序列号的日志。

## 提交代码

1. 从 main 创建分支，按 [README](README.md#从源码构建) 构建原生组件和应用。脚本及内部命名延续上游，当前发布目标为 macOS arm64。
2. 运行 `dotnet test src/OpenRevelare.Tests/OpenRevelare.Tests.csproj -c Release`。测试的 LUT 是临时生成的合成数据。DeepWB 安装成功与回退测试需要另行获准使用的 `models/net_awb.onnx`，请勿提交该文件。GPU 与 HEVC 测试仅在相应硬件可用时设置 `OPENREVELARE_REQUIRE_GPU=1` 或 `OPENREVELARE_REQUIRE_HEVC=1`。
3. 界面修改请检查中、英、日三种语言，影像管线修改请说明对旧工程及输出的影响。随 PR 说明动机、测试环境、结果和未覆盖的情况。
4. 提交前确认拥有贡献的分发权，应用代码遵循 GPL-3.0-only。引入第三方内容请更新许可声明、来源和构建步骤。
