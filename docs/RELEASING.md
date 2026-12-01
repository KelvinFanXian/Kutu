# 发布 Kutu

当前版本号在 `Kutu.csproj` 的 `<Version>` 中。更新程序会查找两个仓库的最新正式 Release：GitHub 需要 `Kutu-win-x64.exe`，Gitee 需要 `Kutu-win-x64.zip` 和 `Kutu-win-x64.zip.sha256`。两个平台发布相同版本时，程序会测下载连接并优先使用更快的一边。

日常用户可见改动自动递增一次版本号。本地安装运行 `scripts/install-local.ps1`，默认将补丁版本加一，发布到唯一的 `publish\current`，清理本项目的旧发布目录并启动新版；同版本重装用 `-NoVersionBump`。CI 使用 `scripts/publish.ps1`，不会修改版本，保证发布标签与项目版本一致。
无交互终端安装时可加 `-NoLaunch`，再从桌面打开生成的 EXE。

Gitee 普通项目的单个 Release 附件上限为 [100 MB](https://help.gitee.com/repository/release/create)。自包含 `Kutu.exe` 超过此大小，因此发布脚本会生成只含一个 `Kutu.exe` 的 ZIP 和其 SHA-256 校验文件。脚本会在 ZIP 达到 100 MB 时失败，避免生成无法上传的镜像。

## 发布步骤

1. 完成测试和文档，确认 `Kutu.csproj` 已升到目标版本；需要提升次版本时运行 `scripts/bump-version.ps1 -Part Minor`。提交并推送两个仓库的 `main`。
2. 在准备公开发布该版本时，创建与版本一致的标签，先推送到 Gitee，再推送到 GitHub：

   ```powershell
   git tag v0.2.0
   git push gitee v0.2.0
   git push origin v0.2.0
   ```

3. GitHub Actions 会测试、构建并发布 EXE、ZIP 和 `.sha256`。如果 GitHub 仓库配置了 `GITEE_TOKEN` 仓库 Secret，工作流还会把 ZIP 与校验文件发布到 Gitee 对应 Release。
4. 若未配置 `GITEE_TOKEN`，运行 `scripts/publish.ps1`，在 Gitee 的同名 Release 中手动上传 `publish\win-x64\Kutu-win-x64.zip` 和 `Kutu-win-x64.zip.sha256`。两个文件必须来自同一次构建。
5. 检查两个 Release 的版本与附件，再用上一版本 Kutu 实测双源选取、下载、替换和自动重启。

Gitee 发布 API 需要具有仓库写入权限的令牌；令牌只保存在 GitHub Secret 或本机环境变量中，不提交到仓库。只在准备好给用户下载时推送发布标签。目前两边都没有正式 Release，更新检查会正常显示没有新版本。
