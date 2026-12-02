# 发布 Kutu

版本号以 `Kutu.csproj` 的 `<Version>` 为准。`main` 推送新版本后，GitHub Actions 自动测试、构建并创建同版本 Release；已有 Release 不重复创建。应用更新先比较版本，再下载可校验的更新包。GitHub 优先提供较小的 `Kutu-win-x64.zip`，也保留 EXE；Gitee 镜像使用 ZIP 与 `.sha256` 文件。两个平台都有同版本时，应用直接优先从 Gitee 下载，失败时回退 GitHub。

本地安装用 `scripts/install-local.ps1`，默认加一个补丁版本并替换 `publish\current`；同版本重新安装传 `-NoVersionBump`。无交互终端加 `-NoLaunch`，随后从桌面启动 EXE。CI 使用 `scripts/publish.ps1`，不会改变版本。

Gitee 普通项目的单个 Release 附件上限为 [100 MB](https://help.gitee.com/repository/release/create)。自包含 EXE 超出此大小，ZIP 只含 `Kutu.exe` 且低于上限。发布脚本会生成 SHA-256 校验文件，并在 ZIP 达到上限时失败。

## 日常发布

1. 完成功能、测试和文档，递增版本并分别推送 GitHub 与 Gitee 的 `main`。
2. GitHub Actions 自动创建 `v<版本>` Release，上传 EXE、ZIP 和 `.sha256`。检查 [发布任务](https://github.com/KelvinFanXian/Kutu/actions/workflows/release.yml) 成功、[Release](https://github.com/KelvinFanXian/Kutu/releases) 附件齐全。
3. 若 GitHub 仓库配置了 `GITEE_TOKEN` Actions Secret，工作流也会把 ZIP 和校验文件发布到 Gitee，并在验证新附件完整后删除较旧的 Gitee Release，只保留最新版。使用具有 Kutu 仓库发布权限的 Gitee 私人令牌；不要提交令牌或在聊天中粘贴。
4. 从旧版 Kutu 点击“检查更新”，确认能发现、下载、校验并重启到新版。

首次配置 `GITEE_TOKEN` 之前生成的**最新版**，可在 GitHub Actions 手动运行 **Windows release**，将 `release_tag` 填为对应标签。工作流会从已有 GitHub Release 下载 ZIP 和校验文件，再创建 Gitee 镜像；传入比当前 Gitee Release 更旧的版本时会跳过。

## 当前验证

`v0.1.9` 已在 GitHub 和 Gitee 正式发布；Gitee 只保留这个最新版。按 `v0.1.5` 版本号运行真实更新检查，能从 Gitee 发现最新版本且将它作为首选。GitHub 的 v0.1.6 EXE、v0.1.7 ZIP 以及 Gitee 的 v0.1.9 ZIP 均通过真实下载、解包及 SHA-256 校验。未来版本的自动 Gitee 镜像仍需在 GitHub Actions 配置 `GITEE_TOKEN` Secret。
