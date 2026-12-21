# Contributing

欢迎 Issue、建议与 Pull Request。

## 提交 Issue 前

- 先搜索已有 Issue；确认使用的是最新 Release（当前 `v0.4.2`）。
- Bug 报告请附：Windows 版本、Edge 版本、Fushi 版本、复现步骤与预期/实际结果。
- **不要**附上 token、`settings.json`、未脱敏日志、字幕正文或个人路径；日志请先删掉/替换敏感片段。
- 扩展/网页相关问题可附不含账号信息的截图。

## 本地开发

环境：Windows x64、.NET 6 SDK、Node.js 20+、Microsoft Edge（可选，用于浏览器测试）。

```powershell
# 托盘助手：构建 + 测试（96 项，含 2 个可选 LIVE 只读测试；不启用 --live 时 94 passed + 2 skipped）
cd bridge
dotnet build FushiStudyBridge.sln -c Release
dotnet run --project tests\FushiStudyBridge.Tests\FushiStudyBridge.Tests.csproj -c Release -- --live

# 扩展：单元/契约/静态检查
cd ..\extension
node --test "tests/*.test.js"
node tests/check-syntax.mjs

# 可选：隔离浏览器测试（需要已安装 Edge，使用临时 profile）
node tests/browser/run.mjs
```

发布构建见 [`bridge/README.md` 的「3. 构建与发布」](bridge/README.md#3-构建与发布)。

## 改动约定

- 保持**本地优先、只读 Fushi、仅在用户触发时发送**；不要加入遥测、远程服务、自动登录、验证码绕过、批量发送或未公开 API 调用。
- 扩展权限只增不减需要通过讨论；不要引入 `cookies`、`webRequest`、`debugger`、`<all_urls>` 等。
- 不引入新的第三方运行时依赖（.NET 项目当前无 NuGet 依赖；扩展是纯 JS/Manifest V3）。
- Bug 修复请补回归测试；改 UI/行为请同步更新 README 或 `bridge/README.md`、`extension/README.md`。
- 不要提交：`settings.json`、配对 token、真实字幕文件、未脱敏日志/截图、`bin/`、`obj/`、`node_modules/` 或个人路径。测试用字幕请使用合成内容。
- 提交前请跑上面的测试；如果没条件跑 LIVE，也可以只跑非 LIVE（见 `bridge/README.md`）。

## 许可

提交贡献即表示你同意以 [MIT License](LICENSE) 发布你的贡献。
