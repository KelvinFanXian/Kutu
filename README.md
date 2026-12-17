<p align="center"><img src="Assets/Kutu-logo.png" alt="Kutu Logo" width="240"></p>

# Kutu

Kutu（酷 tool）是面向 Windows 的原生桌面小工具。现在可以分享文件、保存本机纯文本剪贴板历史、在局域网共享文字词条、写本机纸页笔记，也能辅助 Windows 远程桌面连接。后续功能会按实际需求逐步加入。

窗口左侧的导航分别打开“文件分享”“远程桌面”“剪贴历史”“共享词条”和“纸页笔记”页面。远程桌面页用两个 Tab 区分连接方向。网络共享目前仅面向可信任的局域网；IPv6 外网访问尚未开放。

代码同步到 [GitHub](https://github.com/KelvinFanXian/Kutu) 和 [Gitee](https://gitee.com/KelvinFan/kutu)，方便国内外访问。日常开发在 `main` 上进行，每次提交后推送两个仓库；应用内更新会检查两边已发布的更新包。

从 GitHub 克隆后，添加第二个远端并分别推送：

```powershell
git remote add gitee https://gitee.com/KelvinFan/kutu.git
git push origin main
git push gitee main
```

本地远端配置保存在 `.git/config`，不会随代码提交；从 Gitee 克隆时请先核对并调整两个远端名称。

> Windows x64 单文件程序通过 [GitHub Releases](https://github.com/KelvinFanXian/Kutu/releases) 发布；应用内更新优先使用 Gitee 镜像。

## 使用场景

### 用例一：分享文件并让朋友找到它

```mermaid
sequenceDiagram
    actor Owner as 分享者
    participant App as Kutu
    participant Server as 分享服务
    actor Friend as 朋友
    participant Browser as 浏览器
    Owner->>App: 选择文件夹，点击开始分享
    App->>Server: 在 1234 端口启动分享
    App-->>Owner: 显示正在分享
    Owner->>App: 点击获取并复制访问地址
    App-->>Owner: 复制当前 IP 的访问地址
    Owner-->>Friend: 发送地址
    Friend->>Browser: 打开地址
    Browser->>Server: 请求目录
    Server-->>Browser: 返回文件列表
    Friend->>Browser: 搜索、筛选目标文件
    Browser-->>Friend: 显示匹配结果
    Friend->>Browser: 点击文件名，先看内容
    Browser->>Server: 请求预览
    Server-->>Browser: 返回图片、PDF、文字、媒体或 Office 文字
    opt 需要保存原文件
        Friend->>Browser: 点击下载原文件
        Browser->>Server: 请求附件
        Server-->>Browser: 返回原文件
    end
    Owner->>App: 分享结束，点击停止分享
    App->>Server: 停止服务
```

### 分享已找到的单个文件

```mermaid
sequenceDiagram
    actor Sender as 分享链接的人
    participant Page as Kutu 分享网页
    actor Recipient as 同一局域网的朋友
    Sender->>Page: 点击文件右侧的链条图标
    Page-->>Sender: 复制文件下载链接
    Sender-->>Recipient: 把链接发给朋友
    Recipient->>Page: 打开链接
    Page-->>Recipient: 下载原文件
```

### 用例二：朋友上传文件

```mermaid
sequenceDiagram
    actor Friend as 局域网朋友
    participant Browser as 分享网页
    participant Server as Kutu 分享服务
    participant Folder as 当前文件夹
    Friend->>Browser: 选择或拖入文件
    Browser->>Server: 建立续传任务
    loop 还有数据待传
        Browser->>Server: 发送下一块
        Server->>Folder: 写入临时文件
        Server-->>Browser: 确认已保存的位置
        opt 连接中断
            Browser->>Server: 自动重试，查询已保存的位置
        end
    end
    Browser->>Server: 确认上传完成
    Server->>Folder: 保存完整文件
    Browser-->>Friend: 上传列表显示已完成
```

### 用例三：从另一台电脑连接本机桌面

```mermaid
sequenceDiagram
    actor Owner as 本机用户
    participant App as Kutu
    participant Windows as Windows 远程桌面
    actor Friend as 另一台电脑的用户
    Owner->>App: 打开远程桌面页面，选择“被控”Tab
    App->>Windows: 读取版本、远程桌面开关并检测本机端口
    App-->>Owner: 显示检查结果和下一步
    opt 远程桌面未开启
        Owner->>App: 点击打开 Windows 远程桌面设置
        App->>Windows: 打开设置页面
        Owner->>Windows: 开启远程桌面
    end
    Owner->>App: 点击复制连接命令
    App-->>Owner: 刷新局域网地址并复制 mstsc /v:地址
    Owner-->>Friend: 发送连接命令
    Friend->>Windows: 按 Win + R，粘贴命令并回车
    Windows-->>Friend: 要求输入本机 Windows 账户凭据
    Friend->>Windows: 登录并连接
    opt Windows 提供记住凭据选项且用户选择保存
        Windows->>Windows: 保存凭据，后续连接时复用
    end
```

### 用例四：找回复制过的文字

```mermaid
sequenceDiagram
    actor User as 本机用户
    participant Windows as Windows 剪贴板
    participant App as Kutu
    participant Store as 本机历史文件
    User->>App: 主动开启纯文本历史
    User->>Windows: 复制一段文字
    Windows-->>App: 剪贴板变更通知
    App->>App: 去重、按条数和文字总量淘汰旧记录
    App-->>Store: 合并多次变更，在后台写入历史
    User->>App: 按 Ctrl + Alt + V，搜索旧内容
    App-->>User: 左侧分批显示结果，右侧预览所选内容
    User->>App: 按 Enter 或点击复制全文
    App->>Windows: 将完整文字重新放入剪贴板
```

### 用例五：在网页上共享词条

```mermaid
sequenceDiagram
    actor Owner as 分享者
    participant App as Kutu
    participant Server as 共享词条服务
    actor Friend as 局域网朋友
    participant Browser as 浏览器
    Owner->>App: 点击开始共享并复制地址
    App->>Server: 启动 1235 端口网页
    Owner-->>Friend: 发送地址
    Friend->>Browser: 打开网页，填写标题和内容
    Browser->>Server: 提交词条，附带页面令牌和浏览器设备 ID
    Server->>Server: 保存设备 ID、来源 IP 和时间
    opt 已达到 1000 条
        Server->>Server: 移除最早词条
    end
    Friend->>Browser: 搜索并复制词条内容
    Browser->>Server: 分页读取匹配词条
    Server-->>Browser: 返回最新词条
```

### 用例六：在纸页上写一段话

```mermaid
sequenceDiagram
    actor User as 写笔记的人
    participant App as Kutu 纸页笔记
    participant Store as 本机笔记文件
    participant Windows as Windows 定位
    participant Meteo as Open-Meteo
    participant Wttr as wttr.in
    User->>App: 打开纸页，直接写短句
    App->>Store: 合并编辑并自动保存
    User->>App: 点击右侧书签的新建或翻页图标
    App->>Store: 保存当前页与页码
    opt 需要直接找到某一页
        User->>App: 点击纸张左上角页码，输入目标页码并回车
        App->>Store: 记住跳转后的页码
    end
    opt 正文和其他输入框没有焦点
        User->>App: 按左键或右键翻页
        App->>Store: 记住当前页码
    end
    par 并行查询
        App->>Meteo: 查询成都天气
    and 独立备用来源
        App->>Wttr: 查询成都天气
    end
    Meteo-->>App: 返回天气或失败
    Wttr-->>App: 返回天气或失败
    App->>Store: 保存先成功的结果；双失败后稍后重试
    opt 用户希望记录当前位置
        User->>App: 点击书签天气图标，再点使用当前位置
        App->>Windows: 请求一次位置
        Windows-->>App: 返回大致坐标
        App->>Meteo: 查询当地天气
        App->>Wttr: 同时查询当地天气
        App->>Store: 保存先成功的结果
    end
    App->>Store: 将天气写入当前页
```

纸页采用 [Kote](https://github.com/KelvinFanXian/Kote) 的纸本视觉：浅色纸张、封底叠页、装订孔、横线和侧边书签。笔记不需要文件名或标题，内容只保存在本机。点击左上角页码可在小纸片中输入目标页；正文未获焦点时可用左右方向键翻页，写字时方向键仍用于移动光标。图标悬停可看操作提示；保存结果以短暂提示条显示。

翻页时纸张沿左侧装订线向外掀起：向后翻时新页从装订线展开，向前翻时当前页向装订线合拢。正文和天气数据在切页前保存，动画期间暂不接受连续翻页。

第一次打开纸页时，Kutu 从[字体作者官网](https://www.sentyfont.com/floral.htm)下载簪花小楷，校验后缓存在本机笔记目录；以后离线使用。字体仅用于显示，笔记内容仍以普通文本保存。作者提供个人非商业使用免费下载；字体文件不放入本仓库或公开安装包。下载失败时暂用系统楷体，下次启动会重试。

## 使用方法

1. 打开 `Kutu.exe`，点击“选择文件夹”。
2. 点击“开始分享”。如果 Windows 防火墙弹出提示，请允许**专用网络**访问。
3. 点击“获取并复制访问地址”，把地址发给连接同一 Wi-Fi 或局域网的朋友。朋友打开网页后，点击「上传文件」即可选择或拖入文件。
4. 分享结束后点击“停止分享”，或关闭程序。

电脑换了 Wi-Fi 或 IP 地址后，再点一次“获取并复制访问地址”。如果列表中出现多个网卡地址，可选当前使用的网卡，再复制。

访问地址形如 `http://192.168.1.23:1234/`；IP 会变化，端口固定为 `1234`。

网页会显示文件修改时间和大小，可按名称、类型、时间范围筛选，或按名称、时间和大小排序。首次打开默认显示今天修改的文件，每页 10 项，并按修改时间倒序排列。浏览器会在本地记住上次选择的类型、时间、排序、每页条数和自定义日期；同一访问地址下再次打开时沿用这些选项。点击“清除筛选”会显示全部时间并保存该选择。上传入口位于页面右上角，点击后展开；点击面板外或按 Esc 可收起。

分享单个文件时，点击文件右侧的链条图标，复制下载链接发给同一局域网的朋友。链接使用 Kutu 推荐的局域网 IPv4 和分享端口，通过自定义主机名打开网页时也是如此。IP 变化后刷新网页，可取得当前推荐地址。浏览器限制自动复制时，网页会选中完整链接供手动复制。

单个文件最多 10 GB。同一网页同时上传两个文件，其余文件排队。列表显示已保存大小、速度和预计剩余时间。保持网页打开，短时断线后会自动续传。刷新后用同一浏览器访问原地址，在「上传文件」里点「选择文件继续」并选回原文件。上传完成后可点「校验文件」，把收到文件的 SHA-256 与发送端的值比对。

点击文件名、图片缩略图或右侧眼睛图标会先打开预览；下载图标和预览窗中的“下载原文件”用于保存文件。支持常见图片、PDF、纯文本、Markdown、代码文件、音频、视频，以及新版 Word、Excel、PowerPoint 文件的文字内容。Office 预览不保留原始排版与图片；音视频能否播放取决于访问者浏览器支持的编码。无法预览的格式（如 EXE）会显示提示，仍可下载原文件。图片不超过 50 MB、PDF 不超过 100 MB、文本不超过 2 MB、Office 文件不超过 20 MB；大型媒体文件按需读取。

浏览器标签页使用 Kutu 图标。网页顶部保持简洁，让文件筛选和列表优先进入视线。

## 远程桌面连接

1. 在被控电脑上打开 Kutu 的“远程桌面 → 被控：让别人连接”Tab，查看 Windows 版本、开关、端口和局域网地址。若远程桌面未开启，可点击按钮直接打开 Windows 对应设置。被控电脑需要支持远程桌面的 Windows 版本，且应保持开机、未休眠。
2. 选择当前网卡，点击“复制连接命令”并发给朋友。复制后只显示朋友接下来要做的事；若本机检查发现尚未开启远程桌面等问题，会额外提示需要处理的条件。每次点击都重新检测 IP，不必启动文件分享。
3. 朋友在同一局域网的 Windows 电脑上按 `Win + R`，粘贴命令并回车，再按 Windows 提示输入被控电脑账户和密码。若朋友也安装了 Kutu，可在“远程桌面 → 控制：连接另一台电脑”Tab 输入其中的 IP 并点击“连接”。
4. Kutu 记住上次连接的地址。若 Windows 登录界面提供“记住我的凭据”，可自行选择，之后连接同一地址更方便。密码由 Windows 管理，Kutu 不读取或保存。

复制的是 Windows 远程桌面命令，例如 `mstsc /v:192.168.1.23`，不是文件分享的网址；使用非默认端口时命令会附上端口。Kutu 的本机端口检查不能证明另一台电脑可连通，仍需从对方电脑实测。请仅向可信任的人提供连接信息。

命令格式参考 [Microsoft 的 mstsc 文档](https://learn.microsoft.com/en/windows-server/administration/windows-commands/mstsc)。

## 剪贴历史

在“剪贴历史”页主动开启“记录纯文本剪贴板历史”。Kutu 运行期间会保存复制的纯文本，自动合并重复内容；图片和文件列表不会记录。按 `Ctrl + Alt + V` 可打开历史，也可从左侧导航进入。左侧搜索和选择记录，右侧预览；按 Enter、双击记录或点击“复制全文”即可复用，也可删除选中的一条记录。搜索覆盖全部历史，列表每次显示 100 条，可继续加载。超过 2 万字的内容只在预览中截短，复制仍保留完整原文。每条最多 100 万字，总量最多 800 万字，最多保留 1000 条、90 天；新内容写入时先淘汰较旧记录。历史在后台合并写入，并在关闭 Kutu 前完成保存。首次默认关闭；若快捷键被其他程序占用，页面会提示从侧栏打开。

历史保存在本机用户目录，可能包含复制过的敏感文字。关闭记录会停止捕获但保留已有历史；不需要时请清空。

## 共享词条

在“共享词条”页点击“开始共享”，再点“获取并复制地址”发给同一局域网的朋友。网页可以写入标题和内容、搜索、分页查看及复制内容。Kutu 会自动给浏览器分配一个随机设备 ID，并记录写入时的访问 IP；不需要手填电脑名。最多保存 1000 条，新增超过上限时自动移除最早词条。词条保存在运行 Kutu 的电脑上，停止共享后仍保留，下次启动可继续使用。

网页地址形如 `http://192.168.1.23:1235/`。知道地址的人都能读取和写入，设备 ID 只是来源线索，不提供身份认证。请只在可信任的局域网使用。

## 更新 Kutu

左侧导航底部会在启动时并行检查 [GitHub Releases](https://github.com/KelvinFanXian/Kutu/releases) 和 [Gitee Releases](https://gitee.com/KelvinFan/kutu/releases)，也可点击“检查更新”。两边有同一新版本时优先从 Gitee 下载。Gitee 尚无该版本或下载失败时使用 GitHub。下载完成后校验 SHA-256 并重启替换。

从 v0.1.19 起，Kutu 会记住上次选择的共享文件夹。使用应用内更新时，分享会短暂中断，重启后按更新前的状态恢复。原先停着时，重启后仍可直接用记住的文件夹手动开始分享。如果有未完成的上传，刷新网页并选回原文件可继续。

```mermaid
sequenceDiagram
    actor Owner as 使用者
    participant App as Kutu
    participant GitHub as GitHub Release
    participant Gitee as Gitee Release
    participant Helper as 更新程序
    Owner->>App: 打开 Kutu
    par 查询两个发布源
        App->>GitHub: 查询最新正式版本及 EXE 摘要
        App->>Gitee: 查询最新正式版本及 ZIP 校验文件
    end
    App-->>Owner: 有新版本时显示更新按钮
    Owner->>App: 点击下载并更新
    alt Gitee 有同一最新版本
        App->>Gitee: 流式下载 ZIP
    else 只有 GitHub 有最新版本
        App->>GitHub: 流式下载 ZIP 或 EXE
    end
    opt Gitee 下载失败
        App->>GitHub: 下载同版本更新包
    end
    App->>App: 校验大小和 SHA-256
    App->>App: 保存当前文件夹并记录是否正在分享
    App->>Helper: 启动新版更新程序，传递待恢复的目录
    App->>App: 关闭当前服务并退出
    Helper->>Helper: 等待旧版退出，替换程序
    Helper->>App: 启动新版 Kutu
    alt 更新前正在分享
        App-->>Owner: 原文件夹自动恢复分享
    else 更新前已停止分享
        App-->>Owner: 保留文件夹，等待手动开始
    end
```

推送新的版本号到 `main` 后，GitHub Actions 会测试、构建并创建正式 Release。发布成功后，旧版的「检查更新」会发现新版本。Gitee 的更新包按需手动发布，只保留最新版。详见[发布说明](docs/RELEASING.md)。

## 开机自启

Kutu 首次运行时默认为当前 Windows 账户启用开机自启。侧栏底部可关闭或重新开启；设置会记住，下次打开不会擅自改回。登录 Windows 后启动 Kutu 不会自动开启文件或词条分享。

## 工作方式

```mermaid
flowchart LR
    subgraph host["你的 Windows 电脑"]
        app["Kutu 桌面窗口"] --> server["文件分享服务 :1234"]
        server <--> folder["选定的共享文件夹"]
    end
    subgraph lan["同一局域网"]
        browser["朋友的浏览器"]
    end
    browser -->|"浏览 · 搜索 · 预览 · 下载"| server
    browser -->|"上传新文件"| server
    app -->|"点击时刷新 IP 并复制地址"| clipboard["剪贴板中的访问地址"]
```

## 安全边界

- 访问者可以浏览、下载和上传到当前网页所显示的文件夹；上传不会覆盖同名文件，也不能删除或修改已有文件。
- Git 元数据目录（`.git`、`.hg`、`.svn`）不显示，也不能通过构造地址访问。
- 只在程序运行并启动分享时开放；固定监听 TCP `1234` 端口。
- 首版不设密码。同一网络中的人可能上传文件；请仅在可信任的局域网中使用，不要转发端口到互联网。
- 目录中的符号链接和 Windows junction 不会被分享，避免跳出选定文件夹。

## 开发与构建

要求 Windows 10/11 和 [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)。

```powershell
dotnet build .\Kutu.csproj
dotnet run --project .\Kutu.csproj
dotnet run --project .\tests\Kutu.IntegrationTests\Kutu.IntegrationTests.csproj
node .\tests\web-filter.test.js
```

生成给朋友使用的自包含单文件程序：

```powershell
.\scripts\publish.ps1
```

输出位于 `publish\win-x64\Kutu.exe`，同时生成可上传 Gitee 的 `Kutu-win-x64.zip` 与 `.sha256` 校验文件。自包含程序无需对方安装 .NET Runtime。首次运行 Windows 可能显示未签名程序提示；正式分发前可再考虑代码签名。

本机使用新版时运行 `./scripts/install-local.ps1`：脚本自动递增补丁版本、生成单文件程序、关闭本项目旧发布目录的进程、清理旧发布目录，并从固定的 `publish\current\Kutu.exe` 启动最新版。仅重装同一版本时传入 `-NoVersionBump`。其他项目中的同名程序不会被处理。

在无交互终端运行安装脚本时可加 `-NoLaunch`，然后在桌面打开生成的 `publish\current\Kutu.exe`。

## 项目结构

```text
App.xaml / MainWindow.xaml    Windows 原生桌面界面
Features/FileShare/           第一个功能：局域网文件分享及网页资源
Assets/                       黑色盒子 Logo 源图、应用图片与 Windows 图标
Features/Updates/             双源 Release 检查、Gitee 优先、下载校验与更新替换
scripts/publish.ps1           发布脚本
scripts/bump-version.ps1      递增版本号
scripts/install-local.ps1     本机安装并清理本项目旧版
scripts/publish-gitee-release.ps1  可选的 Gitee Release 镜像脚本
docs/                         产品要求、架构和验证记录
PLAN.md                       开发计划与进度
```

## 文档

- [产品要求](docs/REQUIREMENTS.md)
- [架构与安全设计](docs/ARCHITECTURE.md)
- [验证记录](docs/TEST_REPORT.md)
- [实施计划](PLAN.md)
- [Agent 协作规则](AGENTS.md)
