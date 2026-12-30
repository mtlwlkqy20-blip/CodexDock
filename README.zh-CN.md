<div align="center"><a href="README.md">English</a> · 简体中文</div>
<div align="center">
  <a href="docs/cover.png"><img src="docs/cover.png" alt="CodexDock 紫水晶白龙宣传封面" width="100%"></a>
  <p><strong>Windows 本地 Codex 账号助手 · <a href="docs/dashboard.png">查看高清界面</a></strong></p>
  <p>
    <a href="#download">下载与安装</a> ·
    <a href="#features">功能概览</a> ·
    <a href="#screenshots">实际界面</a> ·
    <a href="docs/GUIDE.md">完整使用指南</a>
  </p>
</div>

CodexDock 将多账号切换、额度与订阅查询、本地会话和项目入口集中在一个 Windows 托盘应用中。支持简洁与详细视图、白龙、山河与四季主题，以及自定义背景与玻璃外观。

<a id="features"></a>

## 账号工作台

**3.0.5 r8 · AI 日报、AI 小铺与重置记录**

日报把来源、时间和分类放在标题下方，小铺集中展示价格、库存和商品入口。两个页面均适配窄窗口和六套主题。错峰计划滚动时复用背景，减少重复绘制和闪烁。

打开「重置 / IP 查询 → 第三方预告」，点击「刷新预告」，可查看待核实的预告、最近 5 条已确认记录、可用的原文链接及渠道采集时间。第三方记录不代表个人额度已到账。

**3.0.5 r7 · 额度与错峰计划**　最多同时刷新 8 个账号。先显示额度，再在后台读取订阅、重置卡与已授权的 Token 统计。临时连接故障或超时最多重试一次。登录失效、权限不足或限流会单独提示。

在「错峰计划 → 本轮发送预览」点击「额度不足」，可查看预计恢复时间。若已明确返回恢复时间且当天有空档，可确认延后这一次，也可在执行前取消。后续轮次保持不变。超时或结果未知时不会自动补发。

**3.0.5 r6 · 打开账号总览**　双击桌面快捷方式或 CodexDock.exe 即可打开主界面。程序已在托盘运行时，会唤出原窗口。窗口最小化或移到屏幕外时会恢复到可见区域。连续双击只保留一个实例。登录 Windows 时仍静默启动。

**搜索与备注**　在主界面按 **Ctrl + F**，按邮箱、备注或方案筛选账号。点击可见行时列表保持原位，悬停可查看完整邮箱。按 **Ctrl + S** 保存备注，双击账号可定位到卡片，登录状态保持不变。切换时选择继续编辑会保留当前草稿。此次也改善了 IP 查询、AI 日报和 AI 小铺在小窗口中的显示与滚动。

**3.0.5 其他功能**　支持按剩余额度排序，保留手动顺序和错峰发送顺序。错峰计划新增今日统计、下轮倒计时和失败详情。IP 查询可复制出口地址，查看耗时及上次成功时间。更新下载时显示速度与预计剩余时间。关闭登录窗口时，如果剪贴板未变化，程序会清除本次复制的登录链接。

| 功能 | 可以做什么 |
| --- | --- |
| [多账号管理](docs/GUIDE.md#accounts) | 按 Ctrl + F 搜索邮箱、备注或方案，编辑备注并定位账号。支持分页、排序和切换账号。 |
| [额度与 Token](docs/GUIDE.md#quota) | 手动刷新各账号可查询的额度、恢复时间、重置卡次数和累计 Token 信息。 |
| [重置卡](docs/GUIDE.md#reset-cards) | 查看有效期、临期提醒和使用记录。刷新和核对不会扣卡，最终确认才会提交使用请求。 |
| [订阅时间](docs/GUIDE.md#subscription) | 查看当前周期、权益截止、续费及自动续费信息，也可单独保留本机到期记录。 |
| [邀请好友](docs/GUIDE.md#invitations) | 读取个人或工作区邀请资格，填写收件邮箱，经确认后发送邀请。 |
| [错峰计划](docs/GUIDE.md#schedule) | 可选「每5小时5分一轮」和「每天重复」。按账号间隔依次发送，支持预览顺序、分别设置内容及调整下一轮时间。 |

## 本地会话与项目

| 功能 | 可以做什么 |
| --- | --- |
| [会话搜索](docs/GUIDE.md#sessions) | 扫描本机当前与归档会话，按标题、正文或项目路径查找，选择记录后预览正文。 |
| [Markdown 导出](docs/GUIDE.md#export) | 将选中的本机会话保存为 Markdown，便于整理、备份和分享。 |
| [日志清理](docs/GUIDE.md#cleanup) | 预览七天未更新的旧日志，勾选后移入 Windows 回收站，显示可释放的空间。 |
| [项目中心](docs/GUIDE.md#projects) | 收藏项目文件夹、绑定账号，打开对应目录或 PowerShell 终端，并单独切换绑定账号。 |

以上入口位于账号卡片的 **账号工具** 中。会话与存储、项目中心各有独立页签。

## 查询、资讯与外观

| 功能 | 可以做什么 |
| --- | --- |
| [三来源 IP 查询](docs/GUIDE.md#ip) | 在 App 内切换原来源、IPPure、CleanIP，查看各来源返回的出口、归属与风险信息。 |
| [第三方重置预告](docs/GUIDE.md#forecast) | 手动读取公开额度重置消息，查看预计时间、消息来源和更新时间。 |
| [AI 日报](docs/GUIDE.md#news) | 手动刷新资讯，按模型、产品、行业、论文、教程和观点筛选，搜索并打开原文。 |
| [AI 小铺](docs/GUIDE.md#shop) | 手动读取第三方店铺的商品、价格与库存，打开对应商品页面。 |
| [主题与玻璃外观](docs/GUIDE.md#appearance) | 切换白龙、山河与四季主题，自选图片或视频，调整背景亮度和玻璃不透明度。 |
| [桌宠与快捷操作](docs/GUIDE.md#desktop) | Pet 版内置白龙桌宠安装器，两版支持托盘唤出、置顶、开机自启与全局快捷键。 |

<a id="screenshots"></a>

## 实际界面

点击海报查看程序原图。界面使用示例数据，预告、资讯和商品仅作演示。顶部封面为 AI 生成的宣传图。

[![账号总览 · 一次看清多个账号](docs/showcase/dashboard-hd.png)](docs/dashboard.png)

<details>
<summary>展开订阅、会话、项目与邀请界面</summary>

[![订阅时间 · 掌握订阅周期](docs/showcase/subscription-hd.png)](docs/subscription.png)

[![会话与存储 · 找回之前的对话](docs/showcase/sessions-hd.png)](docs/sessions.png)

[![项目中心 · 从项目回到工作](docs/showcase/projects-hd.png)](docs/projects.png)

[![邀请好友 · 查看邀请进度](docs/showcase/invitations-hd.png)](docs/invitations.png)

</details>

[![错峰计划 · 按自己的节奏发送](docs/showcase/schedule-hd.png)](docs/showcase/schedule.png)

[![IP 查询 · 看清当前网络出口](docs/showcase/ip-hd.png)](docs/showcase/ip.png)

[![额度重置预告 · 提前了解重置时间](docs/showcase/forecast-hd.png)](docs/showcase/forecast.png)

[![AI 日报 · 找到关心的消息](docs/showcase/daily-hd.png)](docs/showcase/daily.png)

[![AI 小铺 · 浏览在售商品](docs/showcase/shop-hd.png)](docs/showcase/shop.png)

<a id="download"></a>

## 下载与安装

**旧版升级**　仓库和程序已更名为 CodexDock。旧版会校验原下载地址，请手动下载同一版本类型的安装包，从托盘退出旧程序，备份 data 后覆盖安装到原目录。之后使用 CodexDock 快捷方式启动。

v3.0.5 的 **软件设置** 集中管理开机自启、外观、检查更新和本机文件。设置窗与主界面等高，支持在外观页直接切换白龙、山河与四季主题。更新页显示 GitHub 正式版说明，支持下载、暂停、继续和校验后安装。开启自动检查后，启动时发现新版本会提醒，下载由用户开始。刷新时优先显示额度，重置卡、订阅和 Token 信息随后补齐。

> **历史安装器检测记录**
> v3.0.0 的两个 `Setup.exe` 曾触发 Windows Defender 拦截，检测原因尚未确认。新版本的检查记录见[发行说明](https://github.com/mtlwlkqy20-blip/CodexDock/releases/tag/v3.0.5)。

打开 [V3.0.5 发行页](https://github.com/mtlwlkqy20-blip/CodexDock/releases/tag/v3.0.5)，按是否需要桌宠入口选择版本。两个版本均包含上面的账号、查询、会话和项目功能。

| 版本 | 包含内容 | 安装器 | 便携版 |
| --- | --- | --- | --- |
| **Standard** | 完整账号与本地工具功能 | [Setup.exe](https://github.com/mtlwlkqy20-blip/CodexDock/releases/download/v3.0.5/CodexDock-v3.0.5-Standard-Setup.exe) | [portable.zip](https://github.com/mtlwlkqy20-blip/CodexDock/releases/download/v3.0.5/CodexDock-v3.0.5-Standard-portable.zip) |
| **Pet** | 完整工具功能与内置白龙桌宠安装器 | [Setup.exe](https://github.com/mtlwlkqy20-blip/CodexDock/releases/download/v3.0.5/CodexDock-v3.0.5-Pet-Setup.exe) | [portable.zip](https://github.com/mtlwlkqy20-blip/CodexDock/releases/download/v3.0.5/CodexDock-v3.0.5-Pet-portable.zip) |

**从 3.0.5 r1 至 r7 升级**　打开「软件设置 → 更新与维护 → 检查更新」，下载并安装 **3.0.5 r8**。如果当前只显示 3.0.5、没有修订号，请备份 `data`，从托盘退出后手动下载对应版本，覆盖到原目录。

Pet 版的安装版与便携版均包含白龙桌宠 1.9.0 轻量安装器，完整安装或解压后，点击 **Codex 桌宠 → 安装内置桌宠** 完成安装与自动关联。各文件的 SHA256 见发行页中的 `SHA256SUMS.txt`，可用于核对下载是否完整。

Pet 版包含约 75 MB 的新版桌宠轻量安装器，程序与运行环境可直接安装，人物动画首次在桌宠设置中按需下载。内置文件位于 `extras`，请保留该目录和随附的来源说明。

便携版请完整解压到可写目录，再运行 `CodexDock.exe`。点击 **添加账号 → 复制登录链接**，在本机需要登录账号的浏览器、独立用户配置或无痕窗口中粘贴打开，也可以选择 **默认浏览器打开**。请保留弹窗直到授权完成，勿分享链接。此功能需要支持该登录方式的原生 Codex CLI。日常可从 Windows 托盘或通过 `Ctrl + Alt + D` 唤出窗口。

升级前请从托盘退出程序并备份自己的 `data` 目录。安装版选择原安装位置，便携版保留原 `data` 目录后替换程序文件。[查看安装与升级步骤](docs/GUIDE.md#installation)

## 数据与运行条件

- 运行于 Windows，构建使用 .NET Framework。窗口根据工作区与屏幕 DPI 调整显示。
- 登录记录和应用设置保存在本机程序目录的 `data` 中，账号凭据使用 Windows DPAPI 按当前 Windows 用户加密。
- 会话搜索读取本机 Codex 数据，项目中心保存目录与账号的关联记录。导出的 Markdown 包含所选会话正文。
- 登录、额度、订阅、邀请、资讯和 IP 查询等功能需要对应服务可访问。查询内容与可用字段取决于账号方案、接口和第三方服务的当次返回。
- 发布包使用空白配置。对外分享请使用发行页文件，并妥善保存自己的账号数据目录。

有关各项功能的入口、操作步骤和返回内容，见[完整使用指南](docs/GUIDE.md)。

## 从源码构建

在 Windows PowerShell 中进入源码目录，执行对应版本的构建脚本。

```powershell
.\build-release.ps1 -Edition Standard
.\build-release.ps1 -Edition Pet -PetInstallerPath 'C:\Downloads\BailongSetup.exe'
```

输出位于 `release\Standard` 和 `release\Pet`。脚本包含安装器解包、文件清单和示例数据升级检查。安全软件的检测情况另见发行说明。

Pet 构建使用经 SHA256 校验的白龙桌宠 1.9.0 轻量安装器。可以从 Pet 便携版的 `extras` 目录取得该文件，或将其放到源码的 `extras\BailongSetup.exe` 后省略路径参数。安装器随 Release 分发，源码 Git 历史保存打包逻辑与来源说明。

账号助手源码采用 [MIT 许可证](LICENSE)。白龙桌宠及其素材遵循独立的[来源与授权说明](extras/Bailong-NOTICE.txt)。CodexDock 是独立项目，与 OpenAI 无官方隶属关系。
