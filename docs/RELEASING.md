# 发布 Kutu

版本号以 `Kutu.csproj` 的 `<Version>` 为准。`main` 推送新版本后，GitHub Actions 自动测试、构建并创建同版本 Release；已有 Release 不重复创建。应用更新先比较版本，再下载可校验的更新包。GitHub 优先提供较小的 `Kutu-win-x64.zip`，也保留 EXE；Gitee 镜像使用 ZIP 与 `.sha256` 文件。两个平台都有同版本时，应用直接优先从 Gitee 下载，失败时回退 GitHub。

本地安装用 `scripts/install-local.ps1`，默认加一个补丁版本并替换 `publish\current`；同版本重新安装传 `-NoVersionBump`。无交互终端加 `-NoLaunch`，随后从桌面启动 EXE。CI 使用 `scripts/publish.ps1`，不会改变版本。

Gitee 普通项目的单个 Release 附件上限为 [100 MB](https://help.gitee.com/repository/release/create)。自包含 EXE 超出此大小，ZIP 只含 `Kutu.exe` 且低于上限。发布脚本会生成 SHA-256 校验文件，并在 ZIP 达到上限时失败。

## 日常发布

1. 完成功能、测试和文档，递增一次版本号。
2. 记录本机共享目录和启停状态，安装并启动新版。核对运行版本、本次变更和恢复后的共享状态。原本正在分享时，检查原局域网地址仍可访问。
3. 本机验收通过后，将同一提交分别推送到 GitHub 与 Gitee 的 `main`。GitHub Actions 自动创建 `v<版本>` Release，上传 EXE、ZIP 和 `.sha256`。检查 [发布任务](https://github.com/KelvinFanXian/Kutu/actions/workflows/release.yml) 成功、[Release](https://github.com/KelvinFanXian/Kutu/releases) 附件齐全。
4. 验证线上更新时，从旧版 Kutu 点击“检查更新”，确认能发现、下载、校验并重启到新版。从 v0.1.19 更新时，分别验证原本开启和停止两种状态下的文件夹与分享状态。

## 按需发布到 Gitee

收到明确要求后，从 GitHub Release 下载同版本的 `Kutu-win-x64.zip` 和 `.sha256`，核对 SHA-256。将有发布权限的令牌放入当前终端的临时环境变量 `GITEE_TOKEN`，运行以下命令。

```powershell
./scripts/publish-gitee-release.ps1 -Tag v0.1.18 -ZipPath Kutu-win-x64.zip -ChecksumPath Kutu-win-x64.zip.sha256
```

脚本核对新附件后会清理较旧的 Gitee Release。发布完成后，从 Gitee 公开地址下载 ZIP 并复核 SHA-256。版本号和文件路径按本次发布调整。
