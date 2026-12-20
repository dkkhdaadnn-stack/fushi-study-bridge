# Third-party notices

本项目原创代码与文档以 **MIT License** 发布，详见 [LICENSE](LICENSE)。

发布物包含或使用以下第三方组件；它们分别受其自身许可约束：

| 组件 | 使用方式 | 许可 / 说明 |
|---|---|---|
| .NET 6 Runtime / Windows Desktop Runtime（Microsoft） | `bridge/publish/FushiStudyBridge.exe` 是 self-contained single-file publish，运行时打包在 exe 内 | MIT — <https://github.com/dotnet/runtime/blob/main/LICENSE.TXT>；版权归 Microsoft 及 .NET 贡献者 |
| Segoe Fluent Icons / Segoe MDL2 Assets / Segoe UI | 托盘菜单与托盘图标在运行时使用 Windows 自带字体绘制 | Windows 系统字体，**不随本仓库分发**；相关权利归 Microsoft |
| Microsoft Edge / Chromium | 扩展的运行宿主；测试使用本机 Edge | 按 Microsoft / Chromium 各自许可与条款；本项目不分发 |
| Node.js（仅开发/测试） | 运行扩展单元测试、打包与浏览器测试脚本 | Node.js 自身许可；仅开发时使用，不随运行时分发 |
| Fushi、DeepSeek | 本工具读取/操作的对象；**未包含其程序、数据库、内容或素材** | 名称与商标归各自权利人；本项目与其无关联、未获背书 |

扩展运行时代码没有第三方 npm 依赖；`extension/tools/generate-icons.py` 仅开发时使用 Pillow。

如果遗漏了某项第三方许可声明，请通过 Issue 指出，我们会尽快更正。
