<div align="center">
  <p>English · <a href="README.zh-CN.md">简体中文</a></p>
  <a href="docs/cover.png"><img src="docs/cover.png" alt="CodexDock for Windows" width="100%"></a>
  <p><a href="#download">Download</a> · <a href="#features">Features</a> · <a href="#screenshots">Screenshots</a> · <a href="docs/GUIDE.md">User guide (Chinese)</a></p>
</div>

# CodexDock

Manage multiple Codex accounts from the Windows system tray. Check remaining quotas and reset times side by side, switch accounts, or reopen a project with its linked account. Press **Ctrl + Alt + D** to bring up the dashboard.

**3.0.5 r8 · AI Daily, AI Shop and reset history**

AI Daily groups each headline with its source, time and category. AI Shop puts prices and stock beside the product link. Both views adapt to narrow windows and all six themes. Scheduled tasks now share a cached background to reduce flicker while scrolling.

Open **重置 / IP 查询 → 第三方预告** and click **刷新预告** to see upcoming notices, up to five confirmed events, source links when available and the monitor’s last collection time. These public reports do not confirm a reset for your account.

**3.0.5 r7 · Quotas and schedules** — Refresh up to eight accounts in parallel. Quotas appear first while subscription, reset card and authorized token totals load in the background. Transient failures get one retry. The dashboard distinguishes sign-in, permission and rate-limit errors.

If a scheduled request hits a usage limit, click **额度不足** in the preview. When a recovery time and a free slot are available that day, you can reschedule just that request or cancel the delay before it runs. Later rounds stay on schedule. Timeouts and uncertain results never trigger an automatic resend.

**3.0.5 r6 · Open the dashboard** — Double-click the desktop shortcut or CodexDock.exe to open the dashboard. If CodexDock is running in the tray, the same window returns to the screen, even if it was minimized or moved off-screen. Repeated clicks keep one instance running. Starting with Windows still opens quietly in the tray.

**Search and notes** — Press **Ctrl + F** to search by email, note or plan. The list stays in place when you click a visible row. Hover to see a full address, press **Ctrl + S** to save a note, or double-click a row to find its card without switching accounts. If you cancel a change of account, your draft stays open. Search, IP lookup, AI Daily and AI Shop also handle small windows and scrolling more smoothly.

**Also in 3.0.5** · Sort by remaining quota without changing the sending order. Track daily results and the next scheduled round, copy exit IPs and see download speed and estimated time left. When the login window closes, CodexDock clears the link it copied if the clipboard is unchanged.

The app interface and illustrated guide are in Simplified Chinese. [View the full-resolution dashboard](docs/dashboard.png).

<a id="download"></a>

## Download for Windows

[Release notes for v3.0.5](https://github.com/mtlwlkqy20-blip/CodexDock/releases/tag/v3.0.5) · [SHA-256 checksums](https://github.com/mtlwlkqy20-blip/CodexDock/releases/download/v3.0.5/SHA256SUMS.txt)

| Edition | Included | Installer | Portable |
| --- | --- | --- | --- |
| **Standard** | All account and local tools | [Setup.exe](https://github.com/mtlwlkqy20-blip/CodexDock/releases/download/v3.0.5/CodexDock-v3.0.5-Standard-Setup.exe) | [portable.zip](https://github.com/mtlwlkqy20-blip/CodexDock/releases/download/v3.0.5/CodexDock-v3.0.5-Standard-portable.zip) |
| **Pet** | Standard plus the Bailong desktop pet installer | [Setup.exe](https://github.com/mtlwlkqy20-blip/CodexDock/releases/download/v3.0.5/CodexDock-v3.0.5-Pet-Setup.exe) | [portable.zip](https://github.com/mtlwlkqy20-blip/CodexDock/releases/download/v3.0.5/CodexDock-v3.0.5-Pet-portable.zip) |

- **First launch** — Run the installer or extract the entire ZIP to a writable folder and open `CodexDock.exe`. Select **添加账号** (Add account). With the native Codex CLI, choose **复制登录链接** (Copy sign-in link) and paste it into your preferred browser, profile or private window on this PC. You can also choose **默认浏览器打开** to use the default browser. Keep the dialog open until sign-in finishes and never share the link.
- **Already on 3.0.5 r1–r7?** Open **软件设置 → 更新与维护 → 检查更新** to get **3.0.5 r8**. If Settings shows only 3.0.5 without a revision, back up `data`, exit from the tray and install the matching edition in the same folder once.
- **Pet edition** — Choose **Codex 桌宠 → 安装内置桌宠** to install and link Bailong 1.9.0. Both Pet packages include the lightweight installer (about 75 MB). Keep the `extras` folder. Download character animations on demand in the pet settings.
- **Upgrading from CodexAccountDock** — Older versions check the previous repository URL. Download the matching edition manually once. Exit from the tray, back up `data`, and install into the original directory. For portable installations, preserve `data` when replacing files. Launch **CodexDock** using the new shortcut or executable.
- **Future updates** — Open **软件设置 → 更新与维护** to read release notes, download, pause, resume and install after verification. Automatic checks only notify you. You choose when to download.

> **Security history** — Windows Defender flagged both v3.0.0 installers. The cause was never confirmed. Verify your download against the checksums for the release you selected.

<a id="features"></a>

## Accounts and schedules

The feature links below open the corresponding sections of the Chinese guide.

| Feature | What you can do |
| --- | --- |
| [Accounts](docs/GUIDE.md#accounts) | Add, reorder and switch saved accounts. Choose a compact or detailed dashboard. |
| [Quotas and tokens](docs/GUIDE.md#quota) | Refresh up to eight accounts in parallel. Quotas appear first, followed by reset credits, subscription details and token totals when available. |
| [Reset credits](docs/GUIDE.md#reset-cards) | Check expiry and local history. Refreshing and reviewing are read-only. Only the final confirmation submits a request to use one credit through a compatible Codex CLI. |
| [Subscriptions](docs/GUIDE.md#subscription) | Review billing periods, renewal settings and access dates. Keep a separate local expiry note. |
| [Invitations](docs/GUIDE.md#invitations) | Check personal or workspace eligibility and confirm the recipient before sending. |
| [Staggered schedules](docs/GUIDE.md#schedule) | Set a message for each account, preview the order, and adjust the next round. Repeat daily or run rounds every **5 hours 5 minutes** within your chosen window. |

For example, a 05:20–22:30 window with three accounts spaced 30 minutes apart gives round starts at **05:20, 10:25, 15:30 and 20:35** in Taipei time. Only complete rounds fit into the schedule. Keep CodexDock running with the Codex CLI available. A successful send does not confirm a quota reset.

## Local sessions and projects

Open **账号工具** on an account card to access these tools.

| Feature | What you can do |
| --- | --- |
| [Session search](docs/GUIDE.md#sessions) | Search local and archived conversations by title, content or project path and preview matches. |
| [Markdown export](docs/GUIDE.md#export) | Save selected conversations as Markdown files. |
| [Log cleanup](docs/GUIDE.md#cleanup) | Preview logs unchanged for seven days, check their size and move selected files to the Windows Recycle Bin. |
| [Projects](docs/GUIDE.md#projects) | Bookmark folders, link accounts and open a directory or PowerShell terminal. |

## Network, news and appearance

| Feature | What you can do |
| --- | --- |
| [IP lookup](docs/GUIDE.md#ip) | Compare the reported exit IP, network details and risk indicators from ip.net.coffee, IPPure and CleanIP. Each provider uses its own scoring system. |
| [Quota reset notices](docs/GUIDE.md#forecast) | Check third-party announcements, estimated windows, sources and timestamps. Check the dashboard for your own quota. |
| [AI news](docs/GUIDE.md#news) | Refresh the feed, filter by category, search by keyword and open original articles. |
| [AI shop](docs/GUIDE.md#shop) | Browse third-party listings and check prices and stock on the store website. |
| [Appearance](docs/GUIDE.md#appearance) | Select the White Dragon, landscape or seasonal themes. Use a custom image or video and adjust brightness and glass opacity. |
| [Desktop controls](docs/GUIDE.md#desktop) | Pin the window, launch at sign-in and use the tray or global shortcut. The Pet edition adds a desktop companion installer. |

<a id="screenshots"></a>

## Screenshots

Click a poster to open the original screenshot. The illustrations use sample accounts and data. The cover includes AI-generated artwork.

[![Account overview](docs/showcase/dashboard-hd.png)](docs/dashboard.png)

<details>
<summary>Show subscriptions, sessions, projects and invitations</summary>

[![Subscription details](docs/showcase/subscription-hd.png)](docs/subscription.png)

[![Session search and storage](docs/showcase/sessions-hd.png)](docs/sessions.png)

[![Project shortcuts](docs/showcase/projects-hd.png)](docs/projects.png)

[![Invitations](docs/showcase/invitations-hd.png)](docs/invitations.png)

</details>

[![Staggered schedule](docs/showcase/schedule-hd.png)](docs/showcase/schedule.png)

[![IP lookup](docs/showcase/ip-hd.png)](docs/showcase/ip.png)

[![Quota reset notices](docs/showcase/forecast-hd.png)](docs/showcase/forecast.png)

[![AI news](docs/showcase/daily-hd.png)](docs/showcase/daily.png)

[![AI shop](docs/showcase/shop-hd.png)](docs/showcase/shop.png)

## System requirements and privacy

- CodexDock uses Windows and .NET Framework. The window adapts to the available desktop area and display scaling.
- Settings and saved accounts live in the local `data` folder beside the executable. Windows DPAPI encrypts credentials for the current Windows user. Share clean release packages and keep your data folder private.
- Session search reads local Codex files. Exported Markdown includes conversation text. Review the contents before sharing.
- Sign-in, quota checks, subscriptions, invitations and network services require connectivity. Available fields depend on your plan and the service response.

## Build from source

Run the command for your edition in Windows PowerShell from the repository root.

```powershell
.\build-release.ps1 -Edition Standard
.\build-release.ps1 -Edition Pet -PetInstallerPath 'C:\Downloads\BailongSetup.exe'
```

Builds go to `release\Standard` and `release\Pet`. The scripts check installer extraction, package contents and upgrades using sample data. For Pet builds, use the SHA-256-verified Bailong 1.9.0 installer from the Pet portable package. Place it at `extras\BailongSetup.exe` to omit the path argument.

CodexDock is an independent project unaffiliated with OpenAI. The source code uses the [MIT license](LICENSE). Bailong and its assets have [separate terms and attribution](extras/Bailong-NOTICE.txt).
